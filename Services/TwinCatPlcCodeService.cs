using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Microsoft.Extensions.Logging;

namespace TcMcpServer.Services;

public class TwinCatPlcCodeService : ITwinCatPlcCodeService
{
    private readonly SemaphoreSlim _editLock = new(1, 1);
    private readonly ILogger<TwinCatPlcCodeService> _logger;

    public TwinCatPlcCodeService(ILogger<TwinCatPlcCodeService> logger)
    {
        _logger = logger;
    }

    private static string ResolvePlcProj(string path)
    {
        if (File.Exists(path) && path.EndsWith(".plcproj", StringComparison.OrdinalIgnoreCase))
        {
            return Path.GetFullPath(path);
        }

        if (Directory.Exists(path))
        {
            var files = Directory.GetFiles(path, "*.plcproj", SearchOption.AllDirectories);
            if (files.Length == 1) return Path.GetFullPath(files[0]);
            if (files.Length > 1)
            {
                throw new InvalidOperationException($"Multiple .plcproj files were found under '{path}'. Specify the project file explicitly.");
            }
        }

        throw new FileNotFoundException($"Could not find a .plcproj file at or under: {path}");
    }


    private static IEnumerable<(XElement Entry, string Path)> GetSourceEntries(XDocument project, string projectFile)
    {
        XNamespace ns = project.Root!.Name.Namespace;
        string directory = Path.GetDirectoryName(projectFile)!;
        foreach (var entry in project.Root.Elements(ns + "ItemGroup").Elements(ns + "Compile"))
        {
            string? include = (string?)entry.Attribute("Include");
            if (string.IsNullOrWhiteSpace(include)) continue;
            string extension = Path.GetExtension(include).ToLowerInvariant();
            if (extension is ".tcpou" or ".tcgvl" or ".tcdut" or ".tcio")
            {
                yield return (entry, Path.GetFullPath(include.Replace('\\', Path.DirectorySeparatorChar), directory));
            }
        }
    }

    private static string[] FindSourceFiles(string projectFile, string name, params string[] extensions)
    {
        var paths = GetSourceEntries(XDocument.Load(projectFile), projectFile)
            .Select(item => item.Path)
            .Where(path => string.Equals(Path.GetFileNameWithoutExtension(path), name, StringComparison.OrdinalIgnoreCase) &&
                (extensions.Length == 0 || extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (paths.Length > 1)
        {
            throw new InvalidOperationException($"Multiple source files named '{name}' are included in '{projectFile}'.");
        }
        return paths;
    }

    private static string GetNewSourcePath(string projectFile, string name, string folder, string extension)
    {
        if (!Regex.IsMatch(name, @"\A[A-Za-z_][A-Za-z0-9_]*\z"))
            throw new ArgumentException("The PLC item name must be an IEC identifier.", nameof(name));

        string directory = Path.GetDirectoryName(projectFile)!;
        string path = Path.GetFullPath(Path.Combine(folder, name + extension), directory);
        if (!IsProjectLocalSource(projectFile, path))
            throw new ArgumentException("The source folder must be within the PLC project directory.", nameof(folder));

        return path;
    }

    private static bool IsProjectLocalSource(string projectFile, string sourcePath)
    {
        string projectDirectory = Path.GetDirectoryName(projectFile)!;
        string relativePath = Path.GetRelativePath(projectDirectory, sourcePath);
        if (Path.IsPathRooted(relativePath) || relativePath.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            return false;

        // A junction or symlink can point at a source shared by another project.
        string directory = projectDirectory;
        foreach (var component in relativePath.Split(Path.DirectorySeparatorChar).SkipLast(1))
        {
            directory = Path.Combine(directory, component);
            if (Directory.Exists(directory) && (File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                return false;
        }

        return !File.Exists(sourcePath) || (File.GetAttributes(sourcePath) & FileAttributes.ReparsePoint) == 0;
    }

    private static async Task SaveXmlAsync(XDocument document, string path, CancellationToken ct, bool overwrite = true)
    {
        string pendingPath = Path.Combine(Path.GetDirectoryName(path)!, $".{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var stream = new FileStream(pendingPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, useAsync: true))
            {
                await document.SaveAsync(stream, SaveOptions.None, ct);
            }
            ct.ThrowIfCancellationRequested();
            File.Move(pendingPath, path, overwrite);
        }
        finally
        {
            File.Delete(pendingPath);
        }
    }

    private static void SetDeclaration(XElement item, string declaration)
    {
        var element = item.Element("Declaration");
        if (element == null)
        {
            item.AddFirst(new XElement("Declaration", new XCData(declaration)));
        }
        else
        {
            element.ReplaceNodes(new XCData(declaration));
        }
    }

    private static string EscapeCData(string value) => value.Replace("]]>", "]]]]><![CDATA[>");

    private static async Task AddSourceAsync(string projectFile, string fullPath, string xmlContent, CancellationToken ct)
    {
        var source = XDocument.Parse(xmlContent);
        var project = XDocument.Load(projectFile);
        string name = Path.GetFileNameWithoutExtension(fullPath);
        if (GetSourceEntries(project, projectFile).Any(item =>
            string.Equals(Path.GetFileNameWithoutExtension(item.Path), name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException($"Source '{name}' is already included in '{projectFile}'.");
        }

        XNamespace ns = project.Root!.Name.Namespace;
        var itemGroup = project.Root.Elements(ns + "ItemGroup")
            .FirstOrDefault(group => group.Attribute("Condition") == null && group.Elements(ns + "Compile").Any());
        if (itemGroup == null)
        {
            itemGroup = new XElement(ns + "ItemGroup");
            project.Root.Add(itemGroup);
        }
        string include = Path.GetRelativePath(Path.GetDirectoryName(projectFile)!, fullPath).Replace('/', '\\');
        itemGroup.Add(new XElement(ns + "Compile", new XAttribute("Include", include), new XElement(ns + "SubType", "Code")));

        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        await SaveXmlAsync(source, fullPath, ct, overwrite: false);
        try
        {
            await SaveXmlAsync(project, projectFile, ct);
        }
        catch
        {
            File.Delete(fullPath);
            throw;
        }
    }

    public async Task<PlcItemResult> AddPouAsync(string plcProjPath, string name, string declaration, string implementation, string? innerXml = null, string folder = "POUs", CancellationToken ct = default)
    {
        await _editLock.WaitAsync(ct);
        try
        {
            string projFile = ResolvePlcProj(plcProjPath);
            string fullPath = GetNewSourcePath(projFile, name, folder, ".TcPOU");

            string idStr = "{" + Guid.NewGuid().ToString("D") + "}";

            string xmlContent =
$"""
<?xml version="1.0" encoding="utf-8"?>
<TcPlcObject Version="1.1.0.1">
  <POU Name="{name}" Id="{idStr}" SpecialFunc="None">
    <Declaration><![CDATA[{EscapeCData(declaration)}]]></Declaration>
    <Implementation>
      <ST><![CDATA[{EscapeCData(implementation)}]]></ST>
    </Implementation>
    {innerXml ?? ""}
  </POU>
</TcPlcObject>
""";

            await AddSourceAsync(projFile, fullPath, xmlContent, ct);

            return new PlcItemResult(true, name, "POU", fullPath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to add POU {Name}", name);
            return new PlcItemResult(false, name, "POU", null, ex.Message);
        }
        finally
        {
            _editLock.Release();
        }
    }

    public async Task<PlcItemResult> AddInterfaceAsync(string plcProjPath, string name, string declaration, string? innerXml = null, string folder = "ITFs", CancellationToken ct = default)
    {
        await _editLock.WaitAsync(ct);
        try
        {
            string projFile = ResolvePlcProj(plcProjPath);
            string fullPath = GetNewSourcePath(projFile, name, folder, ".TcIO");

            string idStr = "{" + Guid.NewGuid().ToString("D") + "}";

            string xmlContent =
$"""
<?xml version="1.0" encoding="utf-8"?>
<TcPlcObject Version="1.1.0.1">
  <Itf Name="{name}" Id="{idStr}">
    <Declaration><![CDATA[{EscapeCData(declaration)}]]></Declaration>
    {innerXml ?? ""}
  </Itf>
</TcPlcObject>
""";

            await AddSourceAsync(projFile, fullPath, xmlContent, ct);

            return new PlcItemResult(true, name, "Interface", fullPath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to add Interface {Name}", name);
            return new PlcItemResult(false, name, "Interface", null, ex.Message);
        }
        finally
        {
            _editLock.Release();
        }
    }

    public async Task<PlcItemResult> AddGvlAsync(string plcProjPath, string name, string declaration, string folder = "GVLs", CancellationToken ct = default)
    {
        await _editLock.WaitAsync(ct);
        try
        {
            string projFile = ResolvePlcProj(plcProjPath);
            string fullPath = GetNewSourcePath(projFile, name, folder, ".TcGVL");

            string idStr = "{" + Guid.NewGuid().ToString("D") + "}";

            string xmlContent =
$"""
<?xml version="1.0" encoding="utf-8"?>
<TcPlcObject Version="1.1.0.1">
  <GVL Name="{name}" Id="{idStr}">
    <Declaration><![CDATA[{EscapeCData(declaration)}]]></Declaration>
  </GVL>
</TcPlcObject>
""";

            await AddSourceAsync(projFile, fullPath, xmlContent, ct);

            return new PlcItemResult(true, name, "GVL", fullPath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to add GVL {Name}", name);
            return new PlcItemResult(false, name, "GVL", null, ex.Message);
        }
        finally
        {
            _editLock.Release();
        }
    }

    public async Task<PlcItemResult> AddDutAsync(string plcProjPath, string name, string declaration, string folder = "DUTs", CancellationToken ct = default)
    {
        await _editLock.WaitAsync(ct);
        try
        {
            string projFile = ResolvePlcProj(plcProjPath);
            string fullPath = GetNewSourcePath(projFile, name, folder, ".TcDUT");

            string idStr = "{" + Guid.NewGuid().ToString("D") + "}";

            string xmlContent =
$"""
<?xml version="1.0" encoding="utf-8"?>
<TcPlcObject Version="1.1.0.1">
  <DUT Name="{name}" Id="{idStr}">
    <Declaration><![CDATA[{EscapeCData(declaration)}]]></Declaration>
  </DUT>
</TcPlcObject>
""";

            await AddSourceAsync(projFile, fullPath, xmlContent, ct);

            return new PlcItemResult(true, name, "DUT", fullPath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to add DUT {Name}", name);
            return new PlcItemResult(false, name, "DUT", null, ex.Message);
        }
        finally
        {
            _editLock.Release();
        }
    }

    public Task<PlcListItemsResult> ListItemsAsync(string plcProjPath, CancellationToken ct = default)
    {
        string projectFile = plcProjPath;
        try
        {
            ct.ThrowIfCancellationRequested();
            projectFile = ResolvePlcProj(plcProjPath);
            string projectDirectory = Path.GetDirectoryName(projectFile)!;
            var items = GetSourceEntries(XDocument.Load(projectFile), projectFile)
                .Select(entry => entry.Path)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(path => new PlcProjectItem(
                    Path.GetFileNameWithoutExtension(path),
                    GetItemType(path),
                    Path.GetRelativePath(projectDirectory, path)))
                .OrderBy(item => item.RelativePath, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            return Task.FromResult(new PlcListItemsResult(true, projectFile, items));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Error listing PLC items in {Project}", projectFile);
            return Task.FromResult(new PlcListItemsResult(false, projectFile, [], ex.Message));
        }
    }

    private static string GetItemType(string sourcePath) => Path.GetExtension(sourcePath).ToUpperInvariant() switch
    {
        ".TCPOU" => "POU",
        ".TCGVL" => "GVL",
        ".TCDUT" => "DUT",
        ".TCIO" => "Interface",
        _ => "Unknown"
    };

    public async Task<PlcSourceContent> ReadSourceAsync(string plcProjPath, string name, CancellationToken ct = default)
    {
        try
        {
            string projFile = ResolvePlcProj(plcProjPath);

            string[] candidates = FindSourceFiles(projFile, name);
            if (candidates.Length == 0)
            {
                return new PlcSourceContent(false, name, "Unknown", null, null, $"Source file for '{name}' is not included in '{projFile}'.");
            }

            string filePath = candidates[0];
            string itemType = GetItemType(filePath);

            string xmlText = await File.ReadAllTextAsync(filePath, ct);
            var doc = XDocument.Parse(xmlText);

            var item = doc.Root?.Elements().FirstOrDefault() ?? throw new InvalidDataException("Invalid PLC source file structure.");
            string? decl = item.Element("Declaration")?.Value.Trim();
            string? impl = item.Element("Implementation")?.Element("ST")?.Value.Trim();

            return new PlcSourceContent(true, name, itemType, decl, impl);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error reading source for {Name}", name);
            return new PlcSourceContent(false, name, "Unknown", null, null, ex.Message);
        }
    }

    public async Task<PlcItemResult> UpdatePouAsync(string plcProjPath, string name, string declaration, string implementation, CancellationToken ct = default)
    {
        await _editLock.WaitAsync(ct);
        try
        {
            string projFile = ResolvePlcProj(plcProjPath);

            string[] candidates = FindSourceFiles(projFile, name, ".TcPOU");
            if (candidates.Length == 0)
            {
                return new PlcItemResult(false, name, "POU", null, $"POU file '{name}.TcPOU' not found.");
            }

            string filePath = candidates[0];
            string xmlText = await File.ReadAllTextAsync(filePath, ct);
            var doc = XDocument.Parse(xmlText);

            var pou = doc.Root?.Element("POU") ?? throw new InvalidDataException("Invalid TcPOU file structure.");
            var declElem = pou.Element("Declaration");
            if (declElem != null)
            {
                declElem.ReplaceNodes(new XCData(declaration));
            }
            else
            {
                pou.AddFirst(new XElement("Declaration", new XCData(declaration)));
            }

            var implementationElement = pou.Element("Implementation");
            var stElem = implementationElement?.Element("ST");
            if (stElem == null && implementationElement?.HasElements == true)
                throw new InvalidOperationException("The POU implementation uses a language other than Structured Text.");
            if (stElem != null)
            {
                stElem.ReplaceNodes(new XCData(implementation));
            }
            else
            {
                var implElem = implementationElement;
                if (implElem == null)
                {
                    implElem = new XElement("Implementation");
                    pou.Add(implElem);
                }
                implElem.Add(new XElement("ST", new XCData(implementation)));
            }

            await SaveXmlAsync(doc, filePath, ct);
            return new PlcItemResult(true, name, "POU", filePath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating POU {Name}", name);
            return new PlcItemResult(false, name, "POU", null, ex.Message);
        }
        finally
        {
            _editLock.Release();
        }
    }

    public async Task<PlcItemResult> UpdateDutAsync(string plcProjPath, string name, string declaration, CancellationToken ct = default)
    {
        await _editLock.WaitAsync(ct);
        try
        {
            string projFile = ResolvePlcProj(plcProjPath);
            string[] candidates = FindSourceFiles(projFile, name, ".TcDUT");
            if (candidates.Length == 0) return new PlcItemResult(false, name, "DUT", null, $"DUT '{name}.TcDUT' not found.");

            string filePath = candidates[0];
            string xmlText = await File.ReadAllTextAsync(filePath, ct);
            var doc = XDocument.Parse(xmlText);

            var item = doc.Root?.Element("DUT") ?? throw new InvalidDataException("Invalid DUT file structure.");
            SetDeclaration(item, declaration);

            await SaveXmlAsync(doc, filePath, ct);
            return new PlcItemResult(true, name, "DUT", filePath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating DUT {Name}", name);
            return new PlcItemResult(false, name, "DUT", null, ex.Message);
        }
        finally
        {
            _editLock.Release();
        }
    }

    public async Task<PlcItemResult> UpdateGvlAsync(string plcProjPath, string name, string declaration, CancellationToken ct = default)
    {
        await _editLock.WaitAsync(ct);
        try
        {
            string projFile = ResolvePlcProj(plcProjPath);
            string[] candidates = FindSourceFiles(projFile, name, ".TcGVL");
            if (candidates.Length == 0) return new PlcItemResult(false, name, "GVL", null, $"GVL '{name}.TcGVL' not found.");

            string filePath = candidates[0];
            string xmlText = await File.ReadAllTextAsync(filePath, ct);
            var doc = XDocument.Parse(xmlText);

            var item = doc.Root?.Element("GVL") ?? throw new InvalidDataException("Invalid GVL file structure.");
            SetDeclaration(item, declaration);

            await SaveXmlAsync(doc, filePath, ct);
            return new PlcItemResult(true, name, "GVL", filePath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating GVL {Name}", name);
            return new PlcItemResult(false, name, "GVL", null, ex.Message);
        }
        finally
        {
            _editLock.Release();
        }
    }

    public async Task<PlcItemResult> UpdateInterfaceAsync(string plcProjPath, string name, string declaration, string? innerXml = null, CancellationToken ct = default)
    {
        await _editLock.WaitAsync(ct);
        try
        {
            string projFile = ResolvePlcProj(plcProjPath);
            string[] candidates = FindSourceFiles(projFile, name, ".TcIO");
            if (candidates.Length == 0) return new PlcItemResult(false, name, "Interface", null, $"Interface '{name}.TcIO' not found.");

            string filePath = candidates[0];
            string xmlText = await File.ReadAllTextAsync(filePath, ct);
            var doc = XDocument.Parse(xmlText);
            var itf = doc.Root?.Element("Itf");
            if (itf == null) return new PlcItemResult(false, name, "Interface", null, "Invalid TcIO file structure.");

            SetDeclaration(itf, declaration);

            if (!string.IsNullOrWhiteSpace(innerXml))
            {
                itf.Elements("Method").Remove();
                itf.Elements("Property").Remove();
                var innerDoc = XElement.Parse($"<root>{innerXml}</root>");
                foreach (var el in innerDoc.Elements())
                {
                    itf.Add(el);
                }
            }

            await SaveXmlAsync(doc, filePath, ct);
            return new PlcItemResult(true, name, "Interface", filePath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating Interface {Name}", name);
            return new PlcItemResult(false, name, "Interface", null, ex.Message);
        }
        finally
        {
            _editLock.Release();
        }
    }

    private static void EnsureOwnerFolder(XElement owner, string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath)) return;

        string normalized = folderPath.Replace('/', '\\').Trim('\\');
        if (string.IsNullOrEmpty(normalized)) return;

        string[] segments = normalized.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        string currentPath = "";

        foreach (var segment in segments)
        {
            string segName = segment.Trim();
            if (string.IsNullOrEmpty(segName)) continue;

            var existingFolder = owner.Elements("Folder").FirstOrDefault(f =>
                string.Equals((string?)f.Attribute("Name"), segName, StringComparison.OrdinalIgnoreCase) &&
                (string.IsNullOrEmpty(currentPath)
                    ? (f.Attribute("FolderPath") == null || string.IsNullOrEmpty((string?)f.Attribute("FolderPath")))
                    : string.Equals((string?)f.Attribute("FolderPath"), currentPath + "\\", StringComparison.OrdinalIgnoreCase)));

            if (existingFolder == null)
            {
                string idStr = "{" + Guid.NewGuid().ToString("D") + "}";
                var newFolder = new XElement("Folder",
                    new XAttribute("Name", segName),
                    new XAttribute("Id", idStr)
                );
                if (!string.IsNullOrEmpty(currentPath))
                {
                    newFolder.Add(new XAttribute("FolderPath", currentPath + "\\"));
                }

                var lastFolder = owner.Elements("Folder").LastOrDefault();
                if (lastFolder != null)
                {
                    lastFolder.AddAfterSelf(newFolder);
                }
                else
                {
                    var impl = owner.Element("Implementation") ?? owner.Element("Declaration");
                    if (impl != null)
                    {
                        impl.AddAfterSelf(newFolder);
                    }
                    else
                    {
                        owner.Add(newFolder);
                    }
                }
            }

            currentPath = string.IsNullOrEmpty(currentPath) ? segName : $"{currentPath}\\{segName}";
        }
    }

    private static void ApplyItemFolder(XElement itemElem, XElement owner, string? folder)
    {
        if (folder == null) return;

        if (string.IsNullOrWhiteSpace(folder))
        {
            itemElem.Attribute("FolderPath")?.Remove();
            return;
        }

        string normalized = folder.Replace('/', '\\').Trim('\\');
        if (string.IsNullOrEmpty(normalized))
        {
            itemElem.Attribute("FolderPath")?.Remove();
            return;
        }

        EnsureOwnerFolder(owner, normalized);
        itemElem.SetAttributeValue("FolderPath", normalized + "\\");
    }

    public async Task<PlcItemResult> SetMethodAsync(string plcProjPath, string pouName, string methodName, string declaration, string implementation, string? accessModifier = null, string? folder = null, CancellationToken ct = default)
    {
        await _editLock.WaitAsync(ct);
        try
        {
            string projFile = ResolvePlcProj(plcProjPath);
            string[] candidates = FindSourceFiles(projFile, pouName, ".TcPOU");
            if (candidates.Length == 0) return new PlcItemResult(false, methodName, "Method", null, $"POU '{pouName}.TcPOU' not found.");

            string filePath = candidates[0];
            string xmlText = await File.ReadAllTextAsync(filePath, ct);
            var doc = XDocument.Parse(xmlText);
            var pou = doc.Descendants("POU").FirstOrDefault();
            if (pou == null) return new PlcItemResult(false, methodName, "Method", null, "Invalid TcPOU file structure.");

            string finalDecl = declaration.Trim();
            if (!string.IsNullOrWhiteSpace(accessModifier))
            {
                string modUpper = accessModifier.Trim().ToUpperInvariant();
                if (!finalDecl.Contains(modUpper, StringComparison.OrdinalIgnoreCase))
                {
                    finalDecl = finalDecl.StartsWith("METHOD", StringComparison.OrdinalIgnoreCase)
                        ? $"METHOD {modUpper}" + finalDecl.Substring(6)
                        : $"METHOD {modUpper} {methodName}\n{finalDecl}";
                }
            }

            var methodElem = pou.Elements("Method")
                .FirstOrDefault(m => string.Equals((string?)m.Attribute("Name"), methodName, StringComparison.OrdinalIgnoreCase));

            if (methodElem != null)
            {
                var decl = methodElem.Element("Declaration");
                if (decl != null) decl.ReplaceNodes(new XCData(finalDecl));
                var st = methodElem.Descendants("ST").FirstOrDefault();
                if (st != null) st.ReplaceNodes(new XCData(implementation));
                if (folder != null) ApplyItemFolder(methodElem, pou, folder);
            }
            else
            {
                string idStr = "{" + Guid.NewGuid().ToString("D") + "}";
                var newMethod = new XElement("Method",
                    new XAttribute("Name", methodName),
                    new XAttribute("Id", idStr),
                    new XElement("Declaration", new XCData(finalDecl)),
                    new XElement("Implementation", new XElement("ST", new XCData(implementation)))
                );
                if (!string.IsNullOrWhiteSpace(folder))
                {
                    ApplyItemFolder(newMethod, pou, folder);
                }
                pou.Add(newMethod);
            }

            await SaveXmlAsync(doc, filePath, ct);
            return new PlcItemResult(true, methodName, "Method", filePath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error setting Method {Name} in POU {Pou}", methodName, pouName);
            return new PlcItemResult(false, methodName, "Method", null, ex.Message);
        }
        finally
        {
            _editLock.Release();
        }
    }

    public async Task<PlcItemResult> SetPropertyAsync(string plcProjPath, string ownerName, string propertyName, string propertyType, string? getImplementation = null, string? setImplementation = null, string? accessModifier = null, string? folder = null, CancellationToken ct = default)
    {
        await _editLock.WaitAsync(ct);
        try
        {
            string projFile = ResolvePlcProj(plcProjPath);
            string[] candidates = FindSourceFiles(projFile, ownerName, ".TcPOU", ".TcIO");

            if (candidates.Length == 0) return new PlcItemResult(false, propertyName, "Property", null, $"Owner '{ownerName}' (.TcPOU or .TcIO) not found.");

            string filePath = candidates[0];
            bool isInterface = filePath.EndsWith(".TcIO", StringComparison.OrdinalIgnoreCase);
            string xmlText = await File.ReadAllTextAsync(filePath, ct);
            var doc = XDocument.Parse(xmlText);
            var owner = isInterface ? doc.Descendants("Itf").FirstOrDefault() : doc.Descendants("POU").FirstOrDefault();
            if (owner == null) return new PlcItemResult(false, propertyName, "Property", null, "Invalid owner file structure.");

            string modPrefix = !string.IsNullOrWhiteSpace(accessModifier) ? $"{accessModifier.Trim().ToUpperInvariant()} " : "";
            string propDecl = $"PROPERTY {modPrefix}{propertyName} : {propertyType}";

            var propElem = owner.Elements("Property")
                .FirstOrDefault(p => string.Equals((string?)p.Attribute("Name"), propertyName, StringComparison.OrdinalIgnoreCase));

            bool isNew = propElem == null;
            if (propElem == null)
            {
                propElem = new XElement("Property", new XAttribute("Name", propertyName),
                    new XAttribute("Id", $"{{{Guid.NewGuid():D}}}"));
                owner.Add(propElem);
            }

            SetDeclaration(propElem, propDecl);
            if (!isInterface || isNew || getImplementation != null)
                SetPropertyAccessor(propElem, "Get", getImplementation, isInterface);
            if (!isInterface || isNew || setImplementation != null)
                SetPropertyAccessor(propElem, "Set", setImplementation, isInterface);
            if (folder != null) ApplyItemFolder(propElem, owner, folder);

            await SaveXmlAsync(doc, filePath, ct);
            return new PlcItemResult(true, propertyName, "Property", filePath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error setting Property {Name} in {Owner}", propertyName, ownerName);
            return new PlcItemResult(false, propertyName, "Property", null, ex.Message);
        }
        finally
        {
            _editLock.Release();
        }
    }

    private static void SetPropertyAccessor(XElement property, string name, string? implementation, bool isInterface)
    {
        if (implementation == null && !isInterface) return;

        var accessor = property.Element(name);
        if (accessor == null)
        {
            accessor = new XElement(name, new XAttribute("Name", name),
                new XAttribute("Id", $"{{{Guid.NewGuid():D}}}"),
                new XElement("Declaration", new XCData(isInterface ? "" : "VAR\nEND_VAR")));
            property.Add(accessor);
        }
        if (isInterface) return;

        var implementationElement = accessor.Element("Implementation");
        if (implementationElement == null)
        {
            accessor.Add(new XElement("Implementation", new XElement("ST", new XCData(implementation!))));
            return;
        }

        var st = implementationElement.Element("ST");
        if (st != null)
        {
            st.ReplaceNodes(new XCData(implementation!));
        }
        else if (implementationElement.HasElements)
        {
            throw new InvalidOperationException($"The property {name} accessor uses a language other than Structured Text.");
        }
        else
        {
            implementationElement.Add(new XElement("ST", new XCData(implementation!)));
        }
    }

    public async Task<PlcItemResult> AddPouFolderAsync(string plcProjPath, string pouName, string folderName, CancellationToken ct = default)
    {
        await _editLock.WaitAsync(ct);
        try
        {
            string projFile = ResolvePlcProj(plcProjPath);
            string[] candidates = FindSourceFiles(projFile, pouName, ".TcPOU", ".TcIO");

            if (candidates.Length == 0) return new PlcItemResult(false, folderName, "Folder", null, $"POU or Interface '{pouName}' not found.");

            string filePath = candidates[0];
            bool isInterface = filePath.EndsWith(".TcIO", StringComparison.OrdinalIgnoreCase);
            string xmlText = await File.ReadAllTextAsync(filePath, ct);
            var doc = XDocument.Parse(xmlText);
            var owner = isInterface ? doc.Descendants("Itf").FirstOrDefault() : doc.Descendants("POU").FirstOrDefault();
            if (owner == null) return new PlcItemResult(false, folderName, "Folder", null, "Invalid POU or Interface file structure.");

            EnsureOwnerFolder(owner, folderName);

            await SaveXmlAsync(doc, filePath, ct);
            return new PlcItemResult(true, folderName, "Folder", filePath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error adding folder {Folder} in POU {Pou}", folderName, pouName);
            return new PlcItemResult(false, folderName, "Folder", null, ex.Message);
        }
        finally
        {
            _editLock.Release();
        }
    }

    public async Task<PlcItemResult> SetPouItemFolderAsync(string plcProjPath, string pouName, string itemName, string? folder = null, CancellationToken ct = default)
    {
        await _editLock.WaitAsync(ct);
        try
        {
            string projFile = ResolvePlcProj(plcProjPath);
            string[] candidates = FindSourceFiles(projFile, pouName, ".TcPOU", ".TcIO");

            if (candidates.Length == 0) return new PlcItemResult(false, itemName, "Item", null, $"POU or Interface '{pouName}' not found.");

            string filePath = candidates[0];
            bool isInterface = filePath.EndsWith(".TcIO", StringComparison.OrdinalIgnoreCase);
            string xmlText = await File.ReadAllTextAsync(filePath, ct);
            var doc = XDocument.Parse(xmlText);
            var owner = isInterface ? doc.Descendants("Itf").FirstOrDefault() : doc.Descendants("POU").FirstOrDefault();
            if (owner == null) return new PlcItemResult(false, itemName, "Item", null, "Invalid POU or Interface file structure.");

            var itemElem = owner.Elements()
                .FirstOrDefault(e => (e.Name == "Method" || e.Name == "Property" || e.Name == "Action" || e.Name == "Transition") &&
                                     string.Equals((string?)e.Attribute("Name"), itemName, StringComparison.OrdinalIgnoreCase));

            if (itemElem == null)
            {
                return new PlcItemResult(false, itemName, "Item", null, $"Item '{itemName}' not found in '{pouName}'.");
            }

            ApplyItemFolder(itemElem, owner, folder);

            await SaveXmlAsync(doc, filePath, ct);
            return new PlcItemResult(true, itemName, itemElem.Name.LocalName, filePath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error setting folder for item {Item} in POU {Pou}", itemName, pouName);
            return new PlcItemResult(false, itemName, "Item", null, ex.Message);
        }
        finally
        {
            _editLock.Release();
        }
    }

    public async Task<PlcItemResult> DeletePouFolderAsync(string plcProjPath, string pouName, string folderName, bool recursive = false, CancellationToken ct = default)
    {
        await _editLock.WaitAsync(ct);
        try
        {
            string projFile = ResolvePlcProj(plcProjPath);

            string? filePath = FindSourceFiles(projFile, pouName, ".TcPOU", ".TcIO").SingleOrDefault();

            if (filePath == null)
                return new PlcItemResult(false, folderName, "Folder", null, $"Owner POU/Interface '{pouName}' not found.");

            string xmlText = await File.ReadAllTextAsync(filePath, ct);
            var doc = XDocument.Parse(xmlText);
            var owner = doc.Descendants("POU").FirstOrDefault() ?? doc.Descendants("Itf").FirstOrDefault();
            if (owner == null) return new PlcItemResult(false, folderName, "Folder", filePath, "Invalid POU/Itf XML structure.");

            string normFolder = folderName.Replace('/', '\\').Trim('\\');
            string targetPrefix = normFolder + "\\";

            var targetFolder = owner.Elements("Folder")
                .FirstOrDefault(f => string.Equals((string?)f.Attribute("Name"), normFolder, StringComparison.OrdinalIgnoreCase) ||
                                     string.Equals(((string?)f.Attribute("FolderPath") ?? "") + (string?)f.Attribute("Name"), normFolder, StringComparison.OrdinalIgnoreCase));

            if (targetFolder == null)
            {
                return new PlcItemResult(false, folderName, "Folder", filePath, $"Folder '{folderName}' not found in '{pouName}'.");
            }

            var itemsInFolder = owner.Elements()
                .Where(e => {
                    string? fp = (string?)e.Attribute("FolderPath");
                    return fp != null && (fp.Equals(targetPrefix, StringComparison.OrdinalIgnoreCase) || fp.StartsWith(targetPrefix, StringComparison.OrdinalIgnoreCase));
                })
                .ToList();

            if (recursive)
            {
                foreach (var item in itemsInFolder) item.Remove();
                var subfolders = owner.Elements("Folder")
                    .Where(f => {
                        string? fp = (string?)f.Attribute("FolderPath");
                        return fp != null && (fp.Equals(targetPrefix, StringComparison.OrdinalIgnoreCase) || fp.StartsWith(targetPrefix, StringComparison.OrdinalIgnoreCase));
                    })
                    .ToList();
                foreach (var sf in subfolders) sf.Remove();
            }
            else
            {
                foreach (var item in itemsInFolder)
                {
                    item.Attribute("FolderPath")?.Remove();
                }
            }

            targetFolder.Remove();

            await SaveXmlAsync(doc, filePath, ct);
            return new PlcItemResult(true, folderName, "Folder", filePath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to delete folder {Folder} from {Pou}", folderName, pouName);
            return new PlcItemResult(false, folderName, "Folder", null, ex.Message);
        }
        finally
        {
            _editLock.Release();
        }
    }

    public Task<System.Collections.Generic.List<PlcLibraryInfo>> ListLibrariesAsync(string plcProjPath, CancellationToken ct = default)
    {
        string projFile = ResolvePlcProj(plcProjPath);
        var doc = XDocument.Load(projFile);
        XNamespace ns = doc.Root?.GetDefaultNamespace() ?? XNamespace.None;

        var result = new System.Collections.Generic.List<PlcLibraryInfo>();
        var refs = doc.Descendants(ns + "PlaceholderReference");
        foreach (var r in refs)
        {
            string name = (string?)r.Attribute("Include") ?? "";
            string? defRes = (string?)r.Element(ns + "DefaultResolution");
            string? nsVal = (string?)r.Element(ns + "Namespace");
            bool isSys = string.Equals((string?)r.Element(ns + "SystemLibrary"), "true", StringComparison.OrdinalIgnoreCase);
            if (!string.IsNullOrEmpty(name))
            {
                result.Add(new PlcLibraryInfo(name, defRes, nsVal, isSys));
            }
        }
        return Task.FromResult(result);
    }

    public async Task<PlcItemResult> AddLibraryAsync(string plcProjPath, string libraryName, string? defaultResolution = null, string? @namespace = null, CancellationToken ct = default)
    {
        await _editLock.WaitAsync(ct);
        try
        {
            string projFile = ResolvePlcProj(plcProjPath);
            var doc = XDocument.Load(projFile);
            XNamespace ns = doc.Root?.GetDefaultNamespace() ?? XNamespace.None;

            bool exists = doc.Descendants(ns + "PlaceholderReference")
                .Any(r => string.Equals((string?)r.Attribute("Include"), libraryName, StringComparison.OrdinalIgnoreCase));

            if (exists)
            {
                return new PlcItemResult(true, libraryName, "Library", projFile, $"Library '{libraryName}' already exists in project.");
            }

            var itemGroup = doc.Descendants(ns + "ItemGroup")
                .FirstOrDefault(g => g.Elements(ns + "PlaceholderReference").Any());

            if (itemGroup == null)
            {
                itemGroup = new XElement(ns + "ItemGroup");
                doc.Root?.Add(itemGroup);
            }

            string defRes = defaultResolution ?? $"{libraryName}, * (Beckhoff Automation GmbH)";
            string nsName = @namespace ?? libraryName;

            var newRef = new XElement(ns + "PlaceholderReference",
                new XAttribute("Include", libraryName),
                new XElement(ns + "DefaultResolution", defRes),
                new XElement(ns + "Namespace", nsName)
            );

            itemGroup.Add(newRef);
            await SaveXmlAsync(doc, projFile, ct);

            return new PlcItemResult(true, libraryName, "Library", projFile);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to add library {Name}", libraryName);
            return new PlcItemResult(false, libraryName, "Library", null, ex.Message);
        }
        finally
        {
            _editLock.Release();
        }
    }

    public async Task<PlcItemResult> RemoveLibraryAsync(string plcProjPath, string libraryName, CancellationToken ct = default)
    {
        await _editLock.WaitAsync(ct);
        try
        {
            string projFile = ResolvePlcProj(plcProjPath);
            var doc = XDocument.Load(projFile);
            XNamespace ns = doc.Root?.GetDefaultNamespace() ?? XNamespace.None;

            var target = doc.Descendants(ns + "PlaceholderReference")
                .FirstOrDefault(r => string.Equals((string?)r.Attribute("Include"), libraryName, StringComparison.OrdinalIgnoreCase));

            if (target == null)
            {
                return new PlcItemResult(false, libraryName, "Library", null, $"Library '{libraryName}' not found in project.");
            }

            target.Remove();
            await SaveXmlAsync(doc, projFile, ct);

            return new PlcItemResult(true, libraryName, "Library", projFile);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to remove library {Name}", libraryName);
            return new PlcItemResult(false, libraryName, "Library", null, ex.Message);
        }
        finally
        {
            _editLock.Release();
        }
    }

    public async Task<PlcItemResult> DeleteItemAsync(string plcProjPath, string itemName, CancellationToken ct = default)
    {
        await _editLock.WaitAsync(ct);
        try
        {
            string projFile = ResolvePlcProj(plcProjPath);
            var project = XDocument.Load(projFile);
            string? foundFile = FindSourceFiles(projFile, itemName).SingleOrDefault();
            if (foundFile == null)
            {
                return new PlcItemResult(false, itemName, "Item", null, $"Item '{itemName}' is not included in the project.");
            }

            var entries = GetSourceEntries(project, projFile)
                .Where(item => string.Equals(item.Path, foundFile, StringComparison.OrdinalIgnoreCase))
                .Select(item => item.Entry)
                .ToArray();
            string? pendingDelete = null;
            bool isLinked = entries.Any(entry => entry.Element(entry.Name.Namespace + "Link") != null);
            if (!isLinked && IsProjectLocalSource(projFile, foundFile) && File.Exists(foundFile))
            {
                pendingDelete = foundFile + $".{Guid.NewGuid():N}.tmp";
                File.Move(foundFile, pendingDelete);
            }

            try
            {
                entries.Remove();
                await SaveXmlAsync(project, projFile, ct);
            }
            catch
            {
                if (pendingDelete != null) File.Move(pendingDelete, foundFile);
                throw;
            }

            if (pendingDelete != null) File.Delete(pendingDelete);
            return new PlcItemResult(true, itemName, GetItemType(foundFile), foundFile);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to delete item {Name}", itemName);
            return new PlcItemResult(false, itemName, "Item", null, ex.Message);
        }
        finally
        {
            _editLock.Release();
        }
    }

    public async Task<PlcItemResult> DeleteMethodAsync(string plcProjPath, string pouName, string methodName, CancellationToken ct = default)
    {
        await _editLock.WaitAsync(ct);
        try
        {
            string projFile = ResolvePlcProj(plcProjPath);

            var files = FindSourceFiles(projFile, pouName, ".TcPOU");
            if (files.Length == 0)
            {
                return new PlcItemResult(false, methodName, "Method", null, $"POU '{pouName}' not found.");
            }

            string filePath = files[0];
            var doc = XDocument.Load(filePath);
            var root = doc.Root;
            var pou = root?.Element("POU");
            if (pou == null) return new PlcItemResult(false, methodName, "Method", filePath, "Invalid POU XML structure.");

            var target = pou.Elements("Method")
                .FirstOrDefault(m => string.Equals((string?)m.Attribute("Name"), methodName, StringComparison.OrdinalIgnoreCase));

            if (target == null)
            {
                return new PlcItemResult(false, methodName, "Method", filePath, $"Method '{methodName}' not found on POU '{pouName}'.");
            }

            target.Remove();
            await SaveXmlAsync(doc, filePath, ct);

            return new PlcItemResult(true, methodName, "Method", filePath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to delete method {Method} from {Pou}", methodName, pouName);
            return new PlcItemResult(false, methodName, "Method", null, ex.Message);
        }
        finally
        {
            _editLock.Release();
        }
    }

    public async Task<PlcItemResult> DeletePropertyAsync(string plcProjPath, string ownerName, string propertyName, CancellationToken ct = default)
    {
        await _editLock.WaitAsync(ct);
        try
        {
            string projFile = ResolvePlcProj(plcProjPath);

            string? filePath = FindSourceFiles(projFile, ownerName, ".TcPOU", ".TcIO").SingleOrDefault();

            if (filePath == null)
            {
                return new PlcItemResult(false, propertyName, "Property", null, $"Owner POU/Interface '{ownerName}' not found.");
            }

            var doc = XDocument.Load(filePath);
            var root = doc.Root;
            var owner = root?.Element("POU") ?? root?.Element("Itf");
            if (owner == null) return new PlcItemResult(false, propertyName, "Property", filePath, "Invalid POU/Itf XML structure.");

            var target = owner.Elements("Property")
                .FirstOrDefault(p => string.Equals((string?)p.Attribute("Name"), propertyName, StringComparison.OrdinalIgnoreCase));

            if (target == null)
            {
                return new PlcItemResult(false, propertyName, "Property", filePath, $"Property '{propertyName}' not found on '{ownerName}'.");
            }

            target.Remove();
            await SaveXmlAsync(doc, filePath, ct);

            return new PlcItemResult(true, propertyName, "Property", filePath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to delete property {Prop} from {Owner}", propertyName, ownerName);
            return new PlcItemResult(false, propertyName, "Property", null, ex.Message);
        }
        finally
        {
            _editLock.Release();
        }
    }

    public Task<PlcLintResult> LintProjectAsync(string plcProjPath, CancellationToken ct = default)
    {
        var violations = new List<PlcLintViolation>();
        int scannedCount = 0;

        try
        {
            string projFile = ResolvePlcProj(plcProjPath);
            string projDir = Path.GetDirectoryName(projFile)!;

            var plcFiles = GetSourceEntries(XDocument.Load(projFile), projFile)
                .Select(item => item.Path)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            scannedCount = plcFiles.Count;

            foreach (var file in plcFiles)
            {
                string relPath = Path.GetRelativePath(projDir, file);
                string fileName = Path.GetFileNameWithoutExtension(file);
                string ext = Path.GetExtension(file).ToLowerInvariant();

                try
                {
                    var doc = XDocument.Load(file);
                    var declElem = doc.Descendants("Declaration").FirstOrDefault();
                    var implElem = doc.Descendants("Implementation").FirstOrDefault();

                    string declText = declElem?.Value ?? "";
                    string implText = implElem?.Value ?? "";

                    string[] declLines = declText.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);

                    // 1. Rule: IEC_NO_FB_IN_GVL (Error)
                    if (ext == ".tcgvl")
                    {
                        for (int i = 0; i < declLines.Length; i++)
                        {
                            string line = declLines[i].Trim();
                            if (line.StartsWith("//") || line.StartsWith("(*")) continue;

                            if (Regex.IsMatch(line, @"\b\w+\s*:\s*FB_\w+", RegexOptions.IgnoreCase))
                            {
                                violations.Add(new PlcLintViolation(
                                    RuleId: "IEC_NO_FB_IN_GVL",
                                    Severity: "Error",
                                    FilePath: relPath,
                                    ItemName: fileName,
                                    LineNumber: i + 1,
                                    Message: $"Function Block instance declared in GVL: '{line}'. Function blocks maintain internal execution state and must not be declared in global variable lists.",
                                    Suggestion: "Instantiate the Function Block inside a PROGRAM (e.g. MAIN) or compose it inside a parent Function Block."
                                ));
                            }
                        }

                        // 2. Rule: IEC_QUALIFIED_ONLY_GVL (Warning)
                        if (!declText.Contains("qualified_only", StringComparison.OrdinalIgnoreCase))
                        {
                            violations.Add(new PlcLintViolation(
                                RuleId: "IEC_QUALIFIED_ONLY_GVL",
                                Severity: "Warning",
                                FilePath: relPath,
                                ItemName: fileName,
                                LineNumber: 1,
                                Message: $"GVL '{fileName}' is missing {{attribute 'qualified_only'}}.",
                                Suggestion: "Add {attribute 'qualified_only'} at the top of the GVL declaration to prevent global namespace collisions and require explicit scoping."
                            ));
                        }
                    }

                    // 3. Rule: SYNTAX_UNCLOSED_VAR_BLOCK (Error)
                    int varOpenCount = 0;
                    int varCloseCount = 0;
                    for (int i = 0; i < declLines.Length; i++)
                    {
                        string line = declLines[i].Trim();
                        if (line.StartsWith("//") || line.StartsWith("(*")) continue;

                        if (Regex.IsMatch(line, @"^\s*VAR(_INPUT|_OUTPUT|_IN_OUT|_GLOBAL|_TEMP|_STAT|_GENERIC)?\b", RegexOptions.IgnoreCase) &&
                            !Regex.IsMatch(line, @"\bEND_VAR\b", RegexOptions.IgnoreCase))
                        {
                            varOpenCount++;
                        }
                        if (Regex.IsMatch(line, @"\bEND_VAR\b", RegexOptions.IgnoreCase))
                        {
                            varCloseCount++;
                        }
                    }

                    if (varOpenCount != varCloseCount)
                    {
                        violations.Add(new PlcLintViolation(
                            RuleId: "SYNTAX_UNCLOSED_VAR_BLOCK",
                            Severity: "Error",
                            FilePath: relPath,
                            ItemName: fileName,
                            LineNumber: 1,
                            Message: $"Mismatched VAR blocks in '{fileName}': {varOpenCount} VAR opened vs {varCloseCount} END_VAR closed.",
                            Suggestion: "Verify that all VAR declaration blocks have matching END_VAR delimiters."
                        ));
                    }

                    // 4. Rule: STYLE_HUNGARIAN_NAMING (Warning)
                    bool insideVarBlock = false;
                    for (int i = 0; i < declLines.Length; i++)
                    {
                        string line = declLines[i].Trim();
                        if (line.StartsWith("//") || line.StartsWith("(*")) continue;

                        if (Regex.IsMatch(line, @"^\s*VAR(_INPUT|_OUTPUT|_IN_OUT|_GLOBAL|_TEMP|_STAT|_GENERIC)?\b", RegexOptions.IgnoreCase))
                        {
                            insideVarBlock = true;
                            continue;
                        }
                        if (Regex.IsMatch(line, @"\bEND_VAR\b", RegexOptions.IgnoreCase))
                        {
                            insideVarBlock = false;
                            continue;
                        }

                        if (insideVarBlock)
                        {
                            var match = Regex.Match(line, @"^\s*([a-zA-Z_]\w*)\s*:\s*([a-zA-Z_]\w*)(\([^)]*\))?\s*(:=.*)?;\s*($|//|\(\*)");
                            if (match.Success)
                            {
                                string vName = match.Groups[1].Value;
                                string vType = match.Groups[2].Value.ToUpperInvariant();

                                string? expectedPrefix = vType switch
                                {
                                    "BOOL" => "b",
                                    "INT" or "DINT" or "SINT" or "USINT" or "UINT" or "UDINT" or "ULINT" or "LINT" or "BYTE" or "WORD" or "DWORD" or "LWORD" => "n",
                                    "REAL" or "LREAL" => "f",
                                    "STRING" or "WSTRING" => "s",
                                    "TIME" or "LTIME" or "DATE" or "TOD" or "DT" => "t",
                                    _ when vType.StartsWith("ST_") => "st",
                                    _ when vType.StartsWith("E_") => "e",
                                    _ when vType.StartsWith("FB_") => "fb",
                                    _ when vType.StartsWith("I_") => "ip",
                                    _ => null
                                };

                                if (expectedPrefix != null && !vName.StartsWith(expectedPrefix, StringComparison.OrdinalIgnoreCase))
                                {
                                    violations.Add(new PlcLintViolation(
                                        RuleId: "STYLE_HUNGARIAN_NAMING",
                                        Severity: "Warning",
                                        FilePath: relPath,
                                        ItemName: fileName,
                                        LineNumber: i + 1,
                                        Message: $"Variable '{vName}' of type '{match.Groups[2].Value}' does not follow Hungarian notation prefix '{expectedPrefix}'.",
                                        Suggestion: $"Rename variable '{vName}' to '{expectedPrefix}{char.ToUpperInvariant(vName[0])}{vName.Substring(1)}'."
                                    ));
                                }
                            }
                        }
                    }

                    // 5. Rule: EMPTY_IMPLEMENTATION (Warning)
                    if (ext == ".tcpou")
                    {
                        bool isProgramOrFb = declText.Contains("PROGRAM ", StringComparison.OrdinalIgnoreCase) ||
                                             declText.Contains("FUNCTION_BLOCK ", StringComparison.OrdinalIgnoreCase);

                        if (isProgramOrFb && string.IsNullOrWhiteSpace(implText.Trim()))
                        {
                            violations.Add(new PlcLintViolation(
                                RuleId: "EMPTY_IMPLEMENTATION",
                                Severity: "Warning",
                                FilePath: relPath,
                                ItemName: fileName,
                                LineNumber: 1,
                                Message: $"POU '{fileName}' has empty ST implementation body.",
                                Suggestion: "Implement logic or add placeholder logic to prevent unhandled scan execution."
                            ));
                        }
                    }
                }
                catch (Exception fileEx)
                {
                    _logger.LogWarning(fileEx, "Could not lint file {File}", file);
                }
            }

            int errorCount = violations.Count(v => v.Severity == "Error");
            int warningCount = violations.Count(v => v.Severity == "Warning");

            _logger.LogInformation("Linted PLC project {Proj}: {Scanned} files, {Errors} errors, {Warnings} warnings",
                projFile, scannedCount, errorCount, warningCount);

            return Task.FromResult(new PlcLintResult(
                Success: true,
                PlcProjectPath: projFile,
                ScannedFileCount: scannedCount,
                ErrorCount: errorCount,
                WarningCount: warningCount,
                Violations: violations
            ));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to lint PLC project {Path}", plcProjPath);
            return Task.FromResult(new PlcLintResult(false, plcProjPath, 0, 0, 0, violations, ex.Message));
        }
    }

    public Task<PlcFindReferencesResult> FindReferencesAsync(string plcProjPath, string identifier, bool matchWholeWord = true, CancellationToken ct = default)
    {
        var matches = new List<PlcReferenceMatch>();
        try
        {
            if (string.IsNullOrWhiteSpace(identifier))
            {
                return Task.FromResult(new PlcFindReferencesResult(false, identifier, 0, matches, "Identifier cannot be empty."));
            }

            string projFile = ResolvePlcProj(plcProjPath);
            string projDir = Path.GetDirectoryName(projFile)!;

            string pattern = matchWholeWord
                ? @"\b" + Regex.Escape(identifier) + @"\b"
                : Regex.Escape(identifier);
            var regex = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.Compiled);

            var plcFiles = GetSourceEntries(XDocument.Load(projFile), projFile)
                .Select(item => item.Path)
                .Distinct(StringComparer.OrdinalIgnoreCase);

            foreach (var file in plcFiles)
            {
                string relPath = Path.GetRelativePath(projDir, file);
                string fileName = Path.GetFileNameWithoutExtension(file);
                string ext = Path.GetExtension(file).ToUpperInvariant();
                string itemType = ext switch
                {
                    ".TCPOU" => "POU",
                    ".TCGVL" => "GVL",
                    ".TCDUT" => "DUT",
                    ".TCIO" => "Interface",
                    _ => "Item"
                };

                try
                {
                    var doc = XDocument.Load(file);

                    // Scan Declaration
                    var declElem = doc.Descendants("Declaration").FirstOrDefault();
                    if (declElem != null && !string.IsNullOrEmpty(declElem.Value))
                    {
                        var lines = declElem.Value.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);
                        for (int i = 0; i < lines.Length; i++)
                        {
                            if (regex.IsMatch(lines[i]))
                            {
                                matches.Add(new PlcReferenceMatch(
                                    FilePath: relPath,
                                    ItemName: fileName,
                                    ItemType: itemType,
                                    Section: "Declaration",
                                    LineNumber: i + 1,
                                    LineContent: lines[i].Trim()
                                ));
                            }
                        }
                    }

                    // Scan Implementation(s) (including methods)
                    var implElems = doc.Descendants("Implementation").Descendants("ST");
                    foreach (var stElem in implElems)
                    {
                        if (string.IsNullOrEmpty(stElem.Value)) continue;

                        string parentMethodName = (string?)stElem.Ancestors("Method").FirstOrDefault()?.Attribute("Name") ?? "";
                        string section = string.IsNullOrEmpty(parentMethodName) ? "Implementation" : $"Method:{parentMethodName}";

                        var lines = stElem.Value.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);
                        for (int i = 0; i < lines.Length; i++)
                        {
                            if (regex.IsMatch(lines[i]))
                            {
                                matches.Add(new PlcReferenceMatch(
                                    FilePath: relPath,
                                    ItemName: fileName,
                                    ItemType: itemType,
                                    Section: section,
                                    LineNumber: i + 1,
                                    LineContent: lines[i].Trim()
                                ));
                            }
                        }
                    }
                }
                catch (Exception fEx)
                {
                    _logger.LogWarning(fEx, "Could not scan file {File} for references", file);
                }
            }

            return Task.FromResult(new PlcFindReferencesResult(true, identifier, matches.Count, matches));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to find references for {Id}", identifier);
            return Task.FromResult(new PlcFindReferencesResult(false, identifier, 0, matches, ex.Message));
        }
    }

    public async Task<PlcDiffResult> DiffSourceAsync(string plcProjPath, string itemA, string itemB, CancellationToken ct = default)
    {
        try
        {
            var resA = await ReadSourceAsync(plcProjPath, itemA, ct);
            if (!resA.Success)
            {
                return new PlcDiffResult(false, itemA, itemB, "", "", new(), false, $"Could not read '{itemA}': {resA.ErrorMessage}");
            }

            var resB = await ReadSourceAsync(plcProjPath, itemB, ct);
            if (!resB.Success)
            {
                return new PlcDiffResult(false, itemA, itemB, "", "", new(), false, $"Could not read '{itemB}': {resB.ErrorMessage}");
            }

            string fullA = FormatCleanSource(resA);
            string fullB = FormatCleanSource(resB);

            var diffLines = GenerateSimpleDiff(fullA, fullB);
            bool identical = string.Equals(fullA.Trim(), fullB.Trim(), StringComparison.Ordinal);

            return new PlcDiffResult(true, itemA, itemB, fullA, fullB, diffLines, identical);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to diff sources {A} and {B}", itemA, itemB);
            return new PlcDiffResult(false, itemA, itemB, "", "", new(), false, ex.Message);
        }
    }

    private static string FormatCleanSource(PlcSourceContent src)
    {
        var sb = new System.Text.StringBuilder();
        if (!string.IsNullOrWhiteSpace(src.Declaration))
        {
            sb.AppendLine("// === Declaration ===");
            sb.AppendLine(src.Declaration.Trim());
        }
        if (!string.IsNullOrWhiteSpace(src.Implementation))
        {
            sb.AppendLine();
            sb.AppendLine("// === Implementation ===");
            sb.AppendLine(src.Implementation.Trim());
        }
        return sb.ToString();
    }

    private static List<string> GenerateSimpleDiff(string textA, string textB)
    {
        var linesA = textA.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);
        var linesB = textB.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);

        var diff = new List<string>();
        int max = Math.Max(linesA.Length, linesB.Length);

        for (int i = 0; i < max; i++)
        {
            string? lA = i < linesA.Length ? linesA[i] : null;
            string? lB = i < linesB.Length ? linesB[i] : null;

            if (lA == lB)
            {
                diff.Add($"  {lA}");
            }
            else
            {
                if (lA != null) diff.Add($"- {lA}");
                if (lB != null) diff.Add($"+ {lB}");
            }
        }
        return diff;
    }
}

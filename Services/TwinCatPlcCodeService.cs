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
            if (files.Length > 0)
            {
                return Path.GetFullPath(files[0]);
            }
        }

        throw new FileNotFoundException($"Could not find a .plcproj file at or under: {path}");
    }

    public async Task<PlcItemResult> AddPouAsync(string plcProjPath, string name, string declaration, string implementation, string? innerXml = null, string folder = "POUs", CancellationToken ct = default)
    {
        try
        {
            string projFile = ResolvePlcProj(plcProjPath);
            string projDir = Path.GetDirectoryName(projFile)!;
            string targetDir = Path.Combine(projDir, folder);
            Directory.CreateDirectory(targetDir);

            string fileName = $"{name}.TcPOU";
            string relativePath = Path.Combine(folder, fileName).Replace('/', '\\');
            string fullPath = Path.Combine(targetDir, fileName);

            string idStr = "{" + Guid.NewGuid().ToString("D") + "}";

            string xmlContent =
$"""
<?xml version="1.0" encoding="utf-8"?>
<TcPlcObject Version="1.1.0.1">
  <POU Name="{name}" Id="{idStr}" SpecialFunc="None">
    <Declaration><![CDATA[{declaration}]]></Declaration>
    <Implementation>
      <ST><![CDATA[{implementation}]]></ST>
    </Implementation>
    {innerXml ?? ""}
  </POU>
</TcPlcObject>
""";

            await File.WriteAllTextAsync(fullPath, xmlContent, ct);
            EnsureProjectIncludesFile(projFile, relativePath);

            return new PlcItemResult(true, name, "POU", fullPath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to add POU {Name}", name);
            return new PlcItemResult(false, name, "POU", null, ex.Message);
        }
    }

    public async Task<PlcItemResult> AddInterfaceAsync(string plcProjPath, string name, string declaration, string? innerXml = null, string folder = "ITFs", CancellationToken ct = default)
    {
        try
        {
            string projFile = ResolvePlcProj(plcProjPath);
            string projDir = Path.GetDirectoryName(projFile)!;
            string targetDir = Path.Combine(projDir, folder);
            Directory.CreateDirectory(targetDir);

            string fileName = $"{name}.TcIO";
            string relativePath = Path.Combine(folder, fileName).Replace('/', '\\');
            string fullPath = Path.Combine(targetDir, fileName);

            string idStr = "{" + Guid.NewGuid().ToString("D") + "}";

            string xmlContent =
$"""
<?xml version="1.0" encoding="utf-8"?>
<TcPlcObject Version="1.1.0.1">
  <Itf Name="{name}" Id="{idStr}">
    <Declaration><![CDATA[{declaration}]]></Declaration>
    {innerXml ?? ""}
  </Itf>
</TcPlcObject>
""";

            await File.WriteAllTextAsync(fullPath, xmlContent, ct);
            EnsureProjectIncludesFile(projFile, relativePath);

            return new PlcItemResult(true, name, "Interface", fullPath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to add Interface {Name}", name);
            return new PlcItemResult(false, name, "Interface", null, ex.Message);
        }
    }

    public async Task<PlcItemResult> AddGvlAsync(string plcProjPath, string name, string declaration, string folder = "GVLs", CancellationToken ct = default)
    {
        try
        {
            string projFile = ResolvePlcProj(plcProjPath);
            string projDir = Path.GetDirectoryName(projFile)!;
            string targetDir = Path.Combine(projDir, folder);
            Directory.CreateDirectory(targetDir);

            string fileName = $"{name}.TcGVL";
            string relativePath = Path.Combine(folder, fileName).Replace('/', '\\');
            string fullPath = Path.Combine(targetDir, fileName);

            string idStr = "{" + Guid.NewGuid().ToString("D") + "}";

            string xmlContent =
$"""
<?xml version="1.0" encoding="utf-8"?>
<TcPlcObject Version="1.1.0.1">
  <GVL Name="{name}" Id="{idStr}">
    <Declaration><![CDATA[{declaration}]]></Declaration>
  </GVL>
</TcPlcObject>
""";

            await File.WriteAllTextAsync(fullPath, xmlContent, ct);
            EnsureProjectIncludesFile(projFile, relativePath);

            return new PlcItemResult(true, name, "GVL", fullPath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to add GVL {Name}", name);
            return new PlcItemResult(false, name, "GVL", null, ex.Message);
        }
    }

    public async Task<PlcItemResult> AddDutAsync(string plcProjPath, string name, string declaration, string folder = "DUTs", CancellationToken ct = default)
    {
        try
        {
            string projFile = ResolvePlcProj(plcProjPath);
            string projDir = Path.GetDirectoryName(projFile)!;
            string targetDir = Path.Combine(projDir, folder);
            Directory.CreateDirectory(targetDir);

            string fileName = $"{name}.TcDUT";
            string relativePath = Path.Combine(folder, fileName).Replace('/', '\\');
            string fullPath = Path.Combine(targetDir, fileName);

            string idStr = "{" + Guid.NewGuid().ToString("D") + "}";

            string xmlContent =
$"""
<?xml version="1.0" encoding="utf-8"?>
<TcPlcObject Version="1.1.0.1">
  <DUT Name="{name}" Id="{idStr}">
    <Declaration><![CDATA[{declaration}]]></Declaration>
  </DUT>
</TcPlcObject>
""";

            await File.WriteAllTextAsync(fullPath, xmlContent, ct);
            EnsureProjectIncludesFile(projFile, relativePath);

            return new PlcItemResult(true, name, "DUT", fullPath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to add DUT {Name}", name);
            return new PlcItemResult(false, name, "DUT", null, ex.Message);
        }
    }

    public async Task<PlcSourceContent> ReadSourceAsync(string plcProjPath, string name, CancellationToken ct = default)
    {
        try
        {
            string projFile = ResolvePlcProj(plcProjPath);
            string projDir = Path.GetDirectoryName(projFile)!;

            string[] candidates = Directory.GetFiles(projDir, $"{name}.Tc*", SearchOption.AllDirectories);
            if (candidates.Length == 0)
            {
                return new PlcSourceContent(false, name, "Unknown", null, null, $"Source file for '{name}' not found under {projDir}");
            }

            string filePath = candidates[0];
            string ext = Path.GetExtension(filePath).ToUpperInvariant();
            string itemType = ext switch
            {
                ".TCPOU" => "POU",
                ".TCGVL" => "GVL",
                ".TCDUT" => "DUT",
                _ => "Unknown"
            };

            string xmlText = await File.ReadAllTextAsync(filePath, ct);
            var doc = XDocument.Parse(xmlText);

            string? decl = doc.Descendants("Declaration").FirstOrDefault()?.Value?.Trim();
            string? impl = doc.Descendants("Implementation").Descendants("ST").FirstOrDefault()?.Value?.Trim();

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
        try
        {
            string projFile = ResolvePlcProj(plcProjPath);
            string projDir = Path.GetDirectoryName(projFile)!;

            string[] candidates = Directory.GetFiles(projDir, $"{name}.TcPOU", SearchOption.AllDirectories);
            if (candidates.Length == 0)
            {
                return new PlcItemResult(false, name, "POU", null, $"POU file '{name}.TcPOU' not found.");
            }

            string filePath = candidates[0];
            string xmlText = await File.ReadAllTextAsync(filePath, ct);
            var doc = XDocument.Parse(xmlText);

            var declElem = doc.Descendants("Declaration").FirstOrDefault();
            if (declElem != null)
            {
                declElem.ReplaceNodes(new XCData(declaration));
            }
            else
            {
                var pou = doc.Descendants("POU").FirstOrDefault() ?? doc.Root;
                pou?.AddFirst(new XElement("Declaration", new XCData(declaration)));
            }

            var stElem = doc.Descendants("Implementation").Descendants("ST").FirstOrDefault();
            if (stElem != null)
            {
                stElem.ReplaceNodes(new XCData(implementation));
            }
            else
            {
                var implElem = doc.Descendants("Implementation").FirstOrDefault();
                if (implElem == null)
                {
                    implElem = new XElement("Implementation");
                    var pou = doc.Descendants("POU").FirstOrDefault() ?? doc.Root;
                    pou?.Add(implElem);
                }
                implElem.Add(new XElement("ST", new XCData(implementation)));
            }

            doc.Save(filePath);
            return new PlcItemResult(true, name, "POU", filePath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating POU {Name}", name);
            return new PlcItemResult(false, name, "POU", null, ex.Message);
        }
    }

    public async Task<PlcItemResult> UpdateDutAsync(string plcProjPath, string name, string declaration, CancellationToken ct = default)
    {
        try
        {
            string projFile = ResolvePlcProj(plcProjPath);
            string projDir = Path.GetDirectoryName(projFile)!;
            string[] candidates = Directory.GetFiles(projDir, $"{name}.TcDUT", SearchOption.AllDirectories);
            if (candidates.Length == 0) return new PlcItemResult(false, name, "DUT", null, $"DUT '{name}.TcDUT' not found.");

            string filePath = candidates[0];
            string xmlText = await File.ReadAllTextAsync(filePath, ct);
            var doc = XDocument.Parse(xmlText);

            var decl = doc.Descendants("Declaration").FirstOrDefault();
            if (decl != null) decl.ReplaceNodes(new XCData(declaration));

            doc.Save(filePath);
            return new PlcItemResult(true, name, "DUT", filePath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating DUT {Name}", name);
            return new PlcItemResult(false, name, "DUT", null, ex.Message);
        }
    }

    public async Task<PlcItemResult> UpdateGvlAsync(string plcProjPath, string name, string declaration, CancellationToken ct = default)
    {
        try
        {
            string projFile = ResolvePlcProj(plcProjPath);
            string projDir = Path.GetDirectoryName(projFile)!;
            string[] candidates = Directory.GetFiles(projDir, $"{name}.TcGVL", SearchOption.AllDirectories);
            if (candidates.Length == 0) return new PlcItemResult(false, name, "GVL", null, $"GVL '{name}.TcGVL' not found.");

            string filePath = candidates[0];
            string xmlText = await File.ReadAllTextAsync(filePath, ct);
            var doc = XDocument.Parse(xmlText);

            var decl = doc.Descendants("Declaration").FirstOrDefault();
            if (decl != null) decl.ReplaceNodes(new XCData(declaration));

            doc.Save(filePath);
            return new PlcItemResult(true, name, "GVL", filePath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating GVL {Name}", name);
            return new PlcItemResult(false, name, "GVL", null, ex.Message);
        }
    }

    public async Task<PlcItemResult> UpdateInterfaceAsync(string plcProjPath, string name, string declaration, string? innerXml = null, CancellationToken ct = default)
    {
        try
        {
            string projFile = ResolvePlcProj(plcProjPath);
            string projDir = Path.GetDirectoryName(projFile)!;
            string[] candidates = Directory.GetFiles(projDir, $"{name}.TcIO", SearchOption.AllDirectories);
            if (candidates.Length == 0) return new PlcItemResult(false, name, "Interface", null, $"Interface '{name}.TcIO' not found.");

            string filePath = candidates[0];
            string xmlText = await File.ReadAllTextAsync(filePath, ct);
            var doc = XDocument.Parse(xmlText);
            var itf = doc.Descendants("Itf").FirstOrDefault();
            if (itf == null) return new PlcItemResult(false, name, "Interface", null, "Invalid TcIO file structure.");

            var decl = itf.Element("Declaration");
            if (decl != null) decl.ReplaceNodes(new XCData(declaration));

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

            doc.Save(filePath);
            return new PlcItemResult(true, name, "Interface", filePath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating Interface {Name}", name);
            return new PlcItemResult(false, name, "Interface", null, ex.Message);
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
        try
        {
            string projFile = ResolvePlcProj(plcProjPath);
            string projDir = Path.GetDirectoryName(projFile)!;
            string[] candidates = Directory.GetFiles(projDir, $"{pouName}.TcPOU", SearchOption.AllDirectories);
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

            doc.Save(filePath);
            return new PlcItemResult(true, methodName, "Method", filePath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error setting Method {Name} in POU {Pou}", methodName, pouName);
            return new PlcItemResult(false, methodName, "Method", null, ex.Message);
        }
    }

    public async Task<PlcItemResult> SetPropertyAsync(string plcProjPath, string ownerName, string propertyName, string propertyType, string? getImplementation = null, string? setImplementation = null, string? accessModifier = null, string? folder = null, CancellationToken ct = default)
    {
        try
        {
            string projFile = ResolvePlcProj(plcProjPath);
            string projDir = Path.GetDirectoryName(projFile)!;
            string[] candidates = Directory.GetFiles(projDir, $"{ownerName}.Tc*", SearchOption.AllDirectories)
                .Where(f => f.EndsWith(".TcPOU", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".TcIO", StringComparison.OrdinalIgnoreCase))
                .ToArray();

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

            if (propElem != null)
            {
                propElem.Element("Declaration")?.ReplaceNodes(new XCData(propDecl));
                if (getImplementation != null)
                {
                    var st = propElem.Element("Get")?.Descendants("ST").FirstOrDefault();
                    if (st != null) st.ReplaceNodes(new XCData(getImplementation));
                }
                if (setImplementation != null)
                {
                    var st = propElem.Element("Set")?.Descendants("ST").FirstOrDefault();
                    if (st != null) st.ReplaceNodes(new XCData(setImplementation));
                }
                if (folder != null) ApplyItemFolder(propElem, owner, folder);
            }
            else
            {
                string idStr = "{" + Guid.NewGuid().ToString("D") + "}";
                var newProp = new XElement("Property",
                    new XAttribute("Name", propertyName),
                    new XAttribute("Id", idStr),
                    new XElement("Declaration", new XCData(propDecl))
                );

                if (getImplementation != null || isInterface)
                {
                    string getId = "{" + Guid.NewGuid().ToString("D") + "}";
                    var getElem = new XElement("Get",
                        new XAttribute("Name", "Get"),
                        new XAttribute("Id", getId),
                        new XElement("Declaration", new XCData(isInterface ? "" : "VAR\nEND_VAR"))
                    );
                    if (!isInterface && getImplementation != null)
                    {
                        getElem.Add(new XElement("Implementation", new XElement("ST", new XCData(getImplementation))));
                    }
                    newProp.Add(getElem);
                }

                if (setImplementation != null || isInterface)
                {
                    string setId = "{" + Guid.NewGuid().ToString("D") + "}";
                    var setElem = new XElement("Set",
                        new XAttribute("Name", "Set"),
                        new XAttribute("Id", setId),
                        new XElement("Declaration", new XCData(isInterface ? "" : "VAR\nEND_VAR"))
                    );
                    if (!isInterface && setImplementation != null)
                    {
                        setElem.Add(new XElement("Implementation", new XElement("ST", new XCData(setImplementation))));
                    }
                    newProp.Add(setElem);
                }

                if (!string.IsNullOrWhiteSpace(folder))
                {
                    ApplyItemFolder(newProp, owner, folder);
                }

                owner.Add(newProp);
            }

            doc.Save(filePath);
            return new PlcItemResult(true, propertyName, "Property", filePath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error setting Property {Name} in {Owner}", propertyName, ownerName);
            return new PlcItemResult(false, propertyName, "Property", null, ex.Message);
        }
    }

    public async Task<PlcItemResult> AddPouFolderAsync(string plcProjPath, string pouName, string folderName, CancellationToken ct = default)
    {
        try
        {
            string projFile = ResolvePlcProj(plcProjPath);
            string projDir = Path.GetDirectoryName(projFile)!;
            string[] candidates = Directory.GetFiles(projDir, $"{pouName}.Tc*", SearchOption.AllDirectories)
                .Where(f => f.EndsWith(".TcPOU", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".TcIO", StringComparison.OrdinalIgnoreCase))
                .ToArray();

            if (candidates.Length == 0) return new PlcItemResult(false, folderName, "Folder", null, $"POU or Interface '{pouName}' not found.");

            string filePath = candidates[0];
            bool isInterface = filePath.EndsWith(".TcIO", StringComparison.OrdinalIgnoreCase);
            string xmlText = await File.ReadAllTextAsync(filePath, ct);
            var doc = XDocument.Parse(xmlText);
            var owner = isInterface ? doc.Descendants("Itf").FirstOrDefault() : doc.Descendants("POU").FirstOrDefault();
            if (owner == null) return new PlcItemResult(false, folderName, "Folder", null, "Invalid POU or Interface file structure.");

            EnsureOwnerFolder(owner, folderName);

            doc.Save(filePath);
            return new PlcItemResult(true, folderName, "Folder", filePath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error adding folder {Folder} in POU {Pou}", folderName, pouName);
            return new PlcItemResult(false, folderName, "Folder", null, ex.Message);
        }
    }

    public async Task<PlcItemResult> SetPouItemFolderAsync(string plcProjPath, string pouName, string itemName, string? folder = null, CancellationToken ct = default)
    {
        try
        {
            string projFile = ResolvePlcProj(plcProjPath);
            string projDir = Path.GetDirectoryName(projFile)!;
            string[] candidates = Directory.GetFiles(projDir, $"{pouName}.Tc*", SearchOption.AllDirectories)
                .Where(f => f.EndsWith(".TcPOU", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".TcIO", StringComparison.OrdinalIgnoreCase))
                .ToArray();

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

            doc.Save(filePath);
            return new PlcItemResult(true, itemName, itemElem.Name.LocalName, filePath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error setting folder for item {Item} in POU {Pou}", itemName, pouName);
            return new PlcItemResult(false, itemName, "Item", null, ex.Message);
        }
    }

    public async Task<PlcItemResult> DeletePouFolderAsync(string plcProjPath, string pouName, string folderName, bool recursive = false, CancellationToken ct = default)
    {
        try
        {
            string projFile = ResolvePlcProj(plcProjPath);
            string projectDir = Path.GetDirectoryName(projFile)!;

            string? filePath = null;
            var pouFiles = Directory.GetFiles(projectDir, $"{pouName}.TcPOU", SearchOption.AllDirectories);
            if (pouFiles.Length > 0) filePath = pouFiles[0];
            else
            {
                var ioFiles = Directory.GetFiles(projectDir, $"{pouName}.TcIO", SearchOption.AllDirectories);
                if (ioFiles.Length > 0) filePath = ioFiles[0];
            }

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

            doc.Save(filePath);
            return new PlcItemResult(true, folderName, "Folder", filePath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to delete folder {Folder} from {Pou}", folderName, pouName);
            return new PlcItemResult(false, folderName, "Folder", null, ex.Message);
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
            await using var stream = File.Create(projFile);
            await doc.SaveAsync(stream, SaveOptions.None, ct);

            return new PlcItemResult(true, libraryName, "Library", projFile);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to add library {Name}", libraryName);
            return new PlcItemResult(false, libraryName, "Library", null, ex.Message);
        }
    }

    public async Task<PlcItemResult> RemoveLibraryAsync(string plcProjPath, string libraryName, CancellationToken ct = default)
    {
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
            await using var stream = File.Create(projFile);
            await doc.SaveAsync(stream, SaveOptions.None, ct);

            return new PlcItemResult(true, libraryName, "Library", projFile);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to remove library {Name}", libraryName);
            return new PlcItemResult(false, libraryName, "Library", null, ex.Message);
        }
    }

    private static void EnsureProjectIncludesFile(string projFilePath, string relativeIncludePath)
    {
        var doc = XDocument.Load(projFilePath);
        XNamespace ns = doc.Root?.GetDefaultNamespace() ?? XNamespace.None;

        bool alreadyIncluded = doc.Descendants(ns + "Compile")
            .Any(c => string.Equals((string?)c.Attribute("Include"), relativeIncludePath, StringComparison.OrdinalIgnoreCase));

        if (alreadyIncluded) return;

        var compileItemGroup = doc.Descendants(ns + "ItemGroup")
            .FirstOrDefault(g => g.Elements(ns + "Compile").Any());

        if (compileItemGroup == null)
        {
            compileItemGroup = new XElement(ns + "ItemGroup");
            doc.Root?.Add(compileItemGroup);
        }

        var newCompile = new XElement(ns + "Compile",
            new XAttribute("Include", relativeIncludePath),
            new XElement(ns + "SubType", "Code")
        );

        compileItemGroup.Add(newCompile);
        doc.Save(projFilePath);
    }

    public async Task<PlcItemResult> DeleteItemAsync(string plcProjPath, string itemName, CancellationToken ct = default)
    {
        try
        {
            await Task.Yield();
            string projFile = ResolvePlcProj(plcProjPath);
            string projectDir = Path.GetDirectoryName(projFile)!;

            string[] candidateExtensions = [".TcPOU", ".TcDUT", ".TcGVL", ".TcIO"];
            string? foundFile = null;
            string itemType = "Item";

            foreach (var ext in candidateExtensions)
            {
                var files = Directory.GetFiles(projectDir, $"{itemName}{ext}", SearchOption.AllDirectories);
                if (files.Length > 0)
                {
                    foundFile = files[0];
                    itemType = ext.Substring(3);
                    break;
                }
            }

            if (foundFile == null)
            {
                return new PlcItemResult(false, itemName, itemType, null, $"Item '{itemName}' (.TcPOU/.TcDUT/.TcGVL/.TcIO) not found in project.");
            }

            File.Delete(foundFile);
            RemoveProjectIncludeFile(projFile, foundFile);

            return new PlcItemResult(true, itemName, itemType, foundFile);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to delete item {Name}", itemName);
            return new PlcItemResult(false, itemName, "Item", null, ex.Message);
        }
    }

    public async Task<PlcItemResult> DeleteMethodAsync(string plcProjPath, string pouName, string methodName, CancellationToken ct = default)
    {
        try
        {
            string projFile = ResolvePlcProj(plcProjPath);
            string projectDir = Path.GetDirectoryName(projFile)!;

            var files = Directory.GetFiles(projectDir, $"{pouName}.TcPOU", SearchOption.AllDirectories);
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
            await using var stream = File.Create(filePath);
            await doc.SaveAsync(stream, SaveOptions.None, ct);

            return new PlcItemResult(true, methodName, "Method", filePath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to delete method {Method} from {Pou}", methodName, pouName);
            return new PlcItemResult(false, methodName, "Method", null, ex.Message);
        }
    }

    public async Task<PlcItemResult> DeletePropertyAsync(string plcProjPath, string ownerName, string propertyName, CancellationToken ct = default)
    {
        try
        {
            string projFile = ResolvePlcProj(plcProjPath);
            string projectDir = Path.GetDirectoryName(projFile)!;

            string? filePath = null;
            var pouFiles = Directory.GetFiles(projectDir, $"{ownerName}.TcPOU", SearchOption.AllDirectories);
            if (pouFiles.Length > 0) filePath = pouFiles[0];
            else
            {
                var ioFiles = Directory.GetFiles(projectDir, $"{ownerName}.TcIO", SearchOption.AllDirectories);
                if (ioFiles.Length > 0) filePath = ioFiles[0];
            }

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
            await using var stream = File.Create(filePath);
            await doc.SaveAsync(stream, SaveOptions.None, ct);

            return new PlcItemResult(true, propertyName, "Property", filePath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to delete property {Prop} from {Owner}", propertyName, ownerName);
            return new PlcItemResult(false, propertyName, "Property", null, ex.Message);
        }
    }

    private static void RemoveProjectIncludeFile(string projFilePath, string fullFilePath)
    {
        try
        {
            string projectDir = Path.GetDirectoryName(projFilePath)!;
            string relativePath = Path.GetRelativePath(projectDir, fullFilePath).Replace('/', '\\');

            var doc = XDocument.Load(projFilePath);
            XNamespace ns = doc.Root?.GetDefaultNamespace() ?? XNamespace.None;

            var target = doc.Descendants(ns + "Compile")
                .FirstOrDefault(c => {
                    string? inc = (string?)c.Attribute("Include");
                    if (inc == null) return false;
                    return string.Equals(inc, relativePath, StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(Path.GetFileName(inc), Path.GetFileName(fullFilePath), StringComparison.OrdinalIgnoreCase);
                });

            if (target != null)
            {
                target.Remove();
                doc.Save(projFilePath);
            }
        }
        catch { }
    }

    public Task<PlcLintResult> LintProjectAsync(string plcProjPath, CancellationToken ct = default)
    {
        var violations = new List<PlcLintViolation>();
        int scannedCount = 0;

        try
        {
            string projFile = ResolvePlcProj(plcProjPath);
            string projDir = Path.GetDirectoryName(projFile)!;

            var plcFiles = Directory.EnumerateFiles(projDir, "*.*", SearchOption.AllDirectories)
                .Where(f => {
                    string ext = Path.GetExtension(f).ToLowerInvariant();
                    return ext is ".tcpou" or ".tcgvl" or ".tcdut" or ".tcio";
                })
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

                        if (Regex.IsMatch(line, @"^\s*VAR(_INPUT|_OUTPUT|_IN_OUT|_GLOBAL|_TEMP|_STAT)?\b", RegexOptions.IgnoreCase) &&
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

                        if (Regex.IsMatch(line, @"^\s*VAR(_INPUT|_OUTPUT|_IN_OUT|_GLOBAL|_TEMP|_STAT)?\b", RegexOptions.IgnoreCase))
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

            var plcFiles = Directory.EnumerateFiles(projDir, "*.*", SearchOption.AllDirectories)
                .Where(f => {
                    string ext = Path.GetExtension(f).ToLowerInvariant();
                    return ext is ".tcpou" or ".tcgvl" or ".tcdut" or ".tcio";
                });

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

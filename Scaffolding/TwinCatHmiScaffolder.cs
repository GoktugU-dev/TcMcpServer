using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace TcMcpServer.Scaffolding;

internal sealed record HmiSolution(
    string SolutionPath, string HmiProjectPath, string ControlProjectPath,
    string SolutionGuid, string HmiGuid, string ControlGuid, string ControlName)
{
    public bool Success => true;
}

internal static class TwinCatHmiScaffolder
{
    private const string HmiProjectType = "{FE7A1B72-C5B7-4D7C-BB7D-76384D4DE8E1}";
    private const string ControlProjectType = "{3B740506-4966-4147-AB1F-357FE08946EA}";
    private static readonly string[] CertificateFields =
    [
        "CERTIFICATE", "KEY", "KEYPASSWORD", "SELFSIGNEDROOTCA", "SELFSIGNEDROOTCAKEY"
    ];

    public static HmiSolution Create(string destination, string solution, string hmi, string control, string sample,
        string tsVersion, CancellationToken ct)
    {
        ValidateFileName(solution, nameof(solution));
        ValidateFileName(hmi, nameof(hmi));
        ValidateFileName(control, nameof(control));
        if (!Regex.IsMatch(control, @"\A[A-Za-z_][A-Za-z0-9_]*(?:\.[A-Za-z_][A-Za-z0-9_]*)*\z") ||
            string.Equals(hmi, control, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Use distinct project names and a control library name with dot-separated identifiers.");
        if (!Regex.IsMatch(sample, @"\A[A-Za-z_][A-Za-z0-9_]*\z") ||
            new[] { "Fonts", "Images", "Properties", "Server", "Themes", "bin", "obj", "packages" }
                .Contains(sample, StringComparer.OrdinalIgnoreCase))
            throw new ArgumentException("Use a unique identifier for the sample control name.");
        ValidateFileName(sample, nameof(sample));
        if (!Regex.IsMatch(tsVersion, @"\A[0-9]+(?:\.[0-9]+){1,3}(?:-[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)*)?(?:\+[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)*)?\z"))
            throw new ArgumentException("Use a valid TypeScript MSBuild package version.");

        string destinationPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
        string output = string.Equals(Path.GetFileName(destinationPath), solution, StringComparison.OrdinalIgnoreCase)
            ? destinationPath : Path.Combine(destinationPath, solution);
        bool useEmptyOutput = Directory.Exists(output);
        if (File.Exists(output) || (useEmptyOutput && (
            File.GetAttributes(output).HasFlag(FileAttributes.ReparsePoint) || Directory.EnumerateFileSystemEntries(output).Any())))
            throw new IOException($"Output path is already in use: {output}");

        string templateRoot = FindTemplateDirectory();
        var packages = GetPackageParameters(tsVersion);
        Guid solutionGuid = Guid.NewGuid();
        Guid hmiGuid = Guid.NewGuid();
        Guid controlGuid = Guid.NewGuid();
        string hmiProject = hmi + ".hmiproj";
        string controlProject = control + ".hmiextproj";
        string controlNamespace = control.Replace('.', '_');

        string parent = Path.GetDirectoryName(output) ?? throw new IOException("The output needs a parent directory.");
        Directory.CreateDirectory(parent);
        // Stage alongside the output so publishing is a same-volume rename.
        string siblingStaging = Path.Combine(parent, ".tcmcp-hmi-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(siblingStaging);

        try
        {
            string appDirectory = Path.Combine(siblingStaging, hmi);
            string controlDirectory = Path.Combine(siblingStaging, control);
            CopyProject(Path.Combine(templateRoot, "StarterPrj_PackagesConfig", "StarterPrj.vstemplate"),
                appDirectory, hmiProject, hmi, hmiGuid, sample, packages, ct);
            CopyProject(Path.Combine(templateRoot, "Framework", "FrameworkPrj_PackagesConfig", "FrameworkPrj.vstemplate"),
                controlDirectory, controlProject, control, controlGuid, sample, packages, ct);

            string appPath = Path.Combine(appDirectory, hmiProject);
            string controlPath = Path.Combine(controlDirectory, controlProject);
            var app = XDocument.Load(appPath, LoadOptions.PreserveWhitespace);
            XNamespace ns = app.Root!.Name.Namespace;
            app.Root.Add(new XElement(ns + "ItemGroup", new XElement(ns + "ProjectReference",
                new XAttribute("Include", Path.Combine("..", control, controlProject)),
                new XElement(ns + "Name", control), new XElement(ns + "Project", controlGuid.ToString("B")))));
            app.Save(appPath, SaveOptions.DisableFormatting);

            SetEngineeringPorts(appPath, basePort: 3002, authPort: 13000, publicPort: 3443);
            SetEngineeringPorts(controlPath, basePort: 3003, authPort: 13002, publicPort: 3444);
            ConfigureServer(appDirectory, hmi, control, packages, basePort: 3002, authPort: 13000);
            ConfigureServer(controlDirectory, control, null, packages, basePort: 3003, authPort: 13002);
            RegisterControl(appDirectory, control, controlNamespace, sample);
            File.WriteAllText(Path.Combine(siblingStaging, solution + ".sln"),
                CreateSolutionText(solutionGuid, hmi, hmiGuid, hmiProject, control, controlGuid, controlProject));

            ct.ThrowIfCancellationRequested();
            if (useEmptyOutput)
                Directory.Delete(output);
            Directory.Move(siblingStaging, output);
            return new HmiSolution(Path.Combine(output, solution + ".sln"), Path.Combine(output, hmi, hmiProject),
                Path.Combine(output, control, controlProject), solutionGuid.ToString("B").ToUpperInvariant(),
                hmiGuid.ToString("B").ToUpperInvariant(), controlGuid.ToString("B").ToUpperInvariant(), sample);
        }
        finally
        {
            if (Directory.Exists(siblingStaging))
                Directory.Delete(siblingStaging, recursive: true);
        }
    }

    private static void CopyProject(string manifestPath, string output, string projectFile, string name, Guid guid,
        string sample, Dictionary<string, string> packages, CancellationToken ct)
    {
        string source = Path.GetDirectoryName(manifestPath)!;
        var manifest = XDocument.Load(manifestPath);
        XNamespace ns = manifest.Root!.Name.Namespace;
        XElement project = manifest.Root.Element(ns + "TemplateContent")?.Element(ns + "Project") ??
            throw new InvalidDataException("The installed TwinCAT project template has no project descriptor.");
        string safeName = Regex.Replace(name, @"[^\p{L}\p{N}_]", "_");
        if (!char.IsLetter(safeName[0]) && safeName[0] != '_')
            safeName = "_" + safeName;

        var parameters = new Dictionary<string, string>(packages, StringComparer.Ordinal)
        {
            ["$safeprojectname$Control"] = sample,
            ["$safeprojectname$"] = safeName,
            ["$safeprojectname2$"] = safeName,
            ["$safeprojectname_cleaned$"] = safeName,
            ["$default_namespace$"] = safeName,
            ["$projectname_tchmi_physical$"] = name,
            ["$projectname_tchmi$"] = sample,
            ["$projectdescription$"] = "TwinCAT HMI Framework control project.",
            ["$guid1$"] = guid.ToString("B"),
            ["$Configuration_RelativePath_To_Packages$"] = @"..\",
            ["$relativedestinationdirectory$"] = "../../.hmiframework",
            ["$time$"] = DateTime.UtcNow.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            ["$year$"] = DateTime.UtcNow.Year.ToString(System.Globalization.CultureInfo.InvariantCulture)
        };
        var tokens = new Regex(string.Join("|", parameters.Keys.OrderByDescending(key => key.Length).Select(Regex.Escape)));
        string Expand(string value) => tokens.Replace(value, match => parameters[match.Value]);

        void CopyFile(string from, string relative, bool expand)
        {
            ct.ThrowIfCancellationRequested();
            string target = ResolveChild(output, Expand(relative));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            string input = ResolveChild(source, from);
            if (expand)
                File.WriteAllText(target, Expand(File.ReadAllText(input)));
            else
                File.Copy(input, target);
        }

        Directory.CreateDirectory(output);
        CopyFile((string?)project.Attribute("File") ?? throw new InvalidDataException("Missing project file."), projectFile, true);
        foreach (XElement folder in project.Elements(ns + "Folder"))
        {
            string relative = (string?)folder.Attribute("TargetFolderName") ?? (string?)folder.Attribute("Name") ?? "";
            if (relative.Length != 0)
                Directory.CreateDirectory(ResolveChild(output, Expand(relative)));
        }
        foreach (XElement item in project.Elements(ns + "ProjectItem"))
        {
            string original = item.Value.Trim();
            string relative = (string?)item.Attribute("TargetFileName") ?? original;
            CopyFile(original, relative, string.Equals((string?)item.Attribute("ReplaceParameters"), "true", StringComparison.OrdinalIgnoreCase));
        }

        // The IDE normally expands the vendor's TypeScript template after NuGet restore.
        // Materialize the same relative package paths for a standalone MSBuild build.
        string tsConfigTemplate = Path.Combine(output, "tsconfig.tpl.json");
        if (File.Exists(tsConfigTemplate))
        {
            string tsConfig = File.ReadAllText(tsConfigTemplate);
            foreach (string namePart in new[] { "Framework", "Controls", "Functions" })
            {
                string package = "Beckhoff.TwinCAT.HMI." + namePart;
                tsConfig = tsConfig.Replace($"$({package}).InstallPath", PackageRuntimeDirectory(package, packages),
                    StringComparison.Ordinal);
            }
            File.WriteAllText(Path.Combine(output, "tsconfig.json"), tsConfig);
        }
    }

    private static string PackageRuntimeDirectory(string package, Dictionary<string, string> parameters) =>
        $"../packages/{package}.{parameters["$" + package + "_VERSION$"]}/runtimes/native1.12-tchmi";

    private static void SetEngineeringPorts(string file, int basePort, int authPort, int publicPort)
    {
        var project = XDocument.Load(file, LoadOptions.PreserveWhitespace);
        XNamespace ns = project.Root!.Name.Namespace;
        XElement group = project.Root.Elements(ns + "PropertyGroup").First();
        group.SetElementValue(ns + "HmiCommunicationServerPort", basePort);
        group.SetElementValue(ns + "HmiCommunicationServerAuthPort", authPort);
        group.SetElementValue(ns + "HmiCommunicationServerPublicPort", publicPort);
        project.Save(file, SaveOptions.DisableFormatting);
    }

    private static void ConfigureServer(string projectDirectory, string name, string? control,
        Dictionary<string, string> packages, int basePort, int authPort)
    {
        string directory = Path.Combine(projectDirectory, "Server", "TcHmiSrv");
        Directory.CreateDirectory(directory);
        string defaults = Path.Combine(directory, "TcHmiSrv.Config.default.json");
        var config = ReadJson(defaults);
        config["ENDPOINTS"] = new JsonArray($"http://127.0.0.1:{authPort}", $"http://127.0.0.1:{basePort}");
        var directories = new JsonObject
        {
            ["/"] = Path.Combine("..", "..", name),
            ["/bin"] = Path.Combine("..", "..", name, "bin")
        };
        if (control is not null)
            directories["/" + control] = Path.Combine("..", "..", control);
        foreach (string namePart in new[] { "Framework", "Controls", "Functions" })
        {
            string package = "Beckhoff.TwinCAT.HMI." + namePart;
            directories["/" + package] = "../" + PackageRuntimeDirectory(package, packages);
        }
        config["VIRTUALDIRECTORIES"] = directories;
        config["REQUIREAUTH"] = 1;
        WriteJson(defaults, config);

        foreach (string path in Directory.EnumerateFiles(directory, "*.json"))
        {
            var data = ReadJson(path);
            foreach (string field in CertificateFields)
                data.Remove(field);
            WriteJson(path, data);
        }
    }

    private static void RegisterControl(string app, string control, string controlNamespace, string sample)
    {
        const string baseType = "TcHmi.Controls.System.TcHmiControl";
        string configPath = Path.Combine(app, "Properties", "tchmiconfig.json");
        var config = ReadJson(configPath);
        var packages = config["packages"] as JsonArray ?? new JsonArray();
        packages.Add(new JsonObject
        {
            ["name"] = control,
            ["basePath"] = "/" + control,
            ["symbols"] = new JsonObject { ["package"] = new JsonObject() },
            ["engineering"] = new JsonObject { ["projectReference"] = true }
        });
        if (packages.Parent is null)
            config["packages"] = packages;
        WriteJson(configPath, config);

        string schemaPath = Path.Combine(app, "Properties", "tchmi.framework.Schema.json");
        var schema = ReadJson(schemaPath);
        var definitions = schema["definitions"] as JsonObject ?? new JsonObject();
        string ns = "TcHmi.Controls." + controlNamespace;
        definitions[ns + "." + sample] = new JsonObject
        {
            ["type"] = "object",
            ["frameworkInstanceOf"] = baseType,
            ["frameworkControlType"] = sample,
            ["frameworkControlNamespace"] = ns
        };
        if (definitions.Parent is null)
            schema["definitions"] = definitions;
        WriteJson(schemaPath, schema);
    }

    private static JsonObject ReadJson(string path)
    {
        string json = File.Exists(path) ? File.ReadAllText(path) : "";
        return string.IsNullOrWhiteSpace(json) ? new JsonObject() :
            JsonNode.Parse(json, documentOptions: new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip
            })?.AsObject() ?? throw new InvalidDataException($"Invalid HMI JSON object: {path}");
    }

    private static void WriteJson(string path, JsonObject value) =>
        File.WriteAllText(path, value.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + Environment.NewLine);

    private static Dictionary<string, string> GetPackageParameters(string tsVersion)
    {
        string feed = Environment.GetEnvironmentVariable("TCMCP_HMI_NUGET_DIR") ??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Beckhoff", "NuGetPackages");
        if (!Directory.Exists(feed))
            throw new DirectoryNotFoundException("The local Beckhoff NuGet feed is missing. Install TwinCAT HMI Engineering or set TCMCP_HMI_NUGET_DIR.");
        var parameters = new Dictionary<string, string> { ["$Microsoft.TypeScript.MSBuild_VERSION$"] = tsVersion };
        foreach (string package in new[] { "Controls", "Framework", "Functions", "Server.Engineering" })
        {
            string prefix = "Beckhoff.TwinCAT.HMI." + package;
            string fullPrefix = prefix + ".";
            var version = Directory.EnumerateFiles(feed, fullPrefix + "*.nupkg")
                .Select(Path.GetFileNameWithoutExtension)
                .Select(name => Version.TryParse(name![fullPrefix.Length..], out var parsed) ? parsed : null)
                .OfType<Version>().Max();
            parameters["$" + prefix + "_VERSION$"] = version?.ToString() ??
                throw new FileNotFoundException($"No stable package '{prefix}' was found in the local Beckhoff NuGet feed.");
        }
        return parameters;
    }

    private static string FindTemplateDirectory()
    {
        string installed = Environment.GetEnvironmentVariable("TCMCP_HMI_ENGINEERING_DIR") ??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                "Beckhoff", "TwinCAT", "Functions", "TE2000-HMI-Engineering");
        installed = Path.GetFullPath(installed);
        foreach (string ide in new[] { "Vs17", "Vs26" })
        {
            string root = Path.Combine(installed, "Templates", "ProjectTemplates", ide);
            if (File.Exists(Path.Combine(root, "StarterPrj_PackagesConfig", "StarterPrj.vstemplate")) &&
                File.Exists(Path.Combine(root, "Framework", "FrameworkPrj_PackagesConfig", "FrameworkPrj.vstemplate")))
                return root;
        }
        throw new DirectoryNotFoundException("TwinCAT HMI Engineering templates were not found. Install TE2000 or set TCMCP_HMI_ENGINEERING_DIR.");
    }

    private static string ResolveChild(string directory, string relative)
    {
        string path = relative.Replace('\\', Path.DirectorySeparatorChar);
        if (Path.IsPathRooted(path) || (path.Length >= 2 && char.IsAsciiLetter(path[0]) && path[1] == ':'))
            throw new InvalidDataException("A template file path must be relative to its project directory.");

        string root = Path.GetFullPath(directory);
        string prefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
        string full = Path.GetFullPath(path, root);
        StringComparison comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (full.Length <= prefix.Length || !full.StartsWith(prefix, comparison))
            throw new InvalidDataException("A template file path is outside its project directory.");
        return full;
    }

    private static void ValidateFileName(string name, string parameter)
    {
        if (!Regex.IsMatch(name, @"\A[\p{L}\p{N}_][\p{L}\p{N}_ .-]*\z") || name.EndsWith(' ') || name.EndsWith('.') ||
            Regex.IsMatch(name, @"\A(?:con|prn|aux|nul|com[1-9]|lpt[1-9])(?:\.|\z)", RegexOptions.IgnoreCase))
            throw new ArgumentException($"Invalid Windows project name '{name}'.", parameter);
    }

    private static string CreateSolutionText(Guid solutionId, string app, Guid appId, string appFile,
        string control, Guid controlId, string controlFile)
    {
        var lines = new List<string>
        {
            "Microsoft Visual Studio Solution File, Format Version 12.00",
            "# Visual Studio Version 17",
            "VisualStudioVersion = 17.0.0.0",
            "MinimumVisualStudioVersion = 10.0.40219.1",
            $"Project(\"{HmiProjectType}\") = \"{app}\", \"{Path.Combine(app, appFile)}\", \"{appId:B}\"",
            "EndProject",
            $"Project(\"{ControlProjectType}\") = \"{control}\", \"{Path.Combine(control, controlFile)}\", \"{controlId:B}\"",
            "EndProject",
            "Global",
            "\tGlobalSection(SolutionConfigurationPlatforms) = preSolution",
            "\t\tDebug|TwinCAT HMI = Debug|TwinCAT HMI",
            "\t\tRelease|TwinCAT HMI = Release|TwinCAT HMI",
            "\tEndGlobalSection",
            "\tGlobalSection(ProjectConfigurationPlatforms) = postSolution"
        };
        foreach (Guid id in new[] { appId, controlId })
        foreach (string configuration in new[] { "Debug|TwinCAT HMI", "Release|TwinCAT HMI" })
        {
            lines.Add($"\t\t{id:B}.{configuration}.ActiveCfg = {configuration}");
            lines.Add($"\t\t{id:B}.{configuration}.Build.0 = {configuration}");
        }
        lines.AddRange(["\tEndGlobalSection", "\tGlobalSection(ExtensibilityGlobals) = postSolution",
            $"\t\tSolutionGuid = {solutionId:B}", "\tEndGlobalSection", "EndGlobal", ""]);
        return string.Join(Environment.NewLine, lines);
    }
}

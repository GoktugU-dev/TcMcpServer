# TcMcpServer

TcMcpServer connects a Model Context Protocol (MCP) client to Beckhoff TwinCAT 3 on a Windows engineering workstation. Use it to inspect PLC source, run lint and XAE builds, generate TwinCAT HMI projects, and read diagnostics from a TwinCAT runtime.

## Capabilities

| Area | Representative tools |
| --- | --- |
| PLC source | Read and compare Structured Text, find references, edit POUs, DUTs, GVLs and interfaces, manage library references, and lint a project. |
| TwinCAT XAE | Open and build solutions, inspect the I/O tree, view the configured AMS target, and work with tasks and project variants. |
| ADS diagnostics | Read runtime state, browse and read PLC symbols, and capture grouped symbol snapshots. |
| TwinCAT HMI | Generate a solution with an HMI application and a companion Framework Controls project. |
| Runtime engineering | Inspect EtherCAT and NC state, manage static AMS route files, and perform authorized runtime operations. |

Use MCP `tools/list` for the current catalog and argument schemas.

## Requirements

- Windows and the .NET 9 SDK to build from source. The framework-dependent output needs the .NET 9 runtime.
- TwinCAT XAE integrated with Visual Studio or a compatible TwinCAT XAE Shell for Automation Interface tools such as solution creation and compilation. PLC source tools read and edit engineering files directly.
- A working ADS router and a reachable target runtime for ADS operations.
- Node.js on `PATH` for HMI scaffolding. Opening and building a generated HMI solution also requires TwinCAT HMI Engineering and its Beckhoff packages.

## Build and connect

Run from the repository root.

```powershell
dotnet build .\TcMcpServer.sln -c Release
```

Configure your MCP client to launch `dotnet` with the absolute path to the Release DLL. For clients that use an `mcpServers` object, the configuration looks like this.

```json
{
    "mcpServers": {
        "twincat": {
            "command": "dotnet",
            "args": [
                "C:\\work\\TcMcpServer\\bin\\Release\\net9.0-windows\\TcMcpServer.dll"
            ]
        }
    }
}
```

Replace the example path with your checkout path. The client starts the server and communicates through stdin and stdout. Diagnostic logs go to stderr. Keep the build output together when copying it to another development machine. In particular, the HMI scaffolder loads its script and template from the `Scaffolding` directory beside the DLL.

### First engineering session

| Task | MCP tool | Arguments |
| --- | --- | --- |
| Inspect `MAIN` | `plc_read_source` | `plcProjectPath` and `itemName: MAIN` |
| Run source lint | `plc_lint_project` | `plcProjectPath` |
| Compile in XAE | `twin_cat_build` | `solutionPath` and optional `rebuild` |
| Check the configured target | `twin_cat_get_target_net_id` | `solutionPath` |
| Read PLC runtime state | `ads_get_state` | `amsNetId` and `port` for the verified target |

Pass an absolute `.plcproj` path or its project directory as `plcProjectPath`. Pass an absolute `.sln` path as `solutionPath`. Lint checks source structure and conventions. Use the XAE build to check compilation with the active solution configuration, platform, libraries and project variant.

### Generate an HMI solution

Call `twin_cat_create_hmi_solution` with an absolute `destinationFolder` and a `solutionName`. For example, set `destinationFolder` to `C:\work` and `solutionName` to `PanelDemo`. The output includes an editable `.sln`, `.hmiproj` and `.hmiextproj`. Use TwinCAT HMI Engineering to restore the packages, open the designer and configure deployment settings for the generated project.

### Build from the command line

The executable also supports one-shot XAE commands for scripts.

```powershell
$server = '.\bin\Release\net9.0-windows\TcMcpServer.dll'
dotnet $server --build 'C:\work\Machine\Machine.sln' --rebuild
dotnet $server --open 'C:\work\Machine\Machine.sln' --visible
```

Read the `Success` field in the JSON response to determine the result of a one-shot command. Start a regular MCP session when a client needs to manage an ongoing engineering session.

## Target selection and diagnostics

XAE and ADS use separate target selection. `twin_cat_get_target_net_id` reads the target configured in the XAE project. ADS calls use their own `amsNetId` and port. With the ADS target omitted, the call defaults to the local AMS address. Verify the intended runtime and NetId before activation, motion and critical writes. Check simulation status independently of the address and obtain explicit operator authorization before activation or motion on physical equipment.

Project variant tools depend on the Automation Interface exposed by the installed XAE version. The XAE build uses the selected configuration and platform. Select those settings in the engineering environment before calling the build tool.

The current alarm helpers inspect PLC alarm and reset symbols. The active alarm view derives its entries from Boolean PLC symbols. The confirmation helper can pulse a matching reset symbol. Use the native Beckhoff EventLogger interface for persisted event history and per-event acknowledgement.

## Source layout

| Path | Role |
| --- | --- |
| [Program.cs](Program.cs) | MCP server registration, stdio transport and one-shot commands |
| [Tools](Tools) | MCP tool definitions and argument descriptions |
| [Services](Services) | ADS, XAE automation and PLC source operations |
| [Core](Core) | COM thread management and process lifecycle support |
| [Scaffolding](Scaffolding) | TwinCAT HMI generator and bundled project template |

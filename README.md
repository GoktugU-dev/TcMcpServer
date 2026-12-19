# TcMcpServer

TcMcpServer connects a Model Context Protocol (MCP) client to Beckhoff TwinCAT 3 on a Windows engineering workstation. Use it to inspect PLC source, run lint and XAE builds, generate TwinCAT HMI projects, and read diagnostics from a TwinCAT runtime.

## License

All rights reserved in the original portions of TcMcpServer. See the
[project terms](LICENSE) and [third-party notices](Licenses/README.md).

TcMcpServer is an independent project. Beckhoff does not sponsor or endorse
this project. Beckhoff and TwinCAT are registered trademarks of Beckhoff
Automation GmbH. Product names identify the systems this tool works with.

## Capabilities

| Area | Representative tools |
| --- | --- |
| PLC source | Read and compare Structured Text, find references, edit POUs, DUTs, GVLs and interfaces, manage library references, and lint a project. |
| TwinCAT XAE | Open and build solutions, inspect the I/O tree, view the configured AMS target, and work with tasks and project variants. |
| ADS diagnostics | Read runtime state, browse and read PLC symbols, and capture grouped symbol snapshots. |
| TwinCAT HMI | Generate a solution with an HMI application and a companion Framework Controls project. |
| Runtime engineering | Inspect EtherCAT and NC state, manage static AMS route files, and perform authorized runtime operations. |

See the [MCP tool catalog](#mcp-tool-catalog) for the complete list. The server's `tools/list` response lists the tools available to the current session and provides their argument schemas and defaults.

## Requirements

- A Windows workstation and the .NET 10 Runtime to run the framework-dependent ZIP. The `dotnet` command must be available to the MCP client. Building from source requires the .NET 10 SDK.
- TwinCAT XAE integrated with Visual Studio or a compatible TwinCAT XAE Shell for Automation Interface tools such as solution creation and compilation. PLC source tools read and edit engineering files directly.
- A working ADS router and a reachable target runtime for ADS operations.
- TwinCAT HMI Engineering (TE2000) and its local Beckhoff NuGet feed to generate and build an HMI solution.
- Node.js on `PATH` to run the repository's tests.

## First-time setup on Windows

1. Extract the entire customer ZIP to a local folder, keeping `TcMcpServer.dll`, its dependencies, runtime configuration, and license files together.
2. Run `dotnet --list-runtimes` in PowerShell and check that `Microsoft.NETCore.App 10.0.x` is installed.
3. Configure your client to use MCP over stdio. In the example below, replace `C:\Tools\TcMcpServer\TcMcpServer.dll` with the absolute path to the extracted DLL, then restart the client so it launches the server.

For clients that use an `mcpServers` object, start with a read-only session.

```json
{
    "mcpServers": {
        "twincat": {
            "command": "dotnet",
            "args": [
                "C:\\Tools\\TcMcpServer\\TcMcpServer.dll"
            ],
            "env": {
                "TCMCP_READ_ONLY": "1"
            }
        }
    }
}
```

The client runs the equivalent of `dotnet "C:\Tools\TcMcpServer\TcMcpServer.dll"` and exchanges MCP messages over stdin and stdout. Diagnostic logs go to stderr. For a source checkout, use the absolute path to `bin\Release\net10.0-windows\TcMcpServer.dll` after building.

### Read-only MCP sessions

`TCMCP_READ_ONLY=1` limits both tool discovery and direct calls to PLC file inspection and selected ADS diagnostics. The PLC tools list items and libraries, read source, find references, compare source, and run lint. The diagnostics read ADS state and symbols, TwinCAT System Service information, EtherCAT state and CRC counters, CoE SDOs, and NC axis state. The session blocks file edits, XAE automation, ZIP creation, ADS snapshot exports, and runtime writes. This setting overrides runtime write permissions in the server environment.

Read-only sessions can return PLC source, project information, and live runtime data accessible to the Windows account that runs the MCP client. The setting applies only to this server's MCP sessions. The one-shot command-line commands follow their usual behavior.

### Build from source and run tests

Run these commands from the repository root.

```powershell
dotnet build .\TcMcpServer.sln -c Release
node --test
```

The Node.js tests launch the built MCP server over stdio and use temporary PLC projects and simulated HMI template files. They cover PLC item inventory, removal, member updates, folders and references, session permissions, project archives, and HMI generation. They work without a live PLC, XAE, or TE2000 installation. Set `TCMCP_SERVER_DLL` to the absolute path to a different built or published DLL to test that copy.

### First engineering session

| Task | MCP tool | Arguments |
| --- | --- | --- |
| List PLC source items without opening XAE | `plc_list_items` | `plcProjectPath` |
| Inspect `MAIN` | `plc_read_source` | `plcProjectPath` and `itemName: MAIN` |
| Run source lint | `plc_lint_project` | `plcProjectPath` |
| Compile in XAE | `twincat_build` | `solutionPath` and optional `rebuild` |
| Check the configured target | `twincat_get_target_net_id` | `solutionPath` |
| Read PLC runtime state | `ads_get_state` | `amsNetId` and `port` for the verified target |

Pass an absolute `.plcproj` path or its project directory as `plcProjectPath`. Pass an absolute `.sln` path as `solutionPath`. Lint checks source structure and conventions. Use the XAE build to check compilation with the active solution configuration, platform, libraries and project variant.

To use the XAE tools, remove `TCMCP_READ_ONLY` from the client configuration or set it to `0`, then restart the client. Runtime writes require their own authorization settings.

### Generate an HMI solution

Call `twincat_create_hmi_solution` with an absolute `destinationFolder` and a `solutionName`. For example, set `destinationFolder` to `C:\work` and `solutionName` to `PanelDemo`. The output includes an editable `.sln`, `.hmiproj` and `.hmiextproj`. The generator reads the locally installed starter and TypeScript framework templates. Use TwinCAT HMI Engineering to restore the packages, open the designer and configure deployment settings. The generated engineering server listens on loopback. Configure a certificate and private key unique to each deployment that uses HTTPS.

For a nonstandard TE2000 installation, set `TCMCP_HMI_ENGINEERING_DIR` to the engineering installation directory and `TCMCP_HMI_NUGET_DIR` to its local Beckhoff package feed. The generator selects the most recent stable version available in that feed for each required Beckhoff package.

The generator creates `PanelDemo` inside `C:\work`. It can use an existing empty output directory and rejects a populated one. Use distinct HMI and control library project names. The library name uses identifier segments separated by periods, such as `PanelDemo.Controls`. The optional sample control name is a single identifier, such as `StatusIndicator`.

### Build from the command line

The executable also supports one-shot XAE commands for scripts.

```powershell
$server = '.\bin\Release\net10.0-windows\TcMcpServer.dll'
dotnet $server --build 'C:\work\Machine\Machine.sln' --rebuild
dotnet $server --open 'C:\work\Machine\Machine.sln' --visible
```

One-shot commands write their JSON result to stdout and diagnostics to stderr. Exit codes are `0` for success, `1` for an unsuccessful engineering operation, and `2` for invalid command arguments. Use `--open` with `--visible` to leave the solution open for interactive work. Start a regular MCP session to manage an ongoing engineering session from a client.

## Target selection and diagnostics

XAE and ADS use separate target selection. `twincat_get_target_net_id` reads the target configured in the XAE project. ADS calls use their own `amsNetId` and port. ADS reads with no target use the local AMS address.

Runtime writes are disabled by default. This includes ADS symbol and CoE writes, ADS state changes, PLC start, stop and reset, NC reset, XAE configuration activation, PLC Online Change and boot project creation. For an authorized engineering session, the operator sets `TCMCP_RUNTIME_WRITE_TARGET` to the exact AMS NetId and `TCMCP_RUNTIME_WRITE_TOOLS` to a comma-separated list of the specific tool names before starting the server. An ADS write call must supply that same NetId. For XAE calls, the server checks the actual configured target immediately before the operation. Configuration activation defaults to leaving the Run restart option off.

Verify the intended runtime and NetId before starting an enabled session. Check simulation status independently of the address. Obtain explicit operator authorization before activating a configuration or commanding motion on physical equipment.

Project variant tools depend on the Automation Interface exposed by the installed XAE version. The XAE build uses the selected configuration and platform. Select those settings in the engineering environment before calling the build tool.

Use `ads_browse_symbols` and `ads_read_symbol` to inspect PLC alarm flags. Use the native Beckhoff EventLogger interface to query events or acknowledge a specific event.

NC state reads and controller reset are separate operations. CoE SDO tools require the EtherCAT master AMS NetId and the slave's fixed address.

## MCP tool catalog

[PLC source and libraries](#plc-source-and-libraries) · [Solutions, builds and HMI](#solutions-builds-and-hmi) · [XAE targets and project configuration](#xae-targets-and-project-configuration) · [ADS symbol access](#ads-symbol-access) · [Runtime state and diagnostics](#runtime-state-and-diagnostics) · [EtherCAT and CoE](#ethercat-and-coe) · [NC axes](#nc-axes)

### PLC source and libraries

These tools work directly with PLC project files and can run without opening XAE.

| MCP tool | What it does |
| --- | --- |
| `plc_list_items` | List included POUs, GVLs, DUTs, and interfaces with their names, types, and project-relative paths. |
| `plc_read_source` | Read the Structured Text declaration and, where applicable, implementation of an included PLC item. |
| `plc_find_references` | Search PLC source files for occurrences of an identifier. |
| `plc_diff_source` | Compare the Structured Text of two PLC items without the surrounding XML. |
| `plc_lint_project` | Check source conventions such as GVL qualification, naming, function blocks declared in GVLs, and empty POUs. |
| `plc_add_pou` | Create a program or function block and include its source file in the PLC project. |
| `plc_update_pou` | Update a POU's Structured Text declaration and implementation. |
| `plc_add_gvl` | Create and include a Global Variable List. |
| `plc_update_gvl` | Update the variable declarations in an existing GVL. |
| `plc_add_dut` | Create and include a Data Unit Type such as a structure, enumeration, or alias. |
| `plc_update_dut` | Update the Structured Text definition of an existing DUT. |
| `plc_add_interface` | Create and include a PLC interface. |
| `plc_update_interface` | Update an interface declaration and its supplied methods or properties. |
| `plc_set_method` | Add or update a method, with optional access modifier and folder. |
| `plc_set_property` | Add or update a POU or interface property and its optional getter and setter. |
| `plc_add_pou_folder` | Create a folder inside a POU or interface for members. |
| `plc_set_item_folder` | Move a method, property, action, or transition into or out of a POU folder. |
| `plc_delete_pou_folder` | Delete a POU or interface folder. In nonrecursive mode, move its contents to the root. |
| `plc_delete_method` | Delete a method from a POU. |
| `plc_delete_property` | Delete a property from a POU or interface. |
| `plc_delete_item` | Remove an item from the project and delete its project-local source file. Linked and external files are retained. |
| `plc_list_libraries` | List a PLC project's library placeholder references and dependencies. |
| `plc_add_library` | Add a library placeholder reference to the PLC project. |
| `plc_remove_library` | Remove a library placeholder reference from the PLC project. |

### Solutions, builds and HMI

| MCP tool | What it does |
| --- | --- |
| `twincat_open_solution` | Open a solution in Visual Studio or TwinCAT XAE Shell, or attach to an existing instance for the solution. |
| `twincat_create_solution` | Create a solution and TwinCAT XAE project from Beckhoff templates, with an optional PLC project. |
| `twincat_create_hmi_solution` | Generate an HMI solution with an HMI project and a registered Framework Control project. |
| `twincat_add_project` | Add a TwinCAT XAE project to a solution using a project template. |
| `twincat_add_plc_project` | Add a PLC project from a template or an existing PLC project file. |
| `twincat_delete_plc_project` | Remove a PLC project from the TwinCAT configuration, with optional deletion of its files. |
| `twincat_delete_project` | Remove a TwinCAT XAE project from a solution, with optional deletion of its files. |
| `twincat_build` | Build or rebuild the solution in XAE and report compiler diagnostics. |
| `twincat_create_boot_project` | Generate PLC boot project files for startup. |
| `twincat_compare_projects` | Open two project or source files in Beckhoff TcProjectCompare. |
| `twincat_read_safe_signature` | Read the saved TwinSAFE project signature and available hardware metadata from a `.splcproj` file. |
| `twincat_close_solution` | Close the automation-owned IDE or detach from a user-controlled IDE. |
| `twincat_archive_solution` | Create a ZIP archive of a solution while excluding build artifacts, caches, and temporary files. |
| `twincat_clean_artifacts` | Remove generated artifacts and IDE caches, or preview the cleanup in dry-run mode. |
| `twincat_generate_gitignore` | Create or update a solution's `.gitignore` with TwinCAT-specific rules. |

`twincat_archive_solution` packages files under the solution folder. It skips symbolic links and junctions and filters selected names and extensions, including `.env` files, `StaticRoutes.xml`, common certificate and private key files, and existing ZIP archives. These filters work on file and folder names. Source, configuration, comments, network identifiers, and credentials stored in other files may still be present. Review the ZIP contents before sharing it.

### XAE targets and project configuration

| MCP tool | What it does |
| --- | --- |
| `twincat_get_target_net_id` | Read the target AMS NetId configured in the XAE solution. |
| `twincat_set_target_net_id` | Change the target AMS NetId configured in the XAE solution. |
| `twincat_list_routes` | List static AMS routes from the server host's `StaticRoutes.xml`. |
| `twincat_add_route` | Add or update a static AMS route in the server host's `StaticRoutes.xml`. |
| `twincat_remove_route` | Remove a static AMS route from the server host's `StaticRoutes.xml` by name or NetId. |
| `twincat_get_io_tree` | Read the configured I/O hierarchy of devices, boxes, terminals, and channels. |
| `twincat_get_tree_item` | Inspect a System Manager node by tree path, with child information and optional configuration XML. |
| `twincat_scan_devices` | Ask XAE to scan the target for attached I/O devices. |
| `twincat_scan_boxes` | Ask XAE to scan for boxes and terminals below a configured device. |
| `twincat_link_variables` | Link two variables in the TwinCAT configuration. |
| `twincat_unlink_variables` | Remove an existing link between two configured variables. |
| `twincat_export_item` | Export a System Manager tree item's configuration to XML. |
| `twincat_import_item` | Create a tree item under the specified parent from an XML configuration file. |
| `twincat_delete_tree_item` | Remove a System Manager tree item by its full tree path. |
| `twincat_add_task` | Create a real-time task with the specified cycle time and priority. |
| `twincat_configure_task` | Change an existing real-time task's cycle time or priority. |
| `twincat_list_variants` | List project variants and identify the active variant. |
| `twincat_add_variant` | Create a project variant. |
| `twincat_set_active_variant` | Select the active project variant. |
| `twincat_delete_variant` | Remove a project variant. |
| `twincat_activate_config` | Activate the TwinCAT configuration on the configured target. Restarting in Run mode is opt-in. |
| `plc_online_change` | Trigger the XAE PLC Online Change command for a solution with exactly one TwinCAT project containing exactly one PLC project. |

### ADS symbol access

| MCP tool | What it does |
| --- | --- |
| `ads_browse_symbols` | Browse runtime symbols and data types, including nested fields, with filtering and traversal limits. |
| `ads_read_symbol` | Read one PLC symbol's value and data type. |
| `ads_read_symbols_multi` | Read multiple PLC symbols in one call and report per-symbol errors. |
| `ads_snapshot_symbols` | Capture a timestamped set of PLC symbol values and optionally save it to a JSON file. |
| `ads_watch_symbols` | Sample symbols once per call and flag values that differ from an optional baseline. |
| `ads_write_symbol` | Write a value to one PLC symbol. |
| `ads_write_symbols_multi` | Write values to multiple PLC symbols in one call and report per-symbol results. |

### Runtime state and diagnostics

| MCP tool | What it does |
| --- | --- |
| `ads_get_state` | Read ADS and device state from the selected runtime or service port. |
| `twincat_get_system_info` | Read the target device name, reported version, and build from the TwinCAT System Service. |
| `twincat_get_system_realtime_info` | Read the System Service ADS and device state on port 10000. |
| `twincat_get_licenses` | Inspect license files on the server host for license and trial information. |
| `ads_set_state` | Request an ADS state change on the selected runtime or service port. |
| `plc_start` | Switch the selected PLC runtime to Run. |
| `plc_stop` | Switch the selected PLC runtime to Stop. |
| `plc_reset` | Reset the selected PLC runtime. |

### EtherCAT and CoE

| MCP tool | What it does |
| --- | --- |
| `twincat_get_ethercat_slave_state` | Read an EtherCAT slave's state, error flags, and link status through the master. |
| `twincat_get_ethercat_slave_crc_counters` | Read CRC error counters for hardware ports 0 through 3 on an EtherCAT slave. |
| `ads_read_coe_sdo` | Read an EtherCAT slave's CANopen-over-EtherCAT object by index and subindex. Requires the master's AMS NetId and the slave's fixed address. |
| `ads_write_coe_sdo` | Write an EtherCAT slave's CANopen-over-EtherCAT object by index and subindex. Requires the master's AMS NetId and the slave's fixed address. |

### NC axes

| MCP tool | What it does |
| --- | --- |
| `twincat_list_nc_axes` | List configured NC axes with their IDs, names, and types. |
| `twincat_add_nc_axis` | Add an NC axis to the XAE project configuration. |
| `nc_get_axis_state` | Read live position, velocity, following error, and error ID for an NC axis via ADS. |
| `nc_reset_axis` | Request an NC axis software reset to clear errors. |

## Customer distribution

Review the [project terms](LICENSE) and include the [third-party notices](Licenses/README.md) with the delivery. The publish output includes these files. Use the customer's own licensed Visual Studio, TwinCAT XAE and TwinCAT HMI Engineering installations for the corresponding features.

Build a framework-dependent Windows package from the reviewed commit.

```powershell
dotnet publish .\TcMcpServer.csproj -c Release -p:CustomerDistribution=true
```

The package is `bin\customer\TcMcpServer-windows.zip`. Its root contains the server DLL, dependency and runtime configuration files, this README, and the license materials. Extract the ZIP as shown in [First-time setup on Windows](#first-time-setup-on-windows).

Source deliveries should use an archive of the reviewed commit. The archive includes every tracked file in that commit. Review its contents for customer-specific configuration, personal data, and credentials before sharing it. Older Git revisions contain retired HMI development CA keys. If either CA was trusted outside development, replace it and remove the old trust from the affected hosts and clients.

## Source layout

| Path | Role |
| --- | --- |
| `Program.cs` | MCP server registration, stdio transport and one-shot commands |
| `Tools` | MCP tool definitions and argument descriptions |
| `Services` | ADS, XAE automation and PLC source operations |
| `Core` | COM thread management and process lifecycle support |
| `Scaffolding` | TwinCAT HMI generator for locally installed engineering templates |

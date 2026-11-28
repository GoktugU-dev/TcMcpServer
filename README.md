# TcMcpServer

A high-performance, industrial-grade **Model Context Protocol (MCP)** server for **Beckhoff TwinCAT 3**, bridging AI assistants with TwinCAT ADS Runtime, Visual Studio Automation Interface (DTE), Motion/NC, Fieldbus (EtherCAT CoE), EventLogger, and PLC codebase engineering.

## Build and run

Target Windows with the .NET 9 SDK and install the TwinCAT engineering or ADS
components required by the tools you use.

```powershell
dotnet build TcMcpServer.sln -c Release
dotnet .\bin\Release\net9.0-windows\TcMcpServer.dll
```

Configure your MCP client for stdio with the absolute DLL path. The HMI
scaffolding tool also needs Node.js 18 or later on `PATH`. The build and publish
outputs include its template and script in the `Scaffolding` directory. Keep
that directory alongside the server when copying its output.

The scaffold generates the TwinCAT HMI solution, HMI project, and companion
framework control project without opening TwinCAT. Use TwinCAT HMI Engineering
to restore its Beckhoff packages and configure deployment certificates and user
accounts for each generated project.

---

## Architecture Overview

TcMcpServer exposes **77 native MCP tools** across 15 comprehensive pillars:

1. **ADS Runtime & Communication:** Direct memory reads, writes, and real-time state manipulation via TwinCAT ADS (`TwinCAT.Ads`).
2. **PLC Online Lifecycle & Hot Reload:** Dedicated PLC Start/Stop/Reset and live Online Change without machine stoppage.
3. **High-Speed Multi-Symbol Operations:** Batch symbol reads and writes in single-cycle payloads.
4. **Motion & NC Diagnostics & Control:** Direct ADS Port 500 NC axis state inspection, software error resets, controller enable, jog motion, and halt.
5. **EtherCAT CoE SDO Fieldbus Access:** Direct CANopen-over-EtherCAT parameter reads and writes to physical servo drives and sensor boxes via ADS Port 65535.
6. **System Diagnostics & Licensing:** TwinCAT build, OS, memory, CPU cores, and license/trial expiration monitoring.
7. **TwinCAT EventLogger & Alarms:** Query active alarms, severity, sources, and acknowledge/confirm alarms via ADS.
8. **Diagnostic Snapshot & Recorder:** Instant multi-symbol capture and black-box JSON report export.
9. **AMS Route Management:** Read, add, and remove persistent static ADS routes in `StaticRoutes.xml`.
10. **Real-Time Task Management:** Create and configure real-time tasks under `TISR` with custom cycle times and priorities.
11. **Automation Interface (DTE):** Automated Visual Studio COM automation (`EnvDTE` / `ITcSysManager`) for solution & project creation, hardware scanning, I/O tree, variants, solution building, configuration activation, clean ZIP archiving, artifact cleaning, and .gitignore generation.
12. **Hardware & I/O Engineering:** Scanning devices, terminal boxes, and variable linking.
13. **Project Variants:** Switch and configure multi-variant configurations.
14. **Universal Tree Item & XML Manipulation:** Low-level ITcSmTreeItem inspection, XML export, and import.
15. **PLC Code Engineering & Quality Linting:** Direct AST/XML manipulation of `.plcproj`, `.TcPOU`, `.TcGVL`, `.TcDUT`, `.TcIO`, OOP methods/properties, libraries, and IEC 61131-3 static analysis linting.

---

## Tool Categories & Catalog

### 1. ADS Runtime & Communication

| Tool | Description |
| --- | --- |
| `ads_get_state` | Read ADS state (`Run`, `Config`, `Stop`, `Error`) of local/remote runtime. |
| `ads_set_state` | Switch TwinCAT state (`Run`, `Config`, `Stop`, `Reset`). |
| `ads_read_symbol` | Read typed value of any PLC symbol (e.g. `MAIN.nCounter`, `GVL.stData`). |
| `ads_write_symbol` | Write typed value to any PLC symbol. |
| `ads_browse_symbols` | Search and browse PLC symbols with data types, bit sizes, and paths. |
| `twin_cat_get_target_net_id` | Get current active AMS NetId. |
| `twin_cat_set_target_net_id` | Set target AMS NetId (or `local` / `127.0.0.1.1.1`). |

### 2. PLC Online Lifecycle & Hot Reload

| Tool | Description |
| --- | --- |
| `plc_start` | Start the TwinCAT PLC runtime (switch PLC to Run state without restarting system services). |
| `plc_stop` | Stop the TwinCAT PLC runtime (switch PLC to Stop state). |
| `plc_reset` | Reset the TwinCAT PLC runtime. |
| `plc_online_change` | Inject modified PLC code into the running runtime without stopping execution. |

### 3. High-Speed Multi-Symbol Operations

| Tool | Description |
| --- | --- |
| `ads_read_symbols_multi` | Read values of multiple TwinCAT PLC symbols in a single batch call. |
| `ads_write_symbols_multi` | Write multiple values to TwinCAT PLC symbols in a single batch call. |

### 4. Motion & NC Diagnostics & Control (ADS Port 500)

| Tool | Description |
| --- | --- |
| `nc_get_axis_state` | Read real-time status of an NC motion axis (ActPos, SetPos, ActVelo, PosDiff, ErrorID) via ADS Port 500. |
| `nc_reset_axis` | Trigger a software reset on an NC motion axis via ADS Port 500 to clear errors. |
| `nc_enable_axis` | Enable/disable NC axis (Controller Enable & Feed Enables) with velocity override. |
| `nc_jog_axis` | Trigger manual Jog motion in positive (+1) or negative (-1) direction with velocity. |
| `nc_halt_axis` | Halt/stop an NC motion axis with specified deceleration. |
| `twin_cat_list_nc_axes` | List all configured NC axes with IDs and types under `TINC`. |
| `twin_cat_add_nc_axis` | Add a new standard/continuous NC axis to NC task. |

### 5. EtherCAT CoE (CANopen over EtherCAT) SDO Access (ADS Port 65535)

| Tool | Description |
| --- | --- |
| `ads_read_coe_sdo` | Read a CANopen-over-EtherCAT (CoE) SDO object parameter from an EtherCAT slave device via ADS. |
| `ads_write_coe_sdo` | Write a CANopen-over-EtherCAT (CoE) SDO object parameter to an EtherCAT slave device via ADS. |

### 6. System Diagnostics & Licensing (ADS Port 10000 & Target\License)

| Tool | Description |
| --- | --- |
| `twin_cat_get_system_info` | Read TwinCAT runtime system info (Version, Build, DeviceName, OS, CPU cores, Memory) via ADS Port 10000. |
| `twin_cat_get_licenses` | Inspect TwinCAT 3 licenses (TC1200, TF5000, etc.), expiration dates, and remaining trial days. |

### 7. TwinCAT EventLogger & Alarms

| Tool | Description |
| --- | --- |
| `event_logger_get_active_alarms` | Query active alarms and events from TwinCAT EventLogger (Severity, Message, Timestamp, Source). |
| `event_logger_confirm_alarm` | Acknowledge/confirm an active alarm in TwinCAT EventLogger or trigger alarm reset in PLC. |

### 8. Diagnostic Snapshot & Live Watch

| Tool | Description |
| --- | --- |
| `ads_snapshot_symbols` | Capture an instant diagnostic snapshot of specified PLC symbols and optionally save as a JSON black-box report. |
| `ads_watch_symbols` | Monitor a list of PLC symbols, compare them against an optional baseline dictionary, and report changed values and deltas. |

### 9. AMS Route Management (`StaticRoutes.xml`)

| Tool | Description |
| --- | --- |
| `twin_cat_list_routes` | List all configured static AMS routes from `StaticRoutes.xml` (Name, Address, NetId, Type, Flags). |
| `twin_cat_add_route` | Add or update a persistent static AMS route to connect to a remote TwinCAT IPC/PLC. |
| `twin_cat_remove_route` | Remove a persistent static AMS route from `StaticRoutes.xml` by name or NetId. |

### 10. Real-Time Task Management (`TISR`)

| Tool | Description |
| --- | --- |
| `twin_cat_add_task` | Create a new Real-Time Task under `TISR` with specified cycle time and priority. |
| `twin_cat_configure_task` | Configure cycle time (in ms) and priority of an existing Real-Time Task. |

### 11. Automation Interface (Solution & Project Lifecycle & Maintenance)

| Tool | Description |
| --- | --- |
| `twin_cat_create_solution` | Create a brand-new Solution (`.sln`), TwinCAT XAE project (`.tsproj`), and optional PLC project (`.plcproj`) from scratch using Beckhoff automation templates. |
| `twin_cat_add_project` | Add a new TwinCAT XAE project (`.tsproj`) to an existing solution. |
| `twin_cat_add_plc_project` | Add a new PLC project to an existing solution under `TIPC` (from template or existing `.plcproj`). |
| `twin_cat_delete_plc_project` | Remove/delete a PLC project from `TIPC` with optional disk deletion. |
| `twin_cat_delete_project` | Remove/delete a TwinCAT project (`.tsproj`) from the solution with optional disk deletion. |
| `twin_cat_open_solution` | Open `.sln` in VS DTE (reuses running VS instance or starts background COM server). |
| `twin_cat_close_solution` | Save and close active solution in DTE. |
| `twin_cat_build` | Clean build TwinCAT solution (generates `.tmc` and boot archives). |
| `twin_cat_activate_config` | Activate configuration to target and restart TwinCAT runtime. |
| `twin_cat_create_boot_project` | Generate PLC boot project on target runtime. |
| `twin_cat_archive_solution` | Create a clean ZIP archive of a TwinCAT solution, excluding build artifacts, caches, and temporary files (.vs, bin, obj, _Boot). |
| `twin_cat_clean_artifacts` | Clean build artifacts, intermediate compiler files, and user caches (_CompileInfo, _Boot, .vs, *.tpy, *.wep, *.suo, *.user) from a TwinCAT solution. |
| `twin_cat_generate_gitignore` | Generate or update an official, battle-tested .gitignore file optimized for Beckhoff TwinCAT 3 (XAE, PLC, HMI, and Scope). |

### 12. Hardware & I/O Engineering

| Tool | Description |
| --- | --- |
| `twin_cat_scan_devices` | Scan for physical EtherCAT and fieldbus master devices. |
| `twin_cat_scan_boxes` | Scan I/O terminals and slave boxes under a specified device. |
| `twin_cat_get_io_tree` | Retrieve structured tree hierarchy of all I/O devices, boxes, and channels. |
| `twin_cat_link_variables` | Create two-way links between PLC variables and physical I/O terminals. |
| `twin_cat_unlink_variables` | Remove variable link between PLC and I/O. |

### 13. Project Variants

| Tool | Description |
| --- | --- |
| `twin_cat_list_variants` | List all project variants and identify active variant. |
| `twin_cat_set_active_variant` | Switch the active project variant. |
| `twin_cat_add_variant` | Create a new project variant. |
| `twin_cat_delete_variant` | Delete a project variant (`ITcProjectVariants.DeleteVariant`). |

### 14. Universal Tree Item & XML Manipulation

| Tool | Description |
| --- | --- |
| `twin_cat_get_tree_item` | Inspect any tree item node (`TIOM`, `TIPC`, `TINC`, `TISR`) with XML config. |
| `twin_cat_export_item` | Export any tree item node configuration to external XML file. |
| `twin_cat_import_item` | Import external XML configuration into any tree item node. |
| `twin_cat_delete_tree_item` | Delete child item from tree (`ITcSmTreeItem.DeleteChild`). |

### 15. PLC Code Engineering & Quality Linting

| Tool | Description |
| --- | --- |
| `plc_add_pou` | Create POU (`Program`, `FunctionBlock`, `Function`) with ST code. |
| `plc_add_gvl` | Create Global Variable List (`.TcGVL`). |
| `plc_add_dut` | Create Data Unit Type (`Struct`, `Enum`, `Alias`, `Union`). |
| `plc_add_interface` | Create Interface (`.TcIO`) with optional methods/properties. |
| `plc_read_source` | Read declaration and implementation of any POU/GVL/DUT/Interface. |
| `plc_update_pou` | Update declaration and ST implementation of existing POU. |
| `plc_update_gvl` | Update declaration of existing GVL. |
| `plc_update_dut` | Update declaration of existing DUT. |
| `plc_update_interface` | Update declaration and XML methods/properties of existing Interface. |
| `plc_set_method` | Add/update method on POU with access modifier (`PUBLIC`, `PRIVATE`, `PROTECTED`, `INTERNAL`) and optional `folder` inside POU. |
| `plc_set_property` | Add/update property on POU or Interface with Getter/Setter, access modifier, and optional `folder` inside POU. |
| `plc_add_pou_folder` | Add an internal folder inside an existing POU or Interface (`.TcPOU`, `.TcIO`) to organize Methods, Properties, and Actions. |
| `plc_set_item_folder` | Move an existing Method, Property, Action, or Transition into or out of a folder inside a POU. |
| `plc_delete_pou_folder` | Delete a folder inside an existing POU or Interface, with optional recursive deletion of contained items. |
| `plc_delete_item` | Delete POU, GVL, DUT, or Interface from disk and remove `<Compile Include="..." />` from `.plcproj`. |
| `plc_delete_method` | Remove specific `<Method>` XML element from POU. |
| `plc_delete_property` | Remove specific `<Property>` XML element from POU or Interface. |
| `plc_list_libraries` | List all placeholder library references registered in `.plcproj`. |
| `plc_add_library` | Add placeholder reference (e.g. `Tc2_Math`, `Tc3_JsonXml`). |
| `plc_remove_library` | Remove placeholder reference from `.plcproj`. |
| `plc_lint_project` | Run a comprehensive static analysis and architecture lint check on a PLC project (detects FB in GVL, missing qualified_only, naming violations, empty POUs). |
| `plc_find_references` | Search and locate all references and usages of an identifier across all PLC source files (.TcPOU, .TcGVL, .TcDUT, .TcIO). |
| `plc_diff_source` | Generate a clean Structured Text diff between two PLC items (POUs, GVLs, DUTs) without XML noise. |

### 16. Advanced Fieldbus, Diagnostics & Tool Integration

| Tool | Description |
| --- | --- |
| `twin_cat_get_ether_cat_slave_state` | Read EtherCAT AL state (INIT, PREOP, SAFEOP, OP) and active error code of a physical slave device. |
| `twin_cat_get_ether_cat_slave_crc_counters` | Read EtherCAT slave Port 0-3 CRC error counters to diagnose physical layer cable damage or packet loss. |
| `twin_cat_get_system_realtime_info` | Read TwinCAT Real-Time System Service status, run state, and CPU latency via ADS Port 10000. |
| `twin_cat_read_safe_signature` | Read and verify TwinSAFE safety project signature (CRC) and target safety logic controller configuration. |
| `twin_cat_compare_projects` | Compare two TwinCAT project or source files using Beckhoff `TcProjectCompare.exe`. |

---

## Getting Started

### Prerequisites

- Windows 10/11 x64
- Visual Studio 2022 / TwinCAT 3.1 Build 4024 or 4026
- .NET 9.0 SDK

### Build

```powershell
dotnet build -c Release TcMcpServer/TcMcpServer.csproj
```

### Running the Server

```powershell
./TcMcpServer/bin/Release/net9.0-windows/TcMcpServer.exe
```

The server operates over standard I/O (JSON-RPC 2.0 / MCP stdio protocol) and is ready to plug directly into Antigravity, Claude Desktop, Cursor, or any MCP-compliant client.

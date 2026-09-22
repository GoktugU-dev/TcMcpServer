# TcMcpServer

A high-performance **Model Context Protocol (MCP)** server for **Beckhoff TwinCAT 3**, bridging AI assistants with TwinCAT ADS Runtime, Visual Studio Automation Interface (DTE), and PLC codebase engineering.

---

## Architecture Overview

TcMcpServer exposes **44 MCP tools** across four primary pillars:

1. **ADS Runtime Engine:** Direct memory reads, writes, and real-time state manipulation via TwinCAT ADS (`TwinCAT.Ads`).
2. **Automation Interface (DTE):** Automated Visual Studio COM automation (`EnvDTE` / `ITcSysManager`) for hardware scanning, I/O tree, NC axes, variants, solution building, and configuration activation.
3. **PLC Code Engineering:** Direct AST/XML manipulation of `.plcproj`, `.TcPOU`, `.TcGVL`, `.TcDUT`, and `.TcIO` files.
4. **Library & Dependency Management:** Native placeholder and library reference manipulation.

---

## Tool Categories & Catalog

### 1. ADS Runtime & Communication

| Tool | Description |
| --- | --- |
| `ads_get_state` | Read ADS state (`Run`, `Config`, `Stop`, `Error`) of local/remote runtime. |
| `ads_set_state` | Switch TwinCAT state (`Run`, `Config`, `Stop`, `Restart`). |
| `ads_read_symbol` | Read typed value of any PLC symbol (e.g. `MAIN.nCounter`, `GVL.stData`). |
| `ads_write_symbol` | Write typed value to any PLC symbol. |
| `ads_browse_symbols` | Search and browse PLC symbols with data types, bit sizes, and paths. |
| `twin_cat_get_target_net_id` | Get current active AMS NetId. |
| `twin_cat_set_target_net_id` | Set target AMS NetId (or `local` / `127.0.0.1.1.1`). |

### 2. Automation Interface (Solution & Runtime Lifecycle)

| Tool | Description |
| --- | --- |
| `twin_cat_open_solution` | Open `.sln` in VS DTE (reuses running VS instance or starts background COM server). |
| `twin_cat_close_solution` | Save and close active solution in DTE. |
| `twin_cat_build` | Clean build TwinCAT solution (generates `.tmc` and boot archives). |
| `twin_cat_activate_config` | Activate configuration to target and restart TwinCAT runtime. |
| `twin_cat_create_boot_project` | Generate PLC boot project on target runtime. |

### 3. Hardware & I/O Engineering

| Tool | Description |
| --- | --- |
| `twin_cat_scan_devices` | Scan for physical EtherCAT and fieldbus master devices. |
| `twin_cat_scan_boxes` | Scan I/O terminals and slave boxes under a specified device. |
| `twin_cat_get_io_tree` | Retrieve structured tree hierarchy of all I/O devices, boxes, and channels. |
| `twin_cat_link_variables` | Create two-way links between PLC variables and physical I/O terminals. |
| `twin_cat_unlink_variables` | Remove variable link between PLC and I/O. |

### 4. Motion & NC Configuration

| Tool | Description |
| --- | --- |
| `twin_cat_list_nc_axes` | List all configured NC axes with IDs and types under `TINC`. |
| `twin_cat_add_nc_axis` | Add a new standard/continuous NC axis to NC task. |

### 5. Project Variants

| Tool | Description |
| --- | --- |
| `twin_cat_list_variants` | List all project variants and identify active variant. |
| `twin_cat_set_active_variant` | Switch the active project variant. |
| `twin_cat_add_variant` | Create a new project variant. |
| `twin_cat_delete_variant` | Delete a project variant (`ITcProjectVariants.DeleteVariant`). |

### 6. Universal Tree Item & XML Manipulation

| Tool | Description |
| --- | --- |
| `twin_cat_get_tree_item` | Inspect any tree item node (`TIOM`, `TIPC`, `TINC`, `TISR`) with XML config. |
| `twin_cat_export_item` | Export any tree item node configuration to external XML file. |
| `twin_cat_import_item` | Import external XML configuration into any tree item node. |
| `twin_cat_delete_tree_item` | Delete child item from tree (`ITcSmTreeItem.DeleteChild`). |

### 7. PLC Code: Create & Read

| Tool | Description |
| --- | --- |
| `plc_add_pou` | Create POU (`Program`, `FunctionBlock`, `Function`) with ST code. |
| `plc_add_gvl` | Create Global Variable List (`.TcGVL`). |
| `plc_add_dut` | Create Data Unit Type (`Struct`, `Enum`, `Alias`, `Union`). |
| `plc_add_interface` | Create Interface (`.TcIO`) with optional methods/properties. |
| `plc_read_source` | Read declaration and implementation of any POU/GVL/DUT/Interface. |

### 8. PLC Code: Granular Update & OOP

| Tool | Description |
| --- | --- |
| `plc_update_pou` | Update declaration and ST implementation of existing POU. |
| `plc_update_gvl` | Update declaration of existing GVL. |
| `plc_update_dut` | Update declaration of existing DUT. |
| `plc_update_interface` | Update declaration and XML methods/properties of existing Interface. |
| `plc_set_method` | Add/update method on POU with access modifier (`PUBLIC`, `PRIVATE`, `PROTECTED`, `INTERNAL`). |
| `plc_set_property` | Add/update property on POU or Interface with Getter/Setter and access modifier. |

### 9. PLC Code: Deletion

| Tool | Description |
| --- | --- |
| `plc_delete_item` | Delete POU, GVL, DUT, or Interface from disk and remove `<Compile Include="..." />` from `.plcproj`. |
| `plc_delete_method` | Remove specific `<Method>` XML element from POU. |
| `plc_delete_property` | Remove specific `<Property>` XML element from POU or Interface. |

### 10. PLC Library Management

| Tool | Description |
| --- | --- |
| `plc_list_libraries` | List all placeholder library references registered in `.plcproj`. |
| `plc_add_library` | Add placeholder reference (e.g. `Tc2_Math`, `Tc3_JsonXml`). |
| `plc_remove_library` | Remove placeholder reference from `.plcproj`. |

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

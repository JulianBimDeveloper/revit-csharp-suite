# Revit C# Add-in Suite (XTS Revit Suite)

A professional, production-grade Revit C# add-in suite designed for **Revit 2025 (.NET 8.0)**. This plugin implements advanced data synchronization with a cloud-hosted backend (**PocketBase**) and automated parameter auditing with formatted Excel generation (**EPPlus**).

---

## 🚀 Key Features

### 1. Cloud Database Synchronization (PocketBase)
-   **Bidirectional Metadata Sync**: Exports and imports global project parameters (`ProjectInformation`) directly to/from a PocketBase database using async HTTP services.
-   **Centralized Parameter Defaults**: Synchronizes model properties (e.g., Project Name, Client, Address, Issue Date) from cloud-configured default templates (`rvt_project_defaults`).
-   **Intelligent Local Caching**: Minimizes database roundtrips by caching master tables locally during element validation.

### 2. Model Auditing & Excel Export (EPPlus)
-   **Advanced Element Audit**: Validates model element parameters (Product Code, Zoning, Status, Source) against reference matrices in real time.
-   **Color-Coded Reports**: Generates highly formatted Excel spreadsheets using the EPPlus library:
    -   🟢 **Green**: Parameter value successfully validated against the database.
    -   🟠 **Orange**: Discrepancy detected (value does not exist in standard tables).
    -   ⚪ **White**: Empty parameter, flagged for input.
    -   🔘 **Light Grey**: Read-only/system parameters (excluded from audit).
-   **Interactive File Dialog**: Uses Windows Forms `SaveFileDialog` to allow the user to select the report location.

### 3. Cyberpunk-Styled Custom Dialogs
-   Includes custom GUI dialog overlays (`XtsCyberDialog` and `XtsSelectionDialog`) to provide modern user feedback and progress tracking during sync operations.

---

## 📂 Codebase Breakdown

-   **[App.cs](App.cs)**: Implements `IExternalApplication` to build the custom Ribbon UI panel and buttons.
-   **[Commands.cs](Commands.cs)**: Implements all `IExternalCommand` definitions:
    -   `XTS_ExportProjectInfo` & `XTS_ImportProjectInfo`
    -   `XTS_SyncProjectInfo` (dynamic cloud template applicator)
    -   `XTS_ExportObjects` (element-level audit & Excel generator)
-   **[PocketBaseService.cs](PocketBaseService.cs)**: Static helper managing asynchronous REST API calls, GET queries, and JSON payloads.
-   **[MasterCache.cs](MasterCache.cs)**: Implements lookup cache structures for faster audit processing.
-   **[Utils.cs](Utils.cs)**: Utility methods for Revit parameters, element selection, and type parsing.
-   **[XtsCyberDialog.cs](XtsCyberDialog.cs)** & **[XtsSelectionDialog.cs](XtsSelectionDialog.cs)**: UI dialog classes for user interaction.

---

## ⚙️ Compilation & Installation

### Prerequisiets
-   **Revit 2025 SDK** (or Revit 2025 installed locally).
-   **Target Framework**: **.NET 8.0** (Revit 2025's modern framework).
-   **NuGet Packages**:
    -   `EPPlus` (Excel package generation)
    -   `System.Text.Json` (JSON serialization)

### Setup
1.  Open the project in Visual Studio.
2.  Restore NuGet packages and resolve references to `RevitAPI.dll` and `RevitAPIUI.dll` (from your Revit installation folder).
3.  Build the solution in `Release` mode.
4.  Copy the compiled `XTS_RVT_Suite.dll` and the manifest [XTS_Revit_Suite.addin](XTS_Revit_Suite.addin) to the Revit Add-ins folder:
    `%APPDATA%\Autodesk\Revit\Addins\2025\`

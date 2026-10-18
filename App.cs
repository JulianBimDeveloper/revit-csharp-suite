using System;
using System.Reflection;
using Autodesk.Revit.UI;

namespace XTS_Revit_Suite
{
    public class App : IExternalApplication
    {
        public const string Version = "1.9.2";
        public const string TabName = "XTS Suite";

        public Result OnStartup(UIControlledApplication app)
        {
            try
            {
                // 1. Intentar crear la pestaña (ignoramos si ya existe)
                try { app.CreateRibbonTab(TabName); } catch { }

                string dllPath = Assembly.GetExecutingAssembly().Location;

                // 2. Panel: Project Information
                var panelInfo = app.CreateRibbonPanel(TabName, "Project Information");
                panelInfo.AddItem(CreateButton("XTS_ExportProjectInfo", "Export\nInfo", "Exporta información del proyecto a PocketBase.", Utils.IconType.Export, dllPath));
                panelInfo.AddItem(CreateButton("XTS_ImportProjectInfo", "Import\nInfo", "Importa información del proyecto desde PocketBase.", Utils.IconType.Import, dllPath));
                panelInfo.AddItem(CreateButton("XTS_SyncProjectInfo", "Auto\nInfo", "Sincroniza información del proyecto con PocketBase.", Utils.IconType.Sync, dllPath));

                // 3. Panel: Objects Parameters
                var panelObj = app.CreateRibbonPanel(TabName, "Objects Parameters");
                panelObj.AddItem(CreateButton("XTS_ExportObjects", "Export\nParams", "Exporta parámetros de objetos a Excel para revisión.", Utils.IconType.Export, dllPath));
                panelObj.AddItem(CreateButton("XTS_CreateSchedule", "Export\nTable", "Crea una tabla de planificación multicategoría editable en Revit.", Utils.IconType.Database, dllPath));
                panelObj.AddItem(CreateButton("XTS_ImportObjects", "Import\nParams", "Importa parámetros desde Excel al modelo.", Utils.IconType.Import, dllPath));
                panelObj.AddItem(CreateButton("XTS_MasterSync", "Auto\nParams", "Sincronización maestra de parámetros con PocketBase.", Utils.IconType.Sync, dllPath));
                panelObj.AddItem(CreateButton("XTS_HealthCheck", "Health\nCheck", "Verifica que todos los parámetros obligatorios existan.", Utils.IconType.Check, dllPath));

                // 4. Panel: Objects IFC
                var panelIFC = app.CreateRibbonPanel(TabName, "Objects IFC");
                panelIFC.AddItem(CreateButton("XTS_SyncIFC", "Auto\nIFC", "Sincroniza parámetros IFC desde la tabla master_productos.", Utils.IconType.Sync, dllPath));
                panelIFC.AddItem(CreateButton("XTS_ExportIFC", "Export\nIFC", "Abre el diálogo nativo de exportación IFC de Revit.", Utils.IconType.Export, dllPath));

                // 5. Panel: Setup
                var panelSetup = app.CreateRibbonPanel(TabName, "Setup");
                panelSetup.AddItem(CreateButton("XTS_AutoSetupParams", "Auto\nSetup", "Configura automáticamente todos los parámetros compartidos.", Utils.IconType.Sync, dllPath));

                // 6. Panel: Tools
                var panelTools = app.CreateRibbonPanel(TabName, "Tools");
                panelTools.AddItem(CreateButton("XTS_StampIds", "Stamp\nIDs", "Escribe el ID de objeto a todos los elementos.", Utils.IconType.ID, dllPath));
                panelTools.AddItem(CreateButton("XTS_SelectByParam", "Select\nBy Param", "Selecciona elementos por valor de parámetro.", Utils.IconType.Filter, dllPath));
                panelTools.AddItem(CreateButton("XTS_CopyParams", "Copy\nParams", "Copia parámetros de un elemento a otros.", Utils.IconType.Export, dllPath));
                panelTools.AddItem(CreateButton("XTS_SelectDuplicates", "Duplicates", "Selecciona elementos duplicados del modelo.", Utils.IconType.Duplicate, dllPath));
                panelTools.AddItem(CreateButton("XTS_SelectClean", "Select\nClean", "Selecciona elementos sin parámetros ADIF.", Utils.IconType.Filter, dllPath));
                panelTools.AddItem(CreateButton("XTS_HealthReset", "Health\nReset", "Restaura colores ByLayer de todos los elementos.", Utils.IconType.Check, dllPath));
                panelTools.AddItem(CreateButton("XTS_AuditModel", "Audit\nModel", "Auditoría del modelo contra parámetros ADIF.", Utils.IconType.Database, dllPath));

                // 7. Panel: Materials
                var panelMaterials = app.CreateRibbonPanel(TabName, "Materials");
                panelMaterials.AddItem(CreateButton("XTS_AssignMaterial", "Assign\nMaterial", "Asigna un material a los elementos seleccionados desde una lista del modelo.", Utils.IconType.Filter, dllPath));
                panelMaterials.AddItem(CreateButton("XTS_CleanMaterials", "Clean\nMaterials", "Elimina materiales no asignados conservando MAT_* usados.", Utils.IconType.Sync, dllPath));

                // 8. Panel: Info
                var panelVer = app.CreateRibbonPanel(TabName, "Info");
                panelVer.AddItem(CreateButton("XTS_Info", $"v{Version}", $"XTS Revit Suite v{Version}", Utils.IconType.XTS, dllPath));

                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                TaskDialog.Show("XTS Suite Error", $"Error al crear el Ribbon:\n{ex.Message}");
                return Result.Failed;
            }
        }

        public Result OnShutdown(UIControlledApplication app) => Result.Succeeded;

        private PushButtonData CreateButton(string cmdName, string text, string tooltip, Utils.IconType icon, string dllPath)
        {
            var btn = new PushButtonData(cmdName, text, dllPath, $"XTS_Revit_Suite.{cmdName}");
            btn.ToolTip = tooltip;
            btn.LargeImage = Utils.GetVectorIcon(icon);
            btn.Image = Utils.GetVectorIcon(icon);
            return btn;
        }
    }
}

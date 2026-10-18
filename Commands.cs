using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Windows.Forms;
using Autodesk.Revit.UI;
using Autodesk.Revit.DB;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB.Plumbing;

namespace XTS_Revit_Suite
{
    // ============================================================
    // HELPERS
    // ============================================================
    public static class RevitHelpers
    {
        /// <summary>
        /// Lee un parámetro buscando primero en el ejemplar (Instance) y luego en el tipo (ElementType).
        /// </summary>
        public static string GetParamValue(Element elem, string paramName)
        {
            // 1. Buscar en el ejemplar (Instance)
            foreach (Parameter p in elem.Parameters)
            {
                if (string.Equals(p.Definition?.Name, paramName, StringComparison.OrdinalIgnoreCase))
                {
                    string val = ReadParam(p);
                    if (!string.IsNullOrEmpty(val)) return val;
                }
            }

            // 2. Buscar en el tipo (ElementType)
            try
            {
                var typeId = elem.GetTypeId();
                if (typeId != null && typeId != ElementId.InvalidElementId)
                {
                    var elemType = elem.Document.GetElement(typeId);
                    if (elemType != null)
                    {
                        foreach (Parameter p in elemType.Parameters)
                        {
                            if (string.Equals(p.Definition?.Name, paramName, StringComparison.OrdinalIgnoreCase))
                            {
                                return ReadParam(p);
                            }
                        }
                    }
                }
            }
            catch { }

            return "";
        }

        private static string ReadParam(Parameter p)
        {
            if (p == null) return "";
            switch (p.StorageType)
            {
                case StorageType.String:
                    return p.AsString() ?? "";
                case StorageType.Integer:
                    return p.AsInteger().ToString();
                case StorageType.Double:
                    return p.AsValueString() ?? p.AsDouble().ToString();
                case StorageType.ElementId:
                    return p.AsValueString() ?? "";
                default:
                    return p.AsValueString() ?? "";
            }
        }

        /// <summary>
        /// Escribe un parámetro buscando primero en el ejemplar (Instance) y luego en el tipo (ElementType).
        /// Convierte el string al tipo correcto (Double, Integer, String) según StorageType.
        /// </summary>
        public static bool SetParamValue(Element elem, string paramName, string value)
        {
            // 1. Intentar escribir en el ejemplar (Instance) — recorrer TODOS (built-in + shared)
            //    Si hay duplicados (built-in read-only + shared writable), no parar en el primero.
            foreach (Parameter p in elem.Parameters)
            {
                if (string.Equals(p.Definition?.Name, paramName, StringComparison.OrdinalIgnoreCase))
                {
                    if (p.IsReadOnly) continue;
                    if (TrySetParam(p, value)) return true;
                }
            }

            // 2. Probar también LookupParameter (a veces encuentra shared parameters
            //    que el iterador no expone bien en ProjectInformation).
            try
            {
                var lp = elem.LookupParameter(paramName);
                if (lp != null && !lp.IsReadOnly && TrySetParam(lp, value)) return true;
            }
            catch { }

            // 3. Si no existe en el ejemplar, intentar en el tipo
            try
            {
                var typeId = elem.GetTypeId();
                if (typeId != null && typeId != ElementId.InvalidElementId)
                {
                    var elemType = elem.Document.GetElement(typeId);
                    if (elemType != null)
                    {
                        // 3a. Iteración completa del tipo
                        foreach (Parameter p in elemType.Parameters)
                        {
                            if (string.Equals(p.Definition?.Name, paramName, StringComparison.OrdinalIgnoreCase))
                            {
                                if (p.IsReadOnly) continue;
                                if (TrySetParam(p, value)) return true;
                            }
                        }
                        // 3b. LookupParameter en el tipo — familias de sistema (escaleras, MEP…)
                        //     a veces no exponen todos sus params en la colección Parameters
                        //     pero sí responden a LookupParameter directamente.
                        try
                        {
                            var lp2 = elemType.LookupParameter(paramName);
                            if (lp2 != null && !lp2.IsReadOnly && TrySetParam(lp2, value)) return true;
                        }
                        catch { }
                    }
                }
            }
            catch { }

            return false;
        }

        /// <summary>
        /// Convierte y setea un valor en un Parameter respetando su StorageType.
        /// </summary>
        private static bool TrySetParam(Parameter p, string value)
        {
            if (p == null || p.IsReadOnly) return false;
            try
            {
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                switch (p.StorageType)
                {
                    case StorageType.String:
                        p.Set(value ?? "");
                        return true;

                    case StorageType.Integer:
                        if (string.IsNullOrEmpty(value)) { p.Set(0); return true; }
                        // Yes/No params
                        if (string.Equals(value, "SI", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(value, "YES", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(value, "TRUE", StringComparison.OrdinalIgnoreCase) ||
                            value == "1") { p.Set(1); return true; }
                        if (string.Equals(value, "NO", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(value, "FALSE", StringComparison.OrdinalIgnoreCase) ||
                            value == "0") { p.Set(0); return true; }
                        if (int.TryParse(value, System.Globalization.NumberStyles.Any, inv, out int iv)) { p.Set(iv); return true; }
                        return false;

                    case StorageType.Double:
                        if (string.IsNullOrEmpty(value)) { p.Set(0.0); return true; }
                        // Probar invariant primero (1234.56) luego cultura local (1234,56)
                        if (double.TryParse(value, System.Globalization.NumberStyles.Any, inv, out double dv)) { p.Set(dv); return true; }
                        if (double.TryParse(value, out double dv2)) { p.Set(dv2); return true; }
                        return false;

                    case StorageType.ElementId:
                        // No soportado para evitar problemas
                        return false;

                    default:
                        return false;
                }
            }
            catch { return false; }
        }

        /// <summary>
        /// Extrae parte del nombre del tipo según su estructura:
        /// - 3 partes (A_B_C): devuelve C
        /// - 4 partes (A_B_C_D): devuelve C
        /// Cualquier otro formato: devuelve el nombre completo.
        /// </summary>
        public static string ExtractTypeNamePart(string fullTypeName)
        {
            if (string.IsNullOrEmpty(fullTypeName)) return fullTypeName;

            var parts = fullTypeName.Split('_');
            if (parts.Length == 3)
                return parts[2];
            else if (parts.Length == 4)
                return parts[2];
            else
                return fullTypeName;
        }

        /// <summary>
        /// Obtiene todos los elementos de modelo (instancias) del documento.
        /// No filtra por localización — cualquier elemento con categoría de modelo es candidato.
        /// La lógica de negocio downstream decide si procesar según los parámetros ADIF presentes.
        /// </summary>
        public static List<Element> GetAllModelElements(Document doc)
        {
            // Categorías de sistema/anotación que nunca tienen parámetros ADIF
            var excludedCategories = new HashSet<BuiltInCategory>
            {
                BuiltInCategory.OST_TitleBlocks,
                BuiltInCategory.OST_LegendComponents,
                BuiltInCategory.OST_Cameras,
                BuiltInCategory.OST_ReferenceLines,
                BuiltInCategory.OST_ReferencePoints,
                BuiltInCategory.OST_Grids,
                BuiltInCategory.OST_Levels,
                BuiltInCategory.OST_DetailComponents,
                BuiltInCategory.OST_Lines,
                BuiltInCategory.OST_SketchLines,
                BuiltInCategory.OST_SiteRegion,
                BuiltInCategory.OST_Phases
            };

            return new FilteredElementCollector(doc)
                .WhereElementIsNotElementType()
                .Where(e =>
                    e.Category != null &&
                    e.Category.CategoryType == CategoryType.Model &&
                    !excludedCategories.Contains(e.Category.BuiltInCategory) &&
                    !e.Name.Contains("Extensión") &&
                    !e.Name.Contains("extensión") &&
                    !e.Name.Contains("Boceto") &&
                    !e.Name.Contains("boceto") &&
                    !e.Name.Contains("<Boceto>") &&
                    e.Category?.Name != "Bocetos" &&
                    !string.IsNullOrEmpty(e.Name) &&
                    e.Name != "<Boceto>")
                .ToList();
        }
    }

    // ============================================================
    // 1. PANEL: PROJECT INFORMATION
    // ============================================================

    [Transaction(TransactionMode.Manual)]
    public class XTS_ExportProjectInfo : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            var doc = commandData.Application.ActiveUIDocument.Document;
            var projInfo = doc.ProjectInformation;

            try
            {
                var data = new Dictionary<string, object>
                {
                    { "nombre_archivo", doc.Title ?? "" },
                    { "ruta_archivo", doc.PathName ?? "" },
                    { "nombre_proyecto", projInfo.Name ?? "" },
                    { "numero_proyecto", projInfo.Number ?? "" },
                    { "cliente", projInfo.ClientName ?? "" },
                    { "direccion", projInfo.Address ?? "" },
                    { "estado_proyecto", projInfo.Status ?? "" },
                    { "autor", projInfo.Author ?? "" },
                    { "organizacion", projInfo.OrganizationName ?? "" },
                    { "fase_actual", doc.Phases.get_Item(doc.Phases.Size - 1)?.Name ?? "" },
                    { "origen", "Revit2025" }
                };

                var task = PocketBaseService.UpsertAsync("models", "nombre_archivo", doc.Title ?? "unknown", data);
                task.Wait();

                XtsCyberDialog.Show("XTS Suite", task.Result
                    ? $"✅ Información del proyecto exportada correctamente.\n\nProyecto: {projInfo.Name}"
                    : "❌ Error al exportar. ¿Está PocketBase ejecutándose?");

                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                return Result.Failed;
            }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public class XTS_ImportProjectInfo : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            var doc = commandData.Application.ActiveUIDocument.Document;

            try
            {
                var task = PocketBaseService.GetRecordsAsync("models", $"nombre_archivo='{doc.Title}'");
                task.Wait();
                var records = task.Result;

                if (records.Count == 0)
                {
                    XtsCyberDialog.Show("XTS Suite", "⚠️ No se encontraron datos en PocketBase para este archivo.");
                    return Result.Succeeded;
                }

                var record = records[0];
                string nombre = PocketBaseService.GetPropCI(record, "nombre_proyecto");
                string numero = PocketBaseService.GetPropCI(record, "numero_proyecto");
                string cliente = PocketBaseService.GetPropCI(record, "cliente");
                string direccion = PocketBaseService.GetPropCI(record, "direccion");
                string estado = PocketBaseService.GetPropCI(record, "estado_proyecto");
                string autor = PocketBaseService.GetPropCI(record, "autor");

                using (var tr = new Transaction(doc, "XTS Import Project Info"))
                {
                    tr.Start();
                    var pi = doc.ProjectInformation;
                    if (!string.IsNullOrEmpty(nombre)) pi.Name = nombre;
                    if (!string.IsNullOrEmpty(numero)) pi.Number = numero;
                    if (!string.IsNullOrEmpty(cliente)) pi.ClientName = cliente;
                    if (!string.IsNullOrEmpty(direccion)) pi.Address = direccion;
                    if (!string.IsNullOrEmpty(estado)) pi.Status = estado;
                    if (!string.IsNullOrEmpty(autor)) pi.Author = autor;
                    tr.Commit();
                }

                XtsCyberDialog.Show("XTS Suite", $"✅ Información importada correctamente.\n\nProyecto: {nombre}");
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                return Result.Failed;
            }
        }
    }


    [Transaction(TransactionMode.Manual)]
    public class XTS_SyncProjectInfo : IExternalCommand
    {
        // Mapeo: nombre en rvt_project_defaults → nombre real del parámetro en Revit (con tildes)
        private static readonly Dictionary<string, string> ParameterNameMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "Nombre_Organizacion",      "Nombre de organización" },
            { "Descripcion_Organizacion", "Descripción de organización" },
            { "Nombre_Edificio",          "Nombre del edificio" },
            { "Nombre_Cliente",           "Nombre de cliente" },
            { "Direccion_Proyecto",       "Dirección de proyecto" },
            { "Nombre_Proyecto",          "Nombre de proyecto" },
            { "Numero_Proyecto",          "Número de proyecto" },
            { "Estado",                   "Estado de proyecto" },
            { "Fecha_Emision",            "Fecha de emisión de proyecto" },
        };

        // Parámetros que deben ignorarse (no sincronizar si están vacíos)
        private static readonly HashSet<string> IgnoreIfEmpty = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "IfcSite GUID",
            "IfcBuilding GUID",
            "IfcProject GUID"
        };

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            var doc = commandData.Application.ActiveUIDocument.Document;

            try
            {
                // Leer rvt_project_defaults en background (evita deadlock con SynchronizationContext de Revit)
                var items = Task.Run(() => PocketBaseService.GetRecordsAsync("rvt_project_defaults", "")).Result;

                if (items.Count == 0)
                {
                    XtsCyberDialog.Show("XTS Suite", "⚠️ La tabla 'rvt_project_defaults' está vacía o no es accesible.");
                    return Result.Succeeded;
                }

                int applied = 0;
                int skipped = 0;
                var failedParams = new List<string>();
                using (var tr = new Transaction(doc, "XTS Sync Project Info"))
                {
                    tr.Start();
                    var projInfo = doc.ProjectInformation;

                    foreach (var item in items)
                    {
                        string key = PocketBaseService.GetPropCI(item, "property_name");
                        string val = PocketBaseService.GetPropCI(item, "property_value");

                        if (string.IsNullOrEmpty(key)) continue;

                        // Saltar parámetros que están en la lista IgnoreIfEmpty si están vacíos
                        if (string.IsNullOrEmpty(val) && IgnoreIfEmpty.Contains(key))
                        {
                            skipped++;
                            continue;
                        }

                        // Fecha_Emision o placeholder {date} → siempre fecha de hoy
                        if (string.Equals(key, "Fecha_Emision", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(val, "{date}", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(val, "{today}", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(val, "{fecha}", StringComparison.OrdinalIgnoreCase))
                            val = DateTime.Now.ToString("dd/MM/yyyy");

                        // ADIF_00_Codigo_Archivo → nombre real del archivo Revit actual (.rvt)
                        if (string.Equals(key, "ADIF_00_Codigo_Archivo", StringComparison.OrdinalIgnoreCase))
                        {
                            string fileName;
                            if (!string.IsNullOrEmpty(doc.PathName))
                                fileName = System.IO.Path.GetFileName(doc.PathName);
                            else
                                fileName = (doc.Title ?? "Sin_Guardar") + ".rvt";
                            val = fileName;
                        }

                        // INGR_Disciplina_Modelo → último segmento del nombre de archivo tras '_'
                        // Ej: "323275070190-ACO-..._MEA_TELECO.rvt" → "TELECO"
                        if (string.Equals(key, "INGR_Disciplina_Modelo", StringComparison.OrdinalIgnoreCase))
                        {
                            string rawName = !string.IsNullOrEmpty(doc.PathName)
                                ? System.IO.Path.GetFileNameWithoutExtension(doc.PathName)
                                : (doc.Title ?? "Sin_Guardar");
                            var parts = rawName.Split('_');
                            val = parts[parts.Length - 1];
                        }

                        // Traducir nombre PB al nombre real de Revit (maneja tildes)
                        string revitParamName = ParameterNameMap.TryGetValue(key, out var mapped) ? mapped : key;

                        if (RevitHelpers.SetParamValue(projInfo, revitParamName, val))
                            applied++;
                        else
                            failedParams.Add(revitParamName);
                    }

                    tr.Commit();
                }

                string msg = $"✅ Sync Project Info completado.\n\n" +
                             $"Propiedades aplicadas: {applied}/{items.Count}";
                if (skipped > 0)
                    msg += $"\nSaltadas (vacías): {skipped}";
                if (failedParams.Count > 0)
                    msg += $"\n\n⚠️ No encontrados/escribibles ({failedParams.Count}):\n  • " +
                           string.Join("\n  • ", failedParams);

                XtsCyberDialog.Show("XTS Suite", msg);
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                return Result.Failed;
            }
        }
    }

    // ============================================================
    // 2. PANEL: OBJECTS PARAMETERS
    // ============================================================

    [Transaction(TransactionMode.ReadOnly)]
    public class XTS_ExportObjects : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            var doc = commandData.Application.ActiveUIDocument.Document;

            try
            {
                // Cargar maestros para validación
                var (products, zones, states) = Task.Run(() =>
                    MasterCache.GetMastersAsync()).Result;

                // Crear índices filtrando valores vacíos y eliminando duplicados (mantener el primero)
                var productIndex = products
                    .Where(p => !string.IsNullOrEmpty(PocketBaseService.GetPropCI(p, "ADIF_00_Codigo_Producto")))
                    .GroupBy(p => PocketBaseService.GetPropCI(p, "ADIF_00_Codigo_Producto"))
                    .ToDictionary(g => g.Key, g => g.First());

                var zoneIndex = zones
                    .Where(z => !string.IsNullOrEmpty(PocketBaseService.GetPropCI(z, "ADIF_02_Zonificacion")))
                    .GroupBy(z => PocketBaseService.GetPropCI(z, "ADIF_02_Zonificacion"))
                    .ToDictionary(g => g.Key, g => g.First());

                var stateIndex = states
                    .Where(s => !string.IsNullOrEmpty(PocketBaseService.GetPropCI(s, "ADIF_03_Codigo_Estado")))
                    .GroupBy(s => PocketBaseService.GetPropCI(s, "ADIF_03_Codigo_Estado"))
                    .ToDictionary(g => g.Key, g => g.First());

                var modelElements = RevitHelpers.GetAllModelElements(doc).ToList();

                // Preparar datos
                var elementData = new List<ElementExportData>();
                int ok = 0, errors = 0, empty = 0;

                foreach (var elem in modelElements)
                {
                    // Obtener familia
                    string familia = elem.Category?.Name ?? "?";
                    string tipo = "?";

                    // Filtrar bocetos - case insensitive
                    string familiaLower = familia.ToLower();
                    string nameLower = elem.Name.ToLower();

                    if (familiaLower.Contains("boceto") || familia == "<Boceto>" ||
                        nameLower.Contains("boceto") || elem.Name == "<Boceto>")
                        continue;

                    // Obtener tipo del elemento
                    try
                    {
                        var typeId = elem.GetTypeId();
                        if (typeId != null && typeId != ElementId.InvalidElementId)
                        {
                            var elemType = doc.GetElement(typeId);
                            if (elemType != null)
                                tipo = elemType.Name;
                        }
                    }
                    catch { }

                    // Filtrar si tipo es boceto - case insensitive
                    string tipoLower = tipo.ToLower();
                    if (tipoLower.Contains("boceto") || tipo == "<Boceto>")
                        continue;

                    var codigo = RevitHelpers.GetParamValue(elem, "ADIF_00_Codigo_Producto") ?? "";
                    var zona = RevitHelpers.GetParamValue(elem, "ADIF_02_Zonificacion") ?? "";
                    var estado = RevitHelpers.GetParamValue(elem, "ADIF_03_Codigo_Estado") ?? "";
                    var fuente = RevitHelpers.GetParamValue(elem, "ADIF_03_Fuente_Definicion") ?? "";

                    bool codigoOK = !string.IsNullOrEmpty(codigo) && productIndex.ContainsKey(codigo);
                    bool zonaOK = !string.IsNullOrEmpty(zona) && zoneIndex.ContainsKey(zona);
                    bool estadoOK = !string.IsNullOrEmpty(estado) && stateIndex.ContainsKey(estado);
                    bool fuenteOK = !string.IsNullOrEmpty(fuente);

                    var data = new ElementExportData
                    {
                        UniqueId = elem.UniqueId,
                        ObjectId = elem.Id.Value.ToString(),
                        Familia = familia,
                        Tipo = tipo,
                        Codigo = codigo,
                        Zona = zona,
                        Estado = estado,
                        Fuente = fuente,
                        CodigoOK = codigoOK,
                        ZonaOK = zonaOK,
                        EstadoOK = estadoOK,
                        FuenteOK = fuenteOK
                    };

                    elementData.Add(data);

                    if (string.IsNullOrEmpty(codigo) && string.IsNullOrEmpty(zona) &&
                        string.IsNullOrEmpty(estado) && string.IsNullOrEmpty(fuente))
                        empty++;
                    else if (!codigoOK || !zonaOK || !estadoOK || !fuenteOK)
                        errors++;
                    else
                        ok++;
                }

                // Ordenar: Familia → Tipo → Status (errores primero, luego OK, luego vacíos)
                elementData = elementData
                    .OrderBy(e => e.Familia)
                    .ThenBy(e => e.Tipo)
                    .ThenBy(e =>
                    {
                        // Errores (naranja) = 0, OK (verde) = 1, Vacíos (blanco) = 2
                        bool isEmpty = string.IsNullOrEmpty(e.Codigo) && string.IsNullOrEmpty(e.Zona) &&
                                     string.IsNullOrEmpty(e.Estado) && string.IsNullOrEmpty(e.Fuente);
                        if (isEmpty) return 2;
                        bool hasError = !e.CodigoOK || !e.ZonaOK || !e.EstadoOK || !e.FuenteOK;
                        return hasError ? 0 : 1;
                    })
                    .ToList();

                // Generar nombre por defecto y mostrar SaveFileDialog
                string defaultFilename = GenerateDefaultFilename(doc.Title);
                var saveDialog = new System.Windows.Forms.SaveFileDialog
                {
                    FileName = defaultFilename,
                    Filter = "Excel Files (*.xlsx)|*.xlsx|All Files (*.*)|*.*",
                    InitialDirectory = System.Environment.GetFolderPath(System.Environment.SpecialFolder.Desktop),
                    DefaultExt = "xlsx"
                };

                if (saveDialog.ShowDialog() != System.Windows.Forms.DialogResult.OK)
                {
                    return Result.Succeeded;
                }

                string excelPath = saveDialog.FileName;
                if (!excelPath.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
                {
                    excelPath += ".xlsx";
                }

                GenerateExcel(excelPath, elementData, ok, errors, empty);

                XtsCyberDialog.Show("XTS Suite",
                    $"✅ Excel generado correctamente.\n\n" +
                    $"✓ OK: {ok}\n" +
                    $"✗ Errores: {errors}\n" +
                    $"⚠ Vacíos: {empty}\n\n" +
                    $"📁 Archivo:\n{System.IO.Path.GetFileName(excelPath)}");

                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                XtsCyberDialog.Show("XTS Suite - Error", $"❌ Error en Export:\n\n{ex.Message}");
                return Result.Failed;
            }
        }

        private void GenerateExcel(string path, List<ElementExportData> data, int ok, int errors, int empty)
        {
            using (var pkg = new OfficeOpenXml.ExcelPackage())
            {
                // Sheet única: VALIDACIÓN (combinada)
                var ws = pkg.Workbook.Worksheets.Add("VALIDACIÓN");
                FillValidationSheet(ws, data, ok, errors, empty);

                // Guardar
                pkg.SaveAs(new System.IO.FileInfo(path));
            }
        }

        private void FillValidationSheet(OfficeOpenXml.ExcelWorksheet ws, List<ElementExportData> data, int ok, int errors, int empty)
        {
            var darkGray = System.Drawing.Color.FromArgb(44, 62, 80);      // #2c3e50 - headers
            var lightGray = System.Drawing.Color.FromArgb(236, 240, 241);   // #ecf0f1 - no editable
            var white = System.Drawing.Color.White;                          // editable y vacío
            var orange = System.Drawing.Color.FromArgb(230, 126, 34);        // #e67e22 - no coincide
            var green = System.Drawing.Color.FromArgb(46, 204, 113);         // #2ecc71 - OK
            var borderGray = System.Drawing.Color.FromArgb(149, 165, 166);   // #95a5a6 - bordes

            // Título y estadísticas
            ws.Cells["A1"].Value = "AUDITORÍA DE PARÁMETROS BIM";
            ws.Cells["A1"].Style.Font.Bold = true;
            ws.Cells["A1"].Style.Font.Size = 14;
            ws.Cells["A1"].Style.Font.Color.SetColor(darkGray);

            ws.Cells["A2"].Value = $"Fecha: {DateTime.Now:dd-MM-yyyy HH:mm}";
            ws.Cells["A2"].Style.Font.Size = 11;
            ws.Cells["A3"].Value = $"✓ OK: {ok}  |  ⚠ Errores: {errors}  |  ◯ Vacíos: {empty}";
            ws.Cells["A3"].Style.Font.Bold = true;

            // Headers
            ws.Cells["A5"].Value = "Unique ID";
            ws.Cells["B5"].Value = "Object ID";
            ws.Cells["C5"].Value = "Familia";
            ws.Cells["D5"].Value = "Tipo";
            ws.Cells["E5"].Value = "ADIF_00_Código";
            ws.Cells["F5"].Value = "ADIF_02_Zona";
            ws.Cells["G5"].Value = "ADIF_03_Estado";
            ws.Cells["H5"].Value = "ADIF_03_Fuente";

            // Estilo headers
            for (int col = 1; col <= 8; col++)
            {
                var cell = ws.Cells[5, col];
                cell.Style.Font.Color.SetColor(System.Drawing.Color.White);
                cell.Style.Fill.PatternType = OfficeOpenXml.Style.ExcelFillStyle.Solid;
                cell.Style.Fill.BackgroundColor.SetColor(darkGray);
                cell.Style.Font.Bold = true;
                cell.Style.Border.Bottom.Style = OfficeOpenXml.Style.ExcelBorderStyle.Medium;
                cell.Style.Border.Bottom.Color.SetColor(borderGray);
            }

            // Data - coloreo por celda individual
            int row = 6;
            foreach (var elem in data)
            {
                ws.Cells[row, 1].Value = elem.UniqueId;
                ws.Cells[row, 2].Value = elem.ObjectId;
                ws.Cells[row, 3].Value = elem.Familia;
                ws.Cells[row, 4].Value = elem.Tipo;
                ws.Cells[row, 5].Value = elem.Codigo;
                ws.Cells[row, 6].Value = elem.Zona;
                ws.Cells[row, 7].Value = elem.Estado;
                ws.Cells[row, 8].Value = elem.Fuente;

                // Aplicar estilos a cada celda
                for (int col = 1; col <= 8; col++)
                {
                    var cell = ws.Cells[row, col];
                    cell.Style.Fill.PatternType = OfficeOpenXml.Style.ExcelFillStyle.Solid;

                    // Celdas no editables (A-D): gris claro
                    if (col <= 4)
                    {
                        cell.Style.Fill.BackgroundColor.SetColor(lightGray);
                    }
                    else
                    {
                        // Celdas editables (E-H): colorear según validación individual
                        System.Drawing.Color cellColor = white;

                        if (col == 5) // ADIF_00_Código
                        {
                            if (string.IsNullOrEmpty(elem.Codigo))
                                cellColor = white; // Vacío / Editable
                            else if (!elem.CodigoOK)
                                cellColor = orange; // No coincide
                            else
                                cellColor = green; // OK
                        }
                        else if (col == 6) // ADIF_02_Zona
                        {
                            if (string.IsNullOrEmpty(elem.Zona))
                                cellColor = white; // Vacío / Editable
                            else if (!elem.ZonaOK)
                                cellColor = orange; // No coincide
                            else
                                cellColor = green; // OK
                        }
                        else if (col == 7) // ADIF_03_Estado
                        {
                            if (string.IsNullOrEmpty(elem.Estado))
                                cellColor = white; // Vacío / Editable
                            else if (!elem.EstadoOK)
                                cellColor = orange; // No coincide
                            else
                                cellColor = green; // OK
                        }
                        else if (col == 8) // ADIF_03_Fuente
                        {
                            if (string.IsNullOrEmpty(elem.Fuente))
                                cellColor = white; // Vacío / Editable
                            else if (!elem.FuenteOK)
                                cellColor = orange; // No coincide
                            else
                                cellColor = green; // OK
                        }

                        cell.Style.Fill.BackgroundColor.SetColor(cellColor);
                    }

                    // Bordes gris
                    cell.Style.Border.Bottom.Style = OfficeOpenXml.Style.ExcelBorderStyle.Thin;
                    cell.Style.Border.Bottom.Color.SetColor(borderGray);
                    cell.Style.Border.Right.Style = OfficeOpenXml.Style.ExcelBorderStyle.Thin;
                    cell.Style.Border.Right.Color.SetColor(borderGray);
                    cell.Style.Border.Left.Style = OfficeOpenXml.Style.ExcelBorderStyle.Thin;
                    cell.Style.Border.Left.Color.SetColor(borderGray);
                }

                row++;
            }

            // Ancho de columnas
            ws.Column(1).Width = 35;
            ws.Column(2).Width = 14;
            ws.Column(3).Width = 20;
            ws.Column(4).Width = 20;
            ws.Column(5).Width = 18;
            ws.Column(6).Width = 18;
            ws.Column(7).Width = 18;
            ws.Column(8).Width = 18;

            // Leyenda mejorada
            int legendRow = row + 2;
            ws.Cells[$"A{legendRow}"].Value = "LEYENDA";
            ws.Cells[$"A{legendRow}"].Style.Font.Bold = true;
            ws.Cells[$"A{legendRow}"].Style.Font.Size = 11;
            ws.Cells[$"A{legendRow}"].Style.Font.Color.SetColor(darkGray);

            legendRow++;

            // Verde
            ws.Cells[$"A{legendRow}"].Style.Fill.PatternType = OfficeOpenXml.Style.ExcelFillStyle.Solid;
            ws.Cells[$"A{legendRow}"].Style.Fill.BackgroundColor.SetColor(green);
            ws.Cells[$"B{legendRow}"].Value = "✓ Parámetro validado correctamente (coincide con CLASIF_RIH)";
            ws.Cells[$"B{legendRow}"].Style.Font.Size = 10;

            legendRow++;

            // Naranja
            ws.Cells[$"A{legendRow}"].Style.Fill.PatternType = OfficeOpenXml.Style.ExcelFillStyle.Solid;
            ws.Cells[$"A{legendRow}"].Style.Fill.BackgroundColor.SetColor(orange);
            ws.Cells[$"B{legendRow}"].Value = "⚠ Parámetro existe pero NO coincide con CLASIF_RIH";
            ws.Cells[$"B{legendRow}"].Style.Font.Size = 10;

            legendRow++;

            // Blanco
            ws.Cells[$"A{legendRow}"].Style.Fill.PatternType = OfficeOpenXml.Style.ExcelFillStyle.Solid;
            ws.Cells[$"A{legendRow}"].Style.Fill.BackgroundColor.SetColor(white);
            ws.Cells[$"A{legendRow}"].Style.Border.BorderAround(OfficeOpenXml.Style.ExcelBorderStyle.Thin);
            ws.Cells[$"B{legendRow}"].Value = "◯ Celda editable y vacía (sin valor)";
            ws.Cells[$"B{legendRow}"].Style.Font.Size = 10;

            legendRow++;

            // Gris claro
            ws.Cells[$"A{legendRow}"].Style.Fill.PatternType = OfficeOpenXml.Style.ExcelFillStyle.Solid;
            ws.Cells[$"A{legendRow}"].Style.Fill.BackgroundColor.SetColor(lightGray);
            ws.Cells[$"B{legendRow}"].Value = "Columna de referencia (Unique ID, Object ID, Familia, Tipo) — no editable";
            ws.Cells[$"B{legendRow}"].Style.Font.Size = 10;

            // Sin protección - permite cambiar anchos de columnas
            ws.Protection.IsProtected = false;
        }

        private string GenerateDefaultFilename(string rvtTitle)
        {
            string code = ExtractCodeFromFilename(rvtTitle);
            string date = DateTime.Now.ToString("yyyyMMdd");
            return $"{date}_{code}_BIMObjectsParameters.xlsx";
        }

        private string ExtractCodeFromFilename(string filename)
        {
            // Remover extensión .rvt si existe
            if (filename.EndsWith(".rvt", StringComparison.OrdinalIgnoreCase))
                filename = filename.Substring(0, filename.Length - 4);

            // Dividir por separadores - y _
            var parts = System.Text.RegularExpressions.Regex.Split(filename, @"[-_]");

            // Validar que tengamos al menos 9 partes
            if (parts.Length < 9)
            {
                // Fallback: usar el nombre del archivo sin caracteres especiales
                return System.Text.RegularExpressions.Regex.Replace(filename, @"[^a-zA-Z0-9]", "_");
            }

            // Extraer partes 5, 8, 9 (índices 4, 7, 8 en 0-based)
            string part5 = parts[4].Trim();
            string part8 = parts[7].Trim();
            string part9 = parts[8].Trim();

            // Validar que no estén vacíos
            if (string.IsNullOrWhiteSpace(part5) || string.IsNullOrWhiteSpace(part8) || string.IsNullOrWhiteSpace(part9))
            {
                // Fallback si falta alguna parte
                return System.Text.RegularExpressions.Regex.Replace(filename, @"[^a-zA-Z0-9]", "_");
            }

            return $"{part5}_{part8}_{part9}";
        }

        private class ElementExportData
        {
            public string UniqueId { get; set; }
            public string ObjectId { get; set; }
            public string Familia { get; set; }
            public string Tipo { get; set; }
            public string Codigo { get; set; }
            public string Zona { get; set; }
            public string Estado { get; set; }
            public string Fuente { get; set; }
            public bool CodigoOK { get; set; }
            public bool ZonaOK { get; set; }
            public bool EstadoOK { get; set; }
            public bool FuenteOK { get; set; }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public class XTS_ImportObjects : IExternalCommand
    {
        private class ExcelRecord
        {
            public string ObjectId { get; set; }
            // null = celda vacía en Excel = no tocar el parámetro en el modelo
            public string Codigo { get; set; }
            public string Zona { get; set; }
            public string Estado { get; set; }
            public string Fuente { get; set; }
        }

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            var doc = commandData.Application.ActiveUIDocument.Document;

            try
            {
                // 1. File picker
                var dialog = new System.Windows.Forms.OpenFileDialog
                {
                    Title = "Selecciona el Excel de parámetros (exportado desde Export Params)",
                    Filter = "Excel Files (*.xlsx)|*.xlsx|All Files (*.*)|*.*",
                    InitialDirectory = System.Environment.GetFolderPath(System.Environment.SpecialFolder.Desktop)
                };

                if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK)
                    return Result.Cancelled;

                string filePath = dialog.FileName;

                if (!System.IO.File.Exists(filePath))
                {
                    XtsCyberDialog.Show("Error", $"Archivo no encontrado: {filePath}");
                    return Result.Failed;
                }

                // 2. Leer Excel — celdas vacías quedan como null (no tocar ese parámetro)
                var recordsList = new List<ExcelRecord>();
                using (var pkg = new OfficeOpenXml.ExcelPackage(new System.IO.FileInfo(filePath)))
                {
                    var ws = pkg.Workbook.Worksheets[0];
                    if (ws == null)
                    {
                        XtsCyberDialog.Show("Error", "No se encontraron hojas en el Excel.");
                        return Result.Failed;
                    }

                    int lastRow = ws.Dimension?.End.Row ?? 0;
                    if (lastRow < 6)
                    {
                        XtsCyberDialog.Show("Error", "El Excel está vacío o tiene formato inválido.");
                        return Result.Failed;
                    }

                    for (int row = 6; row <= lastRow; row++)
                    {
                        try
                        {
                            var objectIdCell = ws.Cells[row, 2]; // Columna B: Object ID
                            if (objectIdCell.Value == null) continue;

                            // null = celda vacía = no escribir ese parámetro
                            string GetCell(int col)
                            {
                                var v = ws.Cells[row, col].Value?.ToString()?.Trim();
                                return string.IsNullOrEmpty(v) ? null : v;
                            }

                            var record = new ExcelRecord
                            {
                                ObjectId = objectIdCell.Value.ToString().Trim(),
                                Codigo = GetCell(5),  // E: ADIF_00_Código
                                Zona   = GetCell(6),  // F: ADIF_02_Zona
                                Estado = GetCell(7),  // G: ADIF_03_Estado
                                Fuente = GetCell(8)   // H: ADIF_03_Fuente
                            };
                            recordsList.Add(record);
                        }
                        catch (Exception ex)
                        {
                            System.Diagnostics.Debug.WriteLine($"Row {row} parse error: {ex.Message}");
                        }
                    }
                }

                if (recordsList.Count == 0)
                {
                    XtsCyberDialog.Show("XTS Suite", "⚠ No se encontraron datos válidos en el Excel.");
                    return Result.Succeeded;
                }

                // 3. Cargar maestros para validar valores antes de escribir
                var (products, zones, states) = Task.Run(() => MasterCache.GetMastersAsync()).Result;

                var validCodigos = products
                    .Select(p => PocketBaseService.GetPropCI(p, "ADIF_00_Codigo_Producto"))
                    .Where(s => !string.IsNullOrEmpty(s))
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                var validZonas = zones
                    .Select(z => PocketBaseService.GetPropCI(z, "ADIF_02_Zonificacion"))
                    .Where(s => !string.IsNullOrEmpty(s))
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                var validEstados = states
                    .Select(s => PocketBaseService.GetPropCI(s, "ADIF_03_Codigo_Estado"))
                    .Where(s => !string.IsNullOrEmpty(s))
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                // 4. Escribir en el modelo
                int updated = 0, skipped = 0, notFound = 0;
                var invalidValues = new HashSet<string>();

                using (var trans = new Transaction(doc, "Import Parameters"))
                {
                    trans.Start();

                    foreach (var record in recordsList)
                    {
                        if (!long.TryParse(record.ObjectId, out long elemIdValue))
                        {
                            System.Diagnostics.Debug.WriteLine($"Invalid Object ID: {record.ObjectId}");
                            continue;
                        }

                        var elem = doc.GetElement(new ElementId(elemIdValue));
                        if (elem == null) { notFound++; continue; }

                        bool anyWritten = false;

                        if (record.Codigo != null)
                        {
                            if (!validCodigos.Contains(record.Codigo))
                                invalidValues.Add($"Código: {record.Codigo}");
                            else
                            {
                                RevitHelpers.SetParamValue(elem, "ADIF_00_Codigo_Producto", record.Codigo);
                                anyWritten = true;
                            }
                        }
                        if (record.Zona != null)
                        {
                            if (!validZonas.Contains(record.Zona))
                                invalidValues.Add($"Zona: {record.Zona}");
                            else
                            {
                                RevitHelpers.SetParamValue(elem, "ADIF_02_Zonificacion", record.Zona);
                                anyWritten = true;
                            }
                        }
                        if (record.Estado != null)
                        {
                            if (!validEstados.Contains(record.Estado))
                                invalidValues.Add($"Estado: {record.Estado}");
                            else
                            {
                                RevitHelpers.SetParamValue(elem, "ADIF_03_Codigo_Estado", record.Estado);
                                anyWritten = true;
                            }
                        }
                        if (record.Fuente != null)
                        {
                            RevitHelpers.SetParamValue(elem, "ADIF_03_Fuente_Definicion", record.Fuente);
                            anyWritten = true;
                        }

                        if (anyWritten) updated++;
                        else skipped++;
                    }

                    trans.Commit();
                }

                // 5. Mostrar resultado
                var sb = new System.Text.StringBuilder();
                sb.AppendLine("✅ Importación completada.");
                sb.AppendLine();
                sb.AppendLine($"✓ Elementos con cambios: {updated}");
                sb.AppendLine($"◯ Sin cambios (celdas vacías): {skipped}");
                if (notFound > 0)
                    sb.AppendLine($"⚠ No encontrados en modelo: {notFound}");
                if (invalidValues.Count > 0)
                {
                    sb.AppendLine();
                    sb.AppendLine("❌ Valores no válidos (no escritos):");
                    foreach (var v in invalidValues.Take(10))
                        sb.AppendLine($"  • {v}");
                    if (invalidValues.Count > 10)
                        sb.AppendLine($"  ... y {invalidValues.Count - 10} más");
                    sb.AppendLine();
                    sb.AppendLine("Corrígelos en el Excel o en PocketBase y vuelve a importar.");
                }

                XtsCyberDialog.Show("Import Params", sb.ToString());
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                XtsCyberDialog.Show("Error", $"Import fallido: {ex.Message}");
                return Result.Failed;
            }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public class XTS_MasterSync : IExternalCommand
    {
        private static readonly string[] RequiredParams = new[]
        {
            "ADIF_00_Codigo_Producto",
            "ADIF_02_Zonificacion",
            "ADIF_03_Codigo_Estado",
            "ADIF_03_Fuente_Definicion"
        };

        // Helper: solo escribe si el valor no está vacío (para no sobrescribir defaults con strings vacíos del maestro)
        private static bool SetIfNotEmpty(Element elem, string paramName, string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return false;
            return RevitHelpers.SetParamValue(elem, paramName, value);
        }

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            var doc = commandData.Application.ActiveUIDocument.Document;

            try
            {
                // 1. Obtener maestros (con caché de 10 minutos)
                // IMPORTANTE: Task.Run para evitar deadlock con SynchronizationContext de Revit UI
                var masterTask = Task.Run(() => MasterCache.GetMastersAsync());
                if (!masterTask.Wait(30000))
                {
                    XtsCyberDialog.Show("XTS Suite", "❌ Timeout: PocketBase está tardando demasiado. Verifica que esté corriendo en http://localhost:8090");
                    return Result.Failed;
                }

                var masters = masterTask.Result;
                var products = masters.products;
                var zones = masters.zones;
                var states = masters.states;

                if (products.Count == 0 || zones.Count == 0 || states.Count == 0)
                {
                    XtsCyberDialog.Show("XTS Suite", "❌ No se pudieron obtener los maestros de PocketBase (productos, zonificación o estados vacíos).");
                    return Result.Succeeded;
                }

                // 1b. Obtener defaults de rvt_object_defaults
                var objectDefaults = new Dictionary<string, string>();
                string defaultsError = "";
                try
                {
                    var defaultsTask = Task.Run(() => PocketBaseService.GetAllRecordsAsync("rvt_object_defaults"));
                    if (defaultsTask.Wait(10000))
                    {
                        foreach (var item in defaultsTask.Result)
                        {
                            string paramName = PocketBaseService.GetPropCI(item, "param_name");
                            string paramValue = PocketBaseService.GetPropCI(item, "param_value");
                            if (!string.IsNullOrEmpty(paramName))
                                objectDefaults[paramName] = paramValue ?? "";
                        }
                    }
                    else
                    {
                        defaultsError = "⏱️ Timeout (10s) leyendo rvt_object_defaults";
                    }
                }
                catch (Exception ex)
                {
                    defaultsError = $"❌ Error: {ex.GetType().Name} - {ex.Message}";
                }

                // 2. Crear índices (diccionarios) para búsquedas rápidas
                var productIndex = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
                var zoneIndex = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
                var stateIndex = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);

                foreach (var p in products)
                {
                    string key = PocketBaseService.GetPropCI(p, "ADIF_00_Codigo_Producto");
                    if (!string.IsNullOrEmpty(key) && !productIndex.ContainsKey(key))
                        productIndex[key] = p;
                }

                foreach (var z in zones)
                {
                    string key = PocketBaseService.GetPropCI(z, "ADIF_02_Zonificacion");
                    if (!string.IsNullOrEmpty(key) && !zoneIndex.ContainsKey(key))
                        zoneIndex[key] = z;
                }

                foreach (var s in states)
                {
                    string key = PocketBaseService.GetPropCI(s, "ADIF_03_Codigo_Estado");
                    if (!string.IsNullOrEmpty(key) && !stateIndex.ContainsKey(key))
                        stateIndex[key] = s;
                }

                var modelElements = RevitHelpers.GetAllModelElements(doc);
                int updated = 0;
                int skipped = 0;
                int productsFound = 0;
                int zonesFound = 0;
                int statesFound = 0;
                int productsMissing = 0;
                int zonesMissing = 0;
                int statesMissing = 0;
                int defaultsWritten = 0;
                var missingProductCodes = new HashSet<string>();

                using (var tr = new Transaction(doc, "XTS Master Sync"))
                {
                    tr.Start();

                    foreach (var elem in modelElements)
                    {
                        string codigo = RevitHelpers.GetParamValue(elem, "ADIF_00_Codigo_Producto");
                        string zona = RevitHelpers.GetParamValue(elem, "ADIF_02_Zonificacion");
                        string estado = RevitHelpers.GetParamValue(elem, "ADIF_03_Codigo_Estado");

                        // ── PASO 0: DEFAULTS DE PocketBase (se aplican a TODOS los elementos del modelo) ──
                        foreach (var kvp in objectDefaults)
                        {
                            if (RevitHelpers.SetParamValue(elem, kvp.Key, kvp.Value))
                                defaultsWritten++;
                        }

                        // Los pasos siguientes (maestros, IFC, ID) solo para elementos con código producto
                        if (string.IsNullOrEmpty(codigo))
                        {
                            skipped++;
                            continue;
                        }

                        bool processedAnything = false;

                        // ── PASO 1: ID OBJETO (Id numérico de Revit, NO UniqueId) ──
                        // En Revit usamos Element.Id (entero como 749639), no el UniqueId GUID.
                        RevitHelpers.SetParamValue(elem, "ADIF_00_Id_Objeto", elem.Id.Value.ToString());

                        // ── PASO 3: BUSCAR EN MASTER_PRODUCTOS (sobrescribe defaults solo si hay valor) ──
                        if (productIndex.TryGetValue(codigo, out var productMatch))
                        {
                            SetIfNotEmpty(elem, "ADIF_00_Descripcion_Producto",
                                PocketBaseService.GetPropCI(productMatch, "ADIF_00_Descripcion_Producto"));
                            SetIfNotEmpty(elem, "ADIF_00_Disciplina",
                                PocketBaseService.GetPropCI(productMatch, "ADIF_00_Disciplina"));
                            SetIfNotEmpty(elem, "ADIF_00_Subdisciplina",
                                PocketBaseService.GetPropCI(productMatch, "ADIF_00_Subdisciplina"));
                            SetIfNotEmpty(elem, "ADIF_03_Codigo_Estudio",
                                PocketBaseService.GetPropCI(productMatch, "ADIF_03_Codigo_Estudio"));
                            SetIfNotEmpty(elem, "ADIF_05_Unidad",
                                PocketBaseService.GetPropCI(productMatch, "ADIF_05_Unidad"));

                            // ── Obtener datos del elemento para parámetros IFC ──
                            string idObjeto = RevitHelpers.GetParamValue(elem, "ADIF_00_Id_Objeto");
                            string nombrTipo = "";
                            try
                            {
                                var typeId = elem.GetTypeId();
                                if (typeId != null && typeId != ElementId.InvalidElementId)
                                {
                                    var elemType = doc.GetElement(typeId);
                                    if (elemType != null) nombrTipo = elemType.Name;
                                }
                            }
                            catch { }

                            // ── Parámetros IFC nativos de Revit — siempre escribir (incluso vacío para limpiar) ──
                            string exportarIFC = PocketBaseService.GetPropCI(productMatch, "Exportar_a_IFC_como");
                            string tipoIFC = PocketBaseService.GetPropCI(productMatch, "Tipo_predefinido_de_IFC");
                            string descProducto = PocketBaseService.GetPropCI(productMatch, "ADIF_00_Descripcion_Producto");

                            RevitHelpers.SetParamValue(elem, "Exportar a IFC como", exportarIFC);
                            RevitHelpers.SetParamValue(elem, "Tipo predefinido de IFC", tipoIFC);

                            string ingr_scf = $"{codigo}: {descProducto}";
                            RevitHelpers.SetParamValue(elem, "INGR_SCFclass_FUN", ingr_scf);

                            // ── NUEVOS Parámetros IFC Shared ──
                            RevitHelpers.SetParamValue(elem, "ifcClassificationReference", descProducto);
                            RevitHelpers.SetParamValue(elem, "ifcDescription", "N/A");
                            RevitHelpers.SetParamValue(elem, "ifcElementComposition", "ELEMENT");
                            RevitHelpers.SetParamValue(elem, "ifcExportAs", exportarIFC);

                            // ifcObjectType: extraer parte 3 (o 2 si hay 3) del nombre del tipo
                            string ifcObjectTypeValue = RevitHelpers.ExtractTypeNamePart(nombrTipo);
                            RevitHelpers.SetParamValue(elem, "ifcObjectType", ifcObjectTypeValue);

                            // ifcMaterialAssociation (del parámetro Material del elemento)
                            string materialName = RevitHelpers.GetParamValue(elem, "Material") ?? "";
                            if (!string.IsNullOrEmpty(materialName))
                                RevitHelpers.SetParamValue(elem, "ifcMaterialAssociation", materialName);

                            // ifcName (NombreTipo_ADIF_00_Id_Objeto)
                            if (!string.IsNullOrEmpty(nombrTipo) && !string.IsNullOrEmpty(idObjeto))
                            {
                                string ifcNameValue = nombrTipo + "_" + idObjeto;
                                RevitHelpers.SetParamValue(elem, "ifcName", ifcNameValue);
                            }

                            productsFound++;
                            processedAnything = true;
                        }
                        else
                        {
                            productsMissing++;
                            missingProductCodes.Add(codigo);
                        }

                        // ── PASO 4: BUSCAR EN MASTER_ZONIFICACION (solo si tiene zona) ──
                        if (!string.IsNullOrEmpty(zona))
                        {
                            if (zoneIndex.TryGetValue(zona, out var zoneMatch))
                            {
                                SetIfNotEmpty(elem, "ADIF_02_Km_Inicio",
                                    PocketBaseService.GetPropCI(zoneMatch, "ADIF_02_Km_Inicio"));
                                SetIfNotEmpty(elem, "ADIF_02_Km_Fin",
                                    PocketBaseService.GetPropCI(zoneMatch, "ADIF_02_Km_Fin"));
                                zonesFound++;
                                processedAnything = true;
                            }
                            else
                            {
                                zonesMissing++;
                            }
                        }

                        // ── PASO 5: BUSCAR EN MASTER_ESTADOS (solo si tiene estado) ──
                        if (!string.IsNullOrEmpty(estado))
                        {
                            if (stateIndex.TryGetValue(estado, out var stateMatch))
                            {
                                SetIfNotEmpty(elem, "ADIF_03_Descripcion_Estado",
                                    PocketBaseService.GetPropCI(stateMatch, "ADIF_03_Descripcion_Estado"));
                                statesFound++;
                                processedAnything = true;
                            }
                            else
                            {
                                statesMissing++;
                            }
                        }

                        if (processedAnything) updated++;
                    }

                    tr.Commit();
                }

                string summary = $"✅ Sincronización maestra completada (10 parámetros IFC).\n\n";
                summary += $"Elementos con código producto: {updated}/{modelElements.Count}\n";
                summary += $"Elementos sin código producto: {skipped}\n";
                summary += $"  • Defaults de PB: {objectDefaults.Count} params | {defaultsWritten} escrituras\n";
                if (!string.IsNullOrEmpty(defaultsError))
                    summary += $"  ⚠️ {defaultsError}\n";
                summary += $"\n📊 Búsquedas en maestros:\n";
                summary += $"  • Productos encontrados: {productsFound} | sin match: {productsMissing}\n";
                summary += $"  • Zonas encontradas: {zonesFound} | sin match: {zonesMissing}\n";
                summary += $"  • Estados encontrados: {statesFound} | sin match: {statesMissing}\n";
                summary += "\n";

                if (missingProductCodes.Count > 0 && missingProductCodes.Count <= 10)
                {
                    summary += $"Códigos sin match en master_productos:\n";
                    foreach (var c in missingProductCodes) summary += $"  • {c}\n";
                }
                else if (missingProductCodes.Count > 10)
                {
                    summary += $"⚠️ {missingProductCodes.Count} códigos sin match en master_productos\n";
                }

                summary += $"\nMaestros cargados: {products.Count}p | {zones.Count}z | {states.Count}e";

                XtsCyberDialog.Show("XTS Suite", summary);
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                XtsCyberDialog.Show("XTS Suite - Error", $"❌ Error en Sync Params:\n\n{ex.Message}");
                return Result.Failed;
            }
        }
    }

    // ============================================================
    // 3b. EXPORT TABLE — Tabla de planificación multicategoría
    // ============================================================

    [Transaction(TransactionMode.Manual)]
    public class XTS_CreateSchedule : IExternalCommand
    {
        private const string SCHEDULE_NAME = "XTS — Auditoría BIM Parámetros";

        private static readonly string[] ADIF_PARAMS = new[]
        {
            "ADIF_00_Codigo_Producto",
            "ADIF_02_Zonificacion",
            "ADIF_03_Codigo_Estado",
            "ADIF_03_Fuente_Definicion"
        };

        // Categorías a excluir (mismas que GetAllModelElements)
        private static readonly string[] EXCLUDED_CATEGORIES = new[]
        {
            "Líneas", "Lines", "Bocetos", "Sketch Lines", "Cotas", "Levels", "Grids",
            "Rejillas", "Niveles", "Detail Items", "Reference Lines", "Reference Points"
        };

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            var doc = commandData.Application.ActiveUIDocument.Document;
            var uidoc = commandData.Application.ActiveUIDocument;

            try
            {
                using (var trans = new Transaction(doc, "Crear tabla BIM parámetros"))
                {
                    trans.Start();

                    // 1. Eliminar tabla existente con el mismo nombre para recrearla
                    var existing = new FilteredElementCollector(doc)
                        .OfClass(typeof(ViewSchedule))
                        .Cast<ViewSchedule>()
                        .FirstOrDefault(s => s.Name == SCHEDULE_NAME && !s.IsTemplate);

                    if (existing != null)
                        doc.Delete(existing.Id);

                    // 2. Construir mapa paramName → ElementId para los shared params del modelo
                    var paramDefIds = new Dictionary<string, ElementId>(StringComparer.OrdinalIgnoreCase);
                    var bindings = doc.ParameterBindings;
                    var it = bindings.ForwardIterator();
                    it.Reset();
                    while (it.MoveNext())
                    {
                        if (it.Key is InternalDefinition def)
                            paramDefIds[def.Name] = def.Id;
                    }

                    bool hasAdif = paramDefIds.Keys.Any(k => k.StartsWith("ADIF_"));
                    if (!hasAdif)
                    {
                        trans.RollBack();
                        XtsCyberDialog.Show("XTS Suite",
                            "⚠ No se encontraron parámetros ADIF en el modelo.\nEjecuta primero 'Auto Setup' para configurarlos.");
                        return Result.Succeeded;
                    }

                    // 3. Crear tabla multicategoría (InvalidElementId = todas las categorías)
                    var schedule = ViewSchedule.CreateSchedule(doc, ElementId.InvalidElementId);
                    schedule.Name = SCHEDULE_NAME;

                    var sd = schedule.Definition;
                    sd.IsItemized = true;

                    // 4. Obtener campos schedulables
                    var sf = sd.GetSchedulableFields().ToList();

                    // 5. Añadir campos en orden, guardando la referencia para sorting
                    var addedFields = new List<ScheduleField>();

                    // 5a. Categoría
                    addedFields.Add(TryAddBip(sd, sf, BuiltInParameter.ELEM_CATEGORY_PARAM_MT)
                               ?? TryAddBip(sd, sf, BuiltInParameter.ELEM_CATEGORY_PARAM));

                    // 5b. Familia
                    addedFields.Add(TryAddBip(sd, sf, BuiltInParameter.ELEM_FAMILY_PARAM));

                    // 5c. Tipo
                    addedFields.Add(TryAddBip(sd, sf, BuiltInParameter.ALL_MODEL_TYPE_NAME)
                               ?? TryAddBip(sd, sf, BuiltInParameter.SYMBOL_NAME_PARAM));

                    // 5d. Parámetros ADIF compartidos
                    int adifAdded = 0;
                    foreach (var paramName in ADIF_PARAMS)
                    {
                        if (paramDefIds.TryGetValue(paramName, out var defId))
                        {
                            var schedulable = sf.FirstOrDefault(f => f.ParameterId == defId);
                            if (schedulable != null)
                            {
                                var added = sd.AddField(schedulable);
                                addedFields.Add(added);
                                adifAdded++;
                            }
                        }
                    }

                    // 6. Ordenación: Categoría > Familia > Tipo
                    var validFields = addedFields.Where(f => f != null).ToList();
                    for (int i = 0; i < Math.Min(3, validFields.Count); i++)
                    {
                        try
                        {
                            var sortGroup = new ScheduleSortGroupField(validFields[i].FieldId, ScheduleSortOrder.Ascending);
                            if (i == 0)
                            {
                                sortGroup.ShowHeader = true;
                                sortGroup.ShowFooter = false;
                                sortGroup.ShowBlankLine = false;
                            }
                            sd.AddSortGroupField(sortGroup);
                        }
                        catch { }
                    }

                    // 7. Filtros: excluir categorías no deseadas (Líneas, Bocetos, etc.)
                    // La categoría es el primer campo válido
                    var catField = validFields.FirstOrDefault();
                    if (catField != null)
                    {
                        foreach (var excludedCat in EXCLUDED_CATEGORIES)
                        {
                            try
                            {
                                sd.AddFilter(new ScheduleFilter(catField.FieldId,
                                    ScheduleFilterType.NotEqual, excludedCat));
                            }
                            catch { }
                        }
                    }

                    trans.Commit();

                    // 8. Abrir la tabla en la vista activa
                    try { uidoc.ActiveView = schedule; } catch { }

                    XtsCyberDialog.Show("XTS Suite",
                        $"✅ Tabla de planificación creada.\n\n" +
                        $"📋 '{SCHEDULE_NAME}'\n\n" +
                        $"Parámetros ADIF: {adifAdded}/{ADIF_PARAMS.Length}\n\n" +
                        "La modeladora puede editar las celdas directamente en la tabla.\n" +
                        "Cuando termine, usa 'Auto Params' para sincronizar con PocketBase.");

                    return Result.Succeeded;
                }
            }
            catch (Exception ex)
            {
                message = ex.Message;
                XtsCyberDialog.Show("Error", $"Error al crear la tabla: {ex.Message}");
                return Result.Failed;
            }
        }

        private ScheduleField TryAddBip(ScheduleDefinition sd, List<SchedulableField> fields, BuiltInParameter bip)
        {
            try
            {
                var bipId = new ElementId(bip);
                var f = fields.FirstOrDefault(x => x.ParameterId == bipId);
                if (f != null) return sd.AddField(f);
            }
            catch { }
            return null;
        }
    }

    [Transaction(TransactionMode.ReadOnly)]
    public class XTS_HealthCheck : IExternalCommand
    {
        // Parámetros obligatorios a verificar
        private static readonly string[] RequiredParams = new[]
        {
            "ADIF_00_Codigo_Producto", "ADIF_00_Descripcion", "ADIF_00_Id_Objeto",
            "ADIF_02_Fase_Obra", "ADIF_02_Subfase", "ADIF_05_%Ejecucion"
        };

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            var doc = commandData.Application.ActiveUIDocument.Document;

            try
            {
                var modelElements = RevitHelpers.GetAllModelElements(doc);
                int total = 0;
                int healthy = 0;
                int issues = 0;
                var report = new List<string>();

                foreach (var elem in modelElements)
                {
                    string codigo = RevitHelpers.GetParamValue(elem, "ADIF_00_Codigo_Producto");
                    if (string.IsNullOrEmpty(codigo)) continue;

                    total++;
                    bool isHealthy = true;

                    foreach (string param in RequiredParams)
                    {
                        string val = RevitHelpers.GetParamValue(elem, param);
                        if (string.IsNullOrEmpty(val))
                        {
                            isHealthy = false;
                            if (report.Count < 20)
                                report.Add($"⚠️ [{elem.Id.Value}] Falta: {param}");
                        }
                    }

                    if (isHealthy) healthy++;
                    else issues++;
                }

                string summary = $"✅ Elementos sanos: {healthy}/{total}\n❌ Elementos con problemas: {issues}/{total}";
                if (report.Count > 0)
                    summary += "\n\nPrimeros problemas:\n" + string.Join("\n", report);

                XtsCyberDialog.Show("XTS Health Check", summary);
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                return Result.Failed;
            }
        }
    }

    // ============================================================
    // 3. PANEL: OBJECTS IFC
    // ============================================================

    [Transaction(TransactionMode.Manual)]
    public class XTS_SyncIFC : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            var doc = commandData.Application.ActiveUIDocument.Document;

            try
            {
                // Obtener master_productos (con caché de 10 minutos)
                var masterTask = Task.Run(() => MasterCache.GetMastersAsync());
                if (!masterTask.Wait(30000))
                {
                    XtsCyberDialog.Show("XTS Suite", "❌ Timeout: PocketBase está tardando demasiado. Verifica que esté corriendo en http://localhost:8090");
                    return Result.Failed;
                }

                var products = masterTask.Result.products;

                if (products.Count == 0)
                {
                    XtsCyberDialog.Show("XTS Suite", "❌ No se pudieron obtener productos de PocketBase.");
                    return Result.Succeeded;
                }

                // Crear índice para búsquedas rápidas
                var productIndex = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in products)
                {
                    string key = PocketBaseService.GetPropCI(p, "ADIF_00_Codigo_Producto");
                    if (!string.IsNullOrEmpty(key) && !productIndex.ContainsKey(key))
                        productIndex[key] = p;
                }

                var modelElements = RevitHelpers.GetAllModelElements(doc);
                int updated = 0;
                int skipped = 0;
                int productsFound = 0;
                int productsMissing = 0;
                var missingCodes = new HashSet<string>();

                using (var tr = new Transaction(doc, "XTS Sync IFC"))
                {
                    tr.Start();

                    foreach (var elem in modelElements)
                    {
                        string codigo = RevitHelpers.GetParamValue(elem, "ADIF_00_Codigo_Producto");

                        if (string.IsNullOrEmpty(codigo))
                        {
                            skipped++;
                            continue;
                        }

                        if (!productIndex.TryGetValue(codigo, out var productMatch))
                        {
                            productsMissing++;
                            if (missingCodes.Count < 10) missingCodes.Add(codigo);
                            continue;
                        }

                        productsFound++;
                        bool syncedAnything = false;

                        // ── Obtener valores del master_productos ──
                        string exportarIFC = PocketBaseService.GetPropCI(productMatch, "Exportar_a_IFC_como");
                        string tipoIFC = PocketBaseService.GetPropCI(productMatch, "Tipo_predefinido_de_IFC");
                        string descripcion = PocketBaseService.GetPropCI(productMatch, "ADIF_00_Descripcion_Producto");

                        // ── Obtener datos del elemento ──
                        string idObjeto = RevitHelpers.GetParamValue(elem, "ADIF_00_Id_Objeto");
                        string nombrTipo = "";
                        try
                        {
                            var typeId = elem.GetTypeId();
                            if (typeId != null && typeId != ElementId.InvalidElementId)
                            {
                                var elemType = doc.GetElement(typeId);
                                if (elemType != null) nombrTipo = elemType.Name;
                            }
                        }
                        catch { }

                        // Obtener material del elemento (busca parámetro "Material")
                        string materialName = RevitHelpers.GetParamValue(elem, "Material") ?? "";

                        // ── PARÁMETRO 1: Exportar a IFC como ──
                        if (RevitHelpers.SetParamValue(elem, "Exportar a IFC como", exportarIFC))
                            syncedAnything = true;

                        // ── PARÁMETRO 2: Tipo predefinido de IFC ──
                        if (RevitHelpers.SetParamValue(elem, "Tipo predefinido de IFC", tipoIFC))
                            syncedAnything = true;

                        // ── PARÁMETRO 3: INGR_SCFclass_FUN (Codigo: Descripcion) ──
                        if (!string.IsNullOrEmpty(descripcion))
                        {
                            string scfValue = codigo + ": " + descripcion;
                            if (RevitHelpers.SetParamValue(elem, "INGR_SCFclass_FUN", scfValue))
                                syncedAnything = true;
                        }

                        // ── PARÁMETRO 4: ifcClassificationReference ←← Descripcion_Producto ──
                        if (RevitHelpers.SetParamValue(elem, "ifcClassificationReference", descripcion))
                            syncedAnything = true;

                        // ── PARÁMETRO 5: ifcDescription (siempre "N/A") ──
                        if (RevitHelpers.SetParamValue(elem, "ifcDescription", "N/A"))
                            syncedAnything = true;

                        // ── PARÁMETRO 6: ifcElementComposition (siempre "ELEMENT") ──
                        if (RevitHelpers.SetParamValue(elem, "ifcElementComposition", "ELEMENT"))
                            syncedAnything = true;

                        // ── PARÁMETRO 7: ifcExportAs ←← Exportar_a_IFC_como ──
                        if (RevitHelpers.SetParamValue(elem, "ifcExportAs", exportarIFC))
                            syncedAnything = true;

                        // ── PARÁMETRO 8: ifcMaterialAssociation ←← Material de Revit ──
                        if (!string.IsNullOrEmpty(materialName))
                        {
                            if (RevitHelpers.SetParamValue(elem, "ifcMaterialAssociation", materialName))
                                syncedAnything = true;
                        }

                        // ── PARÁMETRO 9: ifcName (NombreTipo_ADIF_00_Id_Objeto) ──
                        if (!string.IsNullOrEmpty(nombrTipo) && !string.IsNullOrEmpty(idObjeto))
                        {
                            string ifcNameValue = nombrTipo + "_" + idObjeto;
                            if (RevitHelpers.SetParamValue(elem, "ifcName", ifcNameValue))
                                syncedAnything = true;
                        }

                        // ── PARÁMETRO 10: ifcObjectType ←← extraer parte 3 del nombre del tipo ──
                        string ifcObjectTypeValue = RevitHelpers.ExtractTypeNamePart(nombrTipo);
                        if (RevitHelpers.SetParamValue(elem, "ifcObjectType", ifcObjectTypeValue))
                            syncedAnything = true;

                        if (syncedAnything) updated++;
                    }

                    tr.Commit();
                }

                string summary = $"✅ Sincronización IFC completada (10 parámetros).\n\n";
                summary += $"Elementos sincronizados: {updated}/{modelElements.Count}\n";
                summary += $"Elementos sin código: {skipped}\n\n";
                summary += $"Productos encontrados: {productsFound} | sin match: {productsMissing}\n";

                if (missingCodes.Count > 0)
                {
                    summary += $"\nCódigos sin match:\n";
                    foreach (var c in missingCodes) summary += $"  • {c}\n";
                }

                XtsCyberDialog.Show("XTS Suite", summary);
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                return Result.Failed;
            }
        }
    }

    // ============================================================
    // 4. PANEL: TOOLS
    // ============================================================

    [Transaction(TransactionMode.Manual)]
    public class XTS_StampIds : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            var doc = commandData.Application.ActiveUIDocument.Document;

            try
            {
                var modelElements = RevitHelpers.GetAllModelElements(doc);
                int stamped = 0;

                using (var tr = new Transaction(doc, "XTS Stamp IDs"))
                {
                    tr.Start();

                    foreach (var elem in modelElements)
                    {
                        // Escribir ADIF_00_Id_Objeto = ID numérico de Revit (no UniqueId)
                        // Mismo formato que XTS_MasterSync: elem.Id.Value como string
                        if (RevitHelpers.SetParamValue(elem, "ADIF_00_Id_Objeto", elem.Id.Value.ToString()))
                            stamped++;
                    }

                    tr.Commit();
                }

                XtsCyberDialog.Show("XTS Suite",
                    $"✅ Stamp IDs completado.\n\n" +
                    $"Elementos con ID estampado: {stamped}/{modelElements.Count}");
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                return Result.Failed;
            }
        }
    }

    [Transaction(TransactionMode.ReadOnly)]
    public class XTS_SelectByParam : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            var uidoc = commandData.Application.ActiveUIDocument;
            var doc = uidoc.Document;

            try
            {
                var modelElements = RevitHelpers.GetAllModelElements(doc);

                if (modelElements.Count == 0)
                {
                    XtsCyberDialog.Show("XTS Suite", "⚠️ No hay elementos en el modelo.");
                    return Result.Succeeded;
                }

                // ── PASO 1: Agrupar parámetros por prefijo (ADIF, INGR, IFC, Otros) ──
                var paramsByGroup = new Dictionary<string, HashSet<string>>();
                foreach (var elem in modelElements)
                {
                    foreach (Parameter p in elem.Parameters)
                    {
                        string paramName = p.Definition?.Name ?? "Sin nombre";
                        string group = GetParamGroup(paramName);

                        if (!paramsByGroup.ContainsKey(group))
                            paramsByGroup[group] = new HashSet<string>();
                        paramsByGroup[group].Add(paramName);
                    }
                }

                var groupOptions = paramsByGroup.OrderByDescending(kv => kv.Value.Count)
                    .ToDictionary(kv => kv.Key, kv => kv.Value.Count + " params");

                string selectedGroup = XtsSelectionDialog.Show("Paso 1: Seleccionar Grupo de Parámetros", groupOptions);
                if (string.IsNullOrEmpty(selectedGroup)) return Result.Succeeded;

                // ── PASO 2: Seleccionar parámetro del grupo ──
                var paramCounts = new Dictionary<string, int>();
                foreach (var elem in modelElements)
                {
                    foreach (Parameter p in elem.Parameters)
                    {
                        string paramName = p.Definition?.Name ?? "Sin nombre";
                        string group = GetParamGroup(paramName);
                        if (group != selectedGroup) continue;

                        if (!paramCounts.ContainsKey(paramName)) paramCounts[paramName] = 0;
                        paramCounts[paramName]++;
                    }
                }

                var paramOptions = paramCounts.OrderByDescending(kv => kv.Value)
                    .ToDictionary(kv => kv.Key, kv => kv.Value + " elementos");

                string selectedParam = XtsSelectionDialog.Show("Paso 2: Seleccionar Parámetro", paramOptions);
                if (string.IsNullOrEmpty(selectedParam)) return Result.Succeeded;

                // ── PASO 3: Seleccionar valor ──
                var values = new Dictionary<string, int>();
                foreach (var elem in modelElements)
                {
                    var param = elem.LookupParameter(selectedParam);
                    if (param == null) continue;

                    string val = param.AsString() ?? "(vacío)";
                    if (string.IsNullOrEmpty(val)) val = "(vacío)";

                    if (!values.ContainsKey(val)) values[val] = 0;
                    values[val]++;
                }

                var valueOptions = values.OrderByDescending(kv => kv.Value)
                    .ToDictionary(kv => kv.Key, kv => kv.Value + " elementos");

                string selectedValue = XtsSelectionDialog.Show("Paso 3: Seleccionar Valor", valueOptions);
                if (string.IsNullOrEmpty(selectedValue)) return Result.Succeeded;

                // ── RESULTADO: Seleccionar elementos ──
                var elementsToSelect = new List<ElementId>();
                foreach (var elem in modelElements)
                {
                    var param = elem.LookupParameter(selectedParam);
                    if (param == null) continue;

                    string val = param.AsString() ?? "(vacío)";
                    if (string.IsNullOrEmpty(val)) val = "(vacío)";

                    if (val == selectedValue)
                        elementsToSelect.Add(elem.Id);
                }

                if (elementsToSelect.Count > 0)
                {
                    uidoc.Selection.SetElementIds(elementsToSelect);
                    XtsCyberDialog.Show("XTS Suite",
                        $"✅ Selección completada.\n\n" +
                        $"Parámetro: {selectedParam}\n" +
                        $"Valor: {selectedValue}\n\n" +
                        $"Elementos seleccionados: {elementsToSelect.Count}");
                }
                else
                {
                    XtsCyberDialog.Show("XTS Suite", "⚠️ No hay elementos con ese valor.");
                }

                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                return Result.Failed;
            }
        }

        private static string GetParamGroup(string paramName)
        {
            if (paramName.StartsWith("ADIF_")) return "ADIF";
            if (paramName.StartsWith("INGR_")) return "INGR";
            if (paramName.StartsWith("Ifc")) return "IFC";
            return "Otros";
        }
    }

    [Transaction(TransactionMode.Manual)]
    public class XTS_CopyParams : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            var uidoc = commandData.Application.ActiveUIDocument;
            var doc = uidoc.Document;

            try
            {
                var selected = uidoc.Selection.GetElementIds().ToList();
                if (selected.Count < 2)
                {
                    XtsCyberDialog.Show("XTS Suite", "⚠️ Selecciona mínimo 2 elementos (origen + destinos)");
                    return Result.Succeeded;
                }

                var sourceElem = doc.GetElement(selected[0]);
                var destElements = selected.Skip(1).Select(id => doc.GetElement(id)).ToList();

                // Parámetros a copiar (excluir ID de objeto)
                string[] paramsToCopy = new[]
                {
                    "ADIF_00_Codigo_Producto", "ADIF_00_Descripcion",
                    "ADIF_02_Zonificacion", "ADIF_02_Km_Inicio", "ADIF_02_Km_Fin",
                    "ADIF_03_Codigo_Estado", "ADIF_03_Descripcion_Estado",
                    "ADIF_03_Fuente_Definicion",
                    "ADIF_02_Fase_Obra", "ADIF_02_Subfase", "ADIF_05_%Ejecucion",
                    "Exportar a IFC como", "Tipo predefinido de IFC", "INGR_SCFclass_FUN"
                };

                int copied = 0;
                using (var tr = new Transaction(doc, "XTS Copy Params"))
                {
                    tr.Start();
                    foreach (var dest in destElements)
                    {
                        foreach (var paramName in paramsToCopy)
                        {
                            var srcVal = RevitHelpers.GetParamValue(sourceElem, paramName);
                            if (!string.IsNullOrEmpty(srcVal))
                            {
                                RevitHelpers.SetParamValue(dest, paramName, srcVal);
                                copied++;
                            }
                        }
                    }
                    tr.Commit();
                }

                XtsCyberDialog.Show("XTS Suite",
                    $"✅ Copia completada.\n\n" +
                    $"Origen: {sourceElem.Name}\n" +
                    $"Destinos: {destElements.Count}\n" +
                    $"Parámetros copiados: {copied}");
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                XtsCyberDialog.Show("XTS Suite - Error", $"❌ Error en Copy Params:\n\n{ex.Message}");
                return Result.Failed;
            }
        }
    }

    [Transaction(TransactionMode.ReadOnly)]
    public class XTS_SelectDuplicates : IExternalCommand
    {
        private const double TOLERANCE = 0.01; // 1cm

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            var uidoc = commandData.Application.ActiveUIDocument;
            var doc = uidoc.Document;

            try
            {
                var modelElements = RevitHelpers.GetAllModelElements(doc)
                    .Where(IsValidGeometricElement)
                    .ToList();
                var duplicates = new List<ElementId>();
                var processed = new HashSet<int>();

                // Comparar cada elemento con los demás
                for (int i = 0; i < modelElements.Count; i++)
                {
                    if (processed.Contains(i)) continue;

                    var elem1 = modelElements[i];
                    var loc1 = GetElementLocation(elem1);
                    if (loc1 == null) continue;

                    var typeId1 = elem1.GetTypeId().Value;
                    var duplicateGroup = new List<int> { i };

                    // Buscar duplicados de este elemento
                    for (int j = i + 1; j < modelElements.Count; j++)
                    {
                        if (processed.Contains(j)) continue;

                        var elem2 = modelElements[j];
                        var typeId2 = elem2.GetTypeId().Value;

                        // Mismo tipo
                        if (typeId1 != typeId2) continue;

                        var loc2 = GetElementLocation(elem2);
                        if (loc2 == null) continue;

                        // Misma ubicación (con tolerancia)
                        if (AreLocationsEqual(loc1, loc2))
                        {
                            duplicateGroup.Add(j);
                        }
                    }

                    // Si hay duplicados, seleccionar todos excepto el primero
                    if (duplicateGroup.Count > 1)
                    {
                        foreach (var idx in duplicateGroup.Skip(1))
                        {
                            duplicates.Add(modelElements[idx].Id);
                            processed.Add(idx);
                        }
                    }
                }

                if (duplicates.Count > 0)
                {
                    uidoc.Selection.SetElementIds(duplicates);
                    XtsCyberDialog.Show("XTS Suite",
                        $"✅ Duplicados seleccionados.\n\n" +
                        $"Elementos duplicados: {duplicates.Count}");
                }
                else
                {
                    XtsCyberDialog.Show("XTS Suite", "✓ No se encontraron duplicados.");
                }

                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                return Result.Failed;
            }
        }

        private bool IsValidGeometricElement(Element elem)
        {
            if (elem == null || elem.Category == null) return false;

            // SOLO elementos que tengan Location real (muros, puertas, pilares, etc.)
            // Esto excluye automáticamente anotaciones, leyendas, vistas, etc.
            return elem.Location != null && (elem.Location is LocationPoint || elem.Location is LocationCurve);
        }

        private bool HasGeometry(Element elem)
        {
            try
            {
                var geom = elem.get_Geometry(new Options());
                return geom != null;
            }
            catch { }
            return false;
        }

        private XYZ GetElementLocation(Element elem)
        {
            try
            {
                // Intentar LocationPoint
                if (elem.Location is LocationPoint lp)
                    return lp.Point;

                // Intentar LocationCurve
                if (elem.Location is LocationCurve lc)
                    return lc.Curve.GetEndPoint(0);

                // Bounding box
                var geom = elem.get_Geometry(new Options());
                if (geom != null)
                {
                    var bb = geom.GetBoundingBox();
                    if (bb != null)
                        return (bb.Min + bb.Max) / 2.0;
                }
            }
            catch { }
            return null;
        }

        private bool AreLocationsEqual(XYZ loc1, XYZ loc2)
        {
            return Math.Abs(loc1.X - loc2.X) < TOLERANCE &&
                   Math.Abs(loc1.Y - loc2.Y) < TOLERANCE &&
                   Math.Abs(loc1.Z - loc2.Z) < TOLERANCE;
        }
    }

    [Transaction(TransactionMode.Manual)]
    public class XTS_HealthReset : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            var doc = commandData.Application.ActiveUIDocument.Document;

            try
            {
                var modelElements = RevitHelpers.GetAllModelElements(doc);
                int reset = 0;

                using (var tr = new Transaction(doc, "XTS Health Reset"))
                {
                    tr.Start();
                    foreach (var elem in modelElements)
                    {
                        try
                        {
                            var ovr = doc.ActiveView.GetElementOverrides(elem.Id);
                            // Reset to default (clear overrides)
                            var defaultOvr = new OverrideGraphicSettings();
                            doc.ActiveView.SetElementOverrides(elem.Id, defaultOvr);
                            reset++;
                        }
                        catch { }
                    }
                    tr.Commit();
                }

                XtsCyberDialog.Show("XTS Suite",
                    $"✅ Colores restaurados.\n\n" +
                    $"Elementos: {reset}");
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                XtsCyberDialog.Show("XTS Suite - Error", $"❌ Error en Health Reset:\n\n{ex.Message}");
                return Result.Failed;
            }
        }
    }

    [Transaction(TransactionMode.ReadOnly)]
    public class XTS_SelectClean : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            var uidoc = commandData.Application.ActiveUIDocument;
            var doc = uidoc.Document;

            try
            {
                var modelElements = RevitHelpers.GetAllModelElements(doc);
                var cleanElements = new List<ElementId>();

                // Elementos sin Psets ADIF
                foreach (var elem in modelElements)
                {
                    var codigo = RevitHelpers.GetParamValue(elem, "ADIF_00_Codigo_Producto");
                    if (string.IsNullOrEmpty(codigo))
                        cleanElements.Add(elem.Id);
                }

                if (cleanElements.Count > 0)
                {
                    uidoc.Selection.SetElementIds(cleanElements);
                    XtsCyberDialog.Show("XTS Suite",
                        $"✅ Elementos limpios seleccionados.\n\n" +
                        $"Elementos sin ADIF: {cleanElements.Count}");
                }
                else
                {
                    XtsCyberDialog.Show("XTS Suite", "✓ Todos los elementos tienen parámetros ADIF.");
                }

                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                return Result.Failed;
            }
        }
    }

    [Transaction(TransactionMode.ReadOnly)]
    public class XTS_AuditModel : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            var doc = commandData.Application.ActiveUIDocument.Document;

            try
            {
                var modelElements = RevitHelpers.GetAllModelElements(doc);

                // Estadísticas
                int withCode = 0;
                int withoutCode = 0;
                var categories = new Dictionary<string, int>();

                foreach (var elem in modelElements)
                {
                    string codigo = RevitHelpers.GetParamValue(elem, "ADIF_00_Codigo_Producto");
                    if (!string.IsNullOrEmpty(codigo)) withCode++;
                    else withoutCode++;

                    string cat = elem.Category?.Name ?? "Sin categoría";
                    if (!categories.ContainsKey(cat)) categories[cat] = 0;
                    categories[cat]++;
                }

                string top10 = string.Join("\n", categories
                    .OrderByDescending(kv => kv.Value)
                    .Take(10)
                    .Select(kv => $"  • {kv.Key}: {kv.Value}"));

                string report = $"📊 AUDITORÍA DEL MODELO\n\n" +
                    $"Total elementos: {modelElements.Count}\n" +
                    $"Con código ADIF: {withCode}\n" +
                    $"Sin código ADIF: {withoutCode}\n\n" +
                    $"Top 10 Categorías:\n{top10}";

                XtsCyberDialog.Show("XTS Audit", report);
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                return Result.Failed;
            }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public class XTS_AutoSetupParams : IExternalCommand
    {
        // 4 parámetros que NUNCA deben ser borrados si tienen datos
        private static readonly string[] PROTECTED_PARAMS = new[]
        {
            "ADIF_00_Codigo_Producto",
            "ADIF_02_Zonificacion",
            "ADIF_03_Codigo_Estado",
            "ADIF_03_Fuente_Definicion"
        };

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            var doc = commandData.Application.ActiveUIDocument.Document;
            var app = commandData.Application.Application;

            try
            {
                // 1. Obtener configuración de PocketBase
                var pbConfigs = FetchParameterConfig();
                if (pbConfigs == null || pbConfigs.Count == 0)
                {
                    XtsCyberDialog.Show("XTS AutoSetupParams", "Error: No se pudo conectar a PocketBase");
                    return Result.Failed;
                }

                // 2. Construir mapeo de label → ForgeTypeId para BuiltInParameterGroup
                var groupLabelToForgeId = BuildGroupLabelMap();

                // 3. Analizar parámetros
                var analysis = AnalyzeParameters(doc, pbConfigs, groupLabelToForgeId);

                // 4. Aplicar correcciones (cambiar grupo NO afecta valores → solo proteger críticos)
                using (var tx = new Transaction(doc, "XTS AutoSetupParams - Corregir grupos"))
                {
                    tx.Start();
                    foreach (var fix in analysis.GroupMismatch)
                    {
                        // Solo NO tocar los 4 críticos. Los datos se preservan al cambiar grupo.
                        if (fix.isProtected) continue;
                        if (fix.targetForgeId == null) continue;

                        try
                        {
                            var internalDef = fix.definition as InternalDefinition;
                            if (internalDef != null)
                            {
                                internalDef.SetGroupTypeId(fix.targetForgeId);
                                analysis.CorrectedCount++;
                            }
                        }
                        catch (Exception ex)
                        {
                            analysis.ErrorMessages.Add($"{fix.name}: {ex.Message}");
                        }
                    }
                    tx.Commit();
                }

                // 5. Corregir bindings con categorías o tipo incorrectos (excepto protegidos)
                FixIncorrectBindings(doc, app, pbConfigs, analysis, groupLabelToForgeId);

                // 6. Crear parámetros faltantes desde el shared parameter file
                if (analysis.NotFound.Count > 0)
                {
                    CreateMissingParameters(doc, app, pbConfigs, analysis, groupLabelToForgeId);
                }

                // 7. Generar reporte
                string report = GenerateReport(analysis);
                XtsCyberDialog.Show("XTS AutoSetupParams", report);
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                return Result.Failed;
            }
        }

        /// <summary>
        /// Detecta bindings con categorías o tipo (Instance/Type) incorrectos y los corrige
        /// haciendo ReInsert con la configuración correcta de PB.
        /// </summary>
        private void FixIncorrectBindings(Document doc, Autodesk.Revit.ApplicationServices.Application app,
            List<dynamic> pbConfigs, AnalysisResult analysis, Dictionary<string, ForgeTypeId> groupMap)
        {
            // Construir mapa de bindings actuales
            var bindings = doc.ParameterBindings;
            var currentBindings = new Dictionary<string, Definition>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var iterator = bindings.ForwardIterator();
                iterator.Reset();
                while (iterator.MoveNext())
                {
                    var def = iterator.Key as Definition;
                    if (def != null && !currentBindings.ContainsKey(def.Name))
                        currentBindings[def.Name] = def;
                }
            }
            catch { }

            using (var tx = new Transaction(doc, "XTS AutoSetupParams - Corregir bindings"))
            {
                tx.Start();
                foreach (var pbParam in pbConfigs)
                {
                    string paramName = (string)pbParam.ParameterName;
                    bool isProtected = PROTECTED_PARAMS.Contains(paramName);
                    if (!currentBindings.ContainsKey(paramName)) continue;

                    var def = currentBindings[paramName];
                    var currentBinding = bindings.get_Item(def);
                    if (currentBinding == null) continue;

                    string pbTarget    = (string)pbParam.Target ?? "";
                    string pbBinding   = (string)pbParam.Binding ?? "";
                    string pbBuiltInGroup = (string)pbParam.Group ?? "";

                    bool isCurrentlyInstance = currentBinding is InstanceBinding;

                    // Solo considerar cambio de tipo cuando PB lo especifica explícitamente.
                    // Si pbBinding está vacío, mantenemos el tipo actual del modelo.
                    bool pbBindingSpecified = !string.IsNullOrEmpty(pbBinding);
                    bool shouldBeType = string.Equals(pbBinding, "Type", StringComparison.OrdinalIgnoreCase);
                    bool typeNeedsFix = pbBindingSpecified && (isCurrentlyInstance == shouldBeType);

                    // Para el catSet usamos el tipo efectivo: el de PB si está definido,
                    // o el tipo ACTUAL del modelo si PB no especifica (para no añadir/quitar
                    // categorías incompatibles como OST_StairsSupports en TypeBinding).
                    string effectiveBinding = pbBindingSpecified
                        ? pbBinding
                        : (isCurrentlyInstance ? "Instance" : "Type");

                    CategorySet expectedCatSet = BuildCategorySetForTarget(doc, pbTarget, effectiveBinding);
                    if (expectedCatSet == null || expectedCatSet.IsEmpty) continue;

                    // Comparar categorías (set comparison)
                    var currentCatIds = new HashSet<ElementId>();
                    if (currentBinding is InstanceBinding ib)
                        foreach (Category c in ib.Categories) currentCatIds.Add(c.Id);
                    else if (currentBinding is TypeBinding tb)
                        foreach (Category c in tb.Categories) currentCatIds.Add(c.Id);

                    var expectedCatIds = new HashSet<ElementId>();
                    foreach (Category c in expectedCatSet) expectedCatIds.Add(c.Id);

                    bool catsNeedFix = !currentCatIds.SetEquals(expectedCatIds);

                    if (!typeNeedsFix && !catsNeedFix) continue;

                    // PROTEGIDOS: bloquear cambio de tipo y quitar categorías con datos
                    if (isProtected)
                    {
                        if (typeNeedsFix)
                        {
                            // Bloqueo silencioso — el tipo ya es correcto según el modelo
                            continue;
                        }
                        var toRemove = new HashSet<ElementId>(currentCatIds);
                        toRemove.ExceptWith(expectedCatIds);
                        if (toRemove.Count > 0 && HasValuesInCategories(doc, paramName, toRemove))
                        {
                            // Los datos en categorías extra (ej: Soportes) se conservan,
                            // no se muestra como error ya que el dato no se pierde.
                            analysis.SkippedCategories.Add("conservado con datos existentes");
                            continue;
                        }
                    }

                    // ReInsert envuelto en SubTransaction — si falla, el binding original
                    // se restaura automáticamente (no se destruye como ocurría antes).
                    try
                    {
                        using (var sub = new SubTransaction(doc))
                        {
                            sub.Start();
                            Autodesk.Revit.DB.Binding newBinding;
                            // Usar el tipo efectivo (no solo shouldBeType que puede ser false por pbBinding vacío)
                            bool useType = pbBindingSpecified ? shouldBeType : !isCurrentlyInstance;
                            if (useType)
                                newBinding = app.Create.NewTypeBinding(expectedCatSet);
                            else
                                newBinding = app.Create.NewInstanceBinding(expectedCatSet);

                            ForgeTypeId targetForgeId = groupMap.ContainsKey(pbBuiltInGroup) ? groupMap[pbBuiltInGroup] : GroupTypeId.General;

                            bool ok = bindings.ReInsert(def, newBinding, targetForgeId);
                            if (ok)
                            {
                                sub.Commit();
                                analysis.RebindCount++;
                            }
                            else
                            {
                                sub.RollBack();
                                analysis.ErrorMessages.Add($"{paramName}: ReInsert devolvió false");
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        // SubTransaction desechada sin Commit → rollback automático,
                        // el binding original queda intacto.
                        string msg = ex.Message ?? "";
                        if (msg.IndexOf("not allowed", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            msg.IndexOf("no se permite", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            analysis.SkippedCategories.Add("Soportes de escalera");
                        }
                        else
                        {
                            analysis.ErrorMessages.Add($"{paramName} (rebind): {msg}");
                        }
                    }
                }
                tx.Commit();
            }
        }

        /// <summary>
        /// Verifica si un parámetro tiene valor en al menos un elemento de las categorías indicadas.
        /// </summary>
        private bool HasValuesInCategories(Document doc, string paramName, HashSet<ElementId> categoryIds)
        {
            if (categoryIds == null || categoryIds.Count == 0) return false;

            try
            {
                long projInfoCatId = (long)BuiltInCategory.OST_ProjectInformation;
                foreach (var catId in categoryIds)
                {
                    if (catId.Value == projInfoCatId)
                    {
                        // Verificar ProjectInformation (singleton, no FilteredElementCollector)
                        var projInfo = doc.ProjectInformation;
                        if (projInfo != null)
                        {
                            var p = projInfo.LookupParameter(paramName);
                            if (p != null && p.HasValue) return true;
                        }
                        continue;
                    }

                    try
                    {
                        var collector = new FilteredElementCollector(doc)
                            .OfCategoryId(catId)
                            .WhereElementIsNotElementType();

                        foreach (Element elem in collector)
                        {
                            var p = elem.LookupParameter(paramName);
                            if (p != null && p.HasValue) return true;
                        }
                    }
                    catch { }
                }
                return false;
            }
            catch
            {
                // Si falla la verificación, asumir que hay datos (decisión segura)
                return true;
            }
        }

        /// <summary>
        /// Crea los parámetros faltantes desde el shared parameter file cargado en Revit.
        /// </summary>
        private void CreateMissingParameters(Document doc, Autodesk.Revit.ApplicationServices.Application app,
            List<dynamic> pbConfigs, AnalysisResult analysis, Dictionary<string, ForgeTypeId> groupMap)
        {
            DefinitionFile spFile = null;
            try
            {
                spFile = app.OpenSharedParameterFile();
            }
            catch { }

            if (spFile == null)
            {
                analysis.ErrorMessages.Add("No hay archivo de parámetros compartidos cargado en Revit.");
                return;
            }

            // Construir mapa nombre → ExternalDefinition desde el archivo
            var spMap = new Dictionary<string, ExternalDefinition>(StringComparer.OrdinalIgnoreCase);
            foreach (DefinitionGroup g in spFile.Groups)
            {
                foreach (Definition d in g.Definitions)
                {
                    if (d is ExternalDefinition ed && !spMap.ContainsKey(d.Name))
                        spMap[d.Name] = ed;
                }
            }

            using (var tx = new Transaction(doc, "XTS AutoSetupParams - Crear parámetros"))
            {
                tx.Start();
                var notFoundCopy = new List<string>(analysis.NotFound);
                foreach (var paramName in notFoundCopy)
                {
                    var pbParam = pbConfigs.FirstOrDefault(p => string.Equals((string)p.ParameterName, paramName, StringComparison.OrdinalIgnoreCase));
                    if (pbParam == null) continue;

                    if (!spMap.ContainsKey(paramName))
                    {
                        analysis.ErrorMessages.Add($"{paramName}: no existe en el archivo de parámetros compartidos");
                        continue;
                    }

                    try
                    {
                        var extDef = spMap[paramName];
                        string pbTarget = (string)pbParam.Target ?? "";
                        string pbBinding = (string)pbParam.Binding ?? "";
                        string pbBuiltInGroup = (string)pbParam.Group ?? "";

                        bool isProtected = PROTECTED_PARAMS.Contains(paramName);

                        // Si PB no especifica binding, inferimos por convención:
                        // ADIF_00 → TypeBinding, resto → InstanceBinding
                        bool pbBindingSpecified = !string.IsNullOrEmpty(pbBinding);
                        bool useTypeBinding = pbBindingSpecified
                            ? string.Equals(pbBinding, "Type", StringComparison.OrdinalIgnoreCase)
                            : paramName.StartsWith("ADIF_00", StringComparison.OrdinalIgnoreCase);

                        // Pasar el tipo efectivo al builder para excluir categorías incompatibles
                        string effectiveBinding = useTypeBinding ? "Type" : "Instance";
                        CategorySet catSet = BuildCategorySetForTarget(doc, pbTarget, effectiveBinding);

                        if (catSet == null || catSet.IsEmpty)
                        {
                            analysis.ErrorMessages.Add($"{paramName}: target inválido o sin datos ({pbTarget})");
                            continue;
                        }

                        // Crear binding (Instance o Type)
                        Autodesk.Revit.DB.Binding binding;
                        if (useTypeBinding)
                            binding = app.Create.NewTypeBinding(catSet);
                        else
                            binding = app.Create.NewInstanceBinding(catSet);

                        // Insertar binding con BuiltInParameterGroup
                        ForgeTypeId targetForgeId = groupMap.ContainsKey(pbBuiltInGroup) ? groupMap[pbBuiltInGroup] : GroupTypeId.General;

                        bool inserted = doc.ParameterBindings.Insert(extDef, binding, targetForgeId);
                        if (inserted)
                        {
                            analysis.CreatedCount++;
                            analysis.NotFound.Remove(paramName);
                        }
                        else
                        {
                            analysis.ErrorMessages.Add($"{paramName}: Insert() devolvió false");
                        }
                    }
                    catch (Exception ex)
                    {
                        string exMsg = ex.Message ?? "";
                        if (exMsg.IndexOf("not allowed", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            exMsg.IndexOf("no se permite", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            // Alguna categoría del catSet no admite este tipo de binding.
                            // Silenciar — se registra solo como categoría excluida.
                            analysis.SkippedCategories.Add("Soportes de escalera");
                        }
                        else
                        {
                            analysis.ErrorMessages.Add($"{paramName}: {exMsg}");
                        }
                    }
                }
                tx.Commit();
            }
        }

        /// <summary>
        /// Categorías que NUNCA se incluyen en bindings (auxiliares, no son modelo 3D real).
        /// </summary>
        private static readonly HashSet<long> EXCLUDED_BUILTIN_CATS = new HashSet<long>
        {
            (long)BuiltInCategory.OST_ProjectInformation,  // Solo cuando target=ProjectInfo
            (long)BuiltInCategory.OST_Levels,
            (long)BuiltInCategory.OST_HVAC_Zones,
            (long)BuiltInCategory.OST_Sheets,              // Solo cuando target tiene Planos
            (long)BuiltInCategory.OST_Views,               // Solo cuando target tiene Vistas
            (long)BuiltInCategory.OST_Schedules,           // Solo cuando target tiene Tablas
            (long)BuiltInCategory.OST_TitleBlocks,
            (long)BuiltInCategory.OST_AreaSchemes,
            (long)BuiltInCategory.OST_Phases,
            (long)BuiltInCategory.OST_Materials,
            (long)BuiltInCategory.OST_RvtLinks,
            (long)BuiltInCategory.OST_VolumeOfInterest,
            (long)BuiltInCategory.OST_Cameras,
            (long)BuiltInCategory.OST_GuideGrid,
            (long)BuiltInCategory.OST_Grids,
            (long)BuiltInCategory.OST_BuildingPad,
            (long)BuiltInCategory.OST_AssemblyOrigin,
        };

        /// <summary>
        /// Construye un CategorySet según el target de PB. Soporta:
        ///   - "ProjectInfo"
        ///   - "Elements" (solo categorías de modelo 3D realmente usadas)
        ///   - "Planos, Tablas de planificación y Vistas"
        ///   - "ProjectInfo y Planos"
        ///   - Combinaciones
        /// </summary>
        private CategorySet BuildCategorySetForTarget(Document doc, string target, string bindingType = "Instance")
        {
            var catSet = doc.Application.Create.NewCategorySet();
            string t = (target ?? "").ToLowerInvariant();
            bool isTypeBinding = string.Equals(bindingType, "Type", StringComparison.OrdinalIgnoreCase);

            bool wantsProjInfo = t.Contains("projectinfo") || t.Contains("información de proyecto") || t.Contains("informacion de proyecto");
            bool wantsSheets = t.Contains("plano") || t.Contains("sheet");
            bool wantsViews = t.Contains("vista") || t.Contains("view");
            bool wantsSchedules = t.Contains("tabla") || t.Contains("schedule");
            bool wantsElements = t.Contains("element") || t.Contains("objetos") || t == "{objetos}";

            if (wantsProjInfo)
            {
                var c = Category.GetCategory(doc, BuiltInCategory.OST_ProjectInformation);
                if (c != null) catSet.Insert(c);
            }
            if (wantsSheets)
            {
                var c = Category.GetCategory(doc, BuiltInCategory.OST_Sheets);
                if (c != null) catSet.Insert(c);
            }
            if (wantsViews)
            {
                var c = Category.GetCategory(doc, BuiltInCategory.OST_Views);
                if (c != null) catSet.Insert(c);
            }
            if (wantsSchedules)
            {
                var c = Category.GetCategory(doc, BuiltInCategory.OST_Schedules);
                if (c != null) catSet.Insert(c);
            }
            if (wantsElements)
            {
                // Solo categorías de modelo 3D REAL que están USADAS
                var usedCategoryIds = GetUsedModelCategoryIds(doc);
                foreach (var catId in usedCategoryIds)
                {
                    try
                    {
                        var cat = Category.GetCategory(doc, catId);
                        if (IsRealModelCategory(cat))
                            catSet.Insert(cat);
                    }
                    catch { }
                }

                // Forzar subcategorías de escaleras/barandillas que admiten parámetros.
                // OST_StairsSupports SIEMPRE excluido: Revit rechaza TypeBinding completamente
                // y falla con InstanceBinding para tipos numéricos. No hay forma fiable de
                // vincular params compartidos a esta subcategoría.
                var forceInclude = new[]
                {
                    BuiltInCategory.OST_Stairs,
                    BuiltInCategory.OST_StairsRuns,
                    BuiltInCategory.OST_StairsLandings,
                    BuiltInCategory.OST_Railings,
                    BuiltInCategory.OST_StairsRailing,
                };
                foreach (var bic in forceInclude)
                {
                    try
                    {
                        var cat = Category.GetCategory(doc, bic);
                        if (cat != null) catSet.Insert(cat);
                    }
                    catch { }
                }
            }

            return catSet;
        }

        /// <summary>
        /// Determina si una categoría representa elementos de modelo 3D real
        /// (excluye anotaciones, vistas, configuraciones, niveles, etc.)
        /// </summary>
        private bool IsRealModelCategory(Category cat)
        {
            if (cat == null) return false;
            if (!cat.AllowsBoundParameters) return false;
            if (cat.CategoryType != CategoryType.Model) return false;

            // Lista negra explícita (auxiliares que NO son geometría 3D)
            long catIdValue;
            try { catIdValue = cat.Id.Value; }
            catch { return false; }

            if (EXCLUDED_BUILTIN_CATS.Contains(catIdValue)) return false;

            // Excluir categorías cuyo nombre indica que son de configuración/auxiliares
            string name = cat.Name ?? "";
            if (name.StartsWith("<", StringComparison.Ordinal)) return false;
            if (name.IndexOf("Configuración", StringComparison.OrdinalIgnoreCase) >= 0) return false;

            return true;
        }

        /// <summary>
        /// Recolecta los IDs únicos de categorías usadas por elementos en el modelo.
        /// </summary>
        private HashSet<ElementId> GetUsedModelCategoryIds(Document doc)
        {
            var ids = new HashSet<ElementId>();
            try
            {
                var collector = new FilteredElementCollector(doc)
                    .WhereElementIsNotElementType()
                    .WhereElementIsViewIndependent();

                foreach (Element elem in collector)
                {
                    var cat = elem.Category;
                    if (cat != null && cat.Id != ElementId.InvalidElementId)
                        ids.Add(cat.Id);
                }
            }
            catch { }
            return ids;
        }

        /// <summary>
        /// Escanea el modelo para encontrar SOLO las categorías donde hay elementos
        /// que tienen un valor rellenado para el parámetro especificado.
        /// Usada para parámetros protegidos que deben auto-detectar sus categorías.
        /// </summary>
        private HashSet<ElementId> GetCategoriesWithParameterValues(Document doc, string paramName)
        {
            var ids = new HashSet<ElementId>();
            try
            {
                var collector = new FilteredElementCollector(doc)
                    .WhereElementIsNotElementType()
                    .WhereElementIsViewIndependent();

                foreach (Element elem in collector)
                {
                    if (elem.Category == null || elem.Category.Id == ElementId.InvalidElementId)
                        continue;

                    // Usar RevitHelpers para leer el parámetro (busca en ejemplar y tipo)
                    string val = RevitHelpers.GetParamValue(elem, paramName);
                    if (!string.IsNullOrEmpty(val))
                    {
                        ids.Add(elem.Category.Id);
                    }
                }
            }
            catch { }
            return ids;
        }


        /// <summary>
        /// Construye un mapeo de etiqueta legible (en idioma de Revit) → ForgeTypeId
        /// para todos los BuiltInParameterGroup disponibles.
        /// </summary>
        private Dictionary<string, ForgeTypeId> BuildGroupLabelMap()
        {
            var map = new Dictionary<string, ForgeTypeId>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var allGroups = ParameterUtils.GetAllBuiltInGroups();
                foreach (var groupId in allGroups)
                {
                    try
                    {
                        string label = LabelUtils.GetLabelForGroup(groupId);
                        if (!string.IsNullOrEmpty(label) && !map.ContainsKey(label))
                        {
                            map[label] = groupId;
                        }
                    }
                    catch { }
                }
            }
            catch { }
            return map;
        }

        private AnalysisResult AnalyzeParameters(Document doc, List<dynamic> pbConfigs, Dictionary<string, ForgeTypeId> groupMap)
        {
            var result = new AnalysisResult();

            // Pre-cargar el mapa de bindings actuales (paramName -> Definition)
            var currentBindings = new Dictionary<string, Definition>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var bindings = doc.ParameterBindings;
                var iterator = bindings.ForwardIterator();
                iterator.Reset();
                while (iterator.MoveNext())
                {
                    var def = iterator.Key as Definition;
                    if (def == null) continue;
                    if (!currentBindings.ContainsKey(def.Name))
                        currentBindings[def.Name] = def;
                }
            }
            catch { }

            foreach (var pbParam in pbConfigs)
            {
                string paramName = (string)pbParam.ParameterName;
                // Usar el campo "group" (etiqueta legible) para comparar con el grupo del modelo
                string pbBuiltInGroup = (string)pbParam.Group ?? "";
                bool isProtected = PROTECTED_PARAMS.Contains(paramName);
                bool hasData = ParameterHasValues(doc, paramName);

                // Verificar si existe en el modelo
                if (!currentBindings.ContainsKey(paramName))
                {
                    result.NotFound.Add(paramName);
                    continue;
                }

                var def = currentBindings[paramName];
                string currentGroupLabel = GetCurrentGroupLabel(def);

                // Si PB no especifica grupo, aceptar el grupo actual del modelo
                if (string.IsNullOrEmpty(pbBuiltInGroup))
                {
                    result.SynchronizedCount++;
                    continue;
                }

                // Buscar ForgeTypeId esperado en el mapa
                ForgeTypeId targetForgeId = null;
                if (groupMap.ContainsKey(pbBuiltInGroup))
                    targetForgeId = groupMap[pbBuiltInGroup];

                bool groupMatches = string.Equals(currentGroupLabel, pbBuiltInGroup, StringComparison.OrdinalIgnoreCase);

                if (groupMatches)
                {
                    result.SynchronizedCount++;
                }
                else
                {
                    // Grupo incorrecto - registrar para corrección
                    result.GroupMismatch.Add(new
                    {
                        name = paramName,
                        currentGroup = currentGroupLabel,
                        pbGroup = pbBuiltInGroup,
                        hasData,
                        isProtected,
                        definition = def,
                        targetForgeId = targetForgeId
                    });
                }
            }

            result.TotalInPB = pbConfigs.Count;
            result.TotalInModel = doc.ParameterBindings.Size;
            return result;
        }

        /// <summary>
        /// Obtiene la etiqueta del BuiltInParameterGroup actual de una Definition.
        /// </summary>
        private string GetCurrentGroupLabel(Definition def)
        {
            try
            {
                // Revit 2024+: usar GetGroupTypeId()
                ForgeTypeId groupId = def.GetGroupTypeId();
                if (groupId != null)
                {
                    string label = LabelUtils.GetLabelForGroup(groupId);
                    return label ?? "?";
                }
                return "?";
            }
            catch
            {
                return "?";
            }
        }

        private bool ParameterExistsInModel(Document doc, string paramName)
        {
            try
            {
                var bindings = doc.ParameterBindings;
                var iterator = bindings.ForwardIterator();
                iterator.Reset();

                while (iterator.MoveNext())
                {
                    // ⚠ FIX: la Definition está en iterator.Key, NO en iterator.Current
                    var def = iterator.Key as Definition;
                    if (def != null && string.Equals(def.Name, paramName, StringComparison.OrdinalIgnoreCase))
                        return true;
                }

                // Fallback: buscar por LookupParameter en ProjectInformation o elementos
                var projInfo = doc.ProjectInformation;
                if (projInfo != null)
                {
                    var p = projInfo.LookupParameter(paramName);
                    if (p != null) return true;
                }

                // Buscar en algún elemento del modelo
                var collector = new FilteredElementCollector(doc)
                    .WhereElementIsNotElementType()
                    .WhereElementIsViewIndependent();

                foreach (Element elem in collector)
                {
                    var p = elem.LookupParameter(paramName);
                    if (p != null) return true;
                    // Solo verificamos los primeros 50 elementos para no demorar
                    break;
                }

                return false;
            }
            catch { return false; }
        }

        private bool ParameterHasValues(Document doc, string paramName)
        {
            try
            {
                // Buscar en todos los elementos (excepto tipos)
                var collector = new FilteredElementCollector(doc)
                    .WhereElementIsNotElementType()
                    .WhereElementIsViewIndependent();

                foreach (Element elem in collector)
                {
                    var param = elem.LookupParameter(paramName);
                    if (param != null && param.HasValue)
                        return true;
                }

                // Verificar en ProjectInformation
                var projInfo = doc.ProjectInformation;
                if (projInfo != null)
                {
                    var param = projInfo.LookupParameter(paramName);
                    if (param != null && param.HasValue)
                        return true;
                }

                return false;
            }
            catch { return false; }
        }

        private string GenerateReport(AnalysisResult analysis)
        {
            string report = "ANÁLISIS DE PARÁMETROS COMPARTIDOS\n\n";
            report += $"Total en PocketBase: {analysis.TotalInPB}\n";
            report += $"Total en Modelo: {analysis.TotalInModel}\n\n";

            report += "═══════════════════════════════════\n\n";

            report += $"✓ Ya sincronizados: {analysis.SynchronizedCount}\n";
            if (analysis.CorrectedCount > 0)
                report += $"✓ Grupos corregidos: {analysis.CorrectedCount}\n";
            if (analysis.RebindCount > 0)
                report += $"✓ Categorías/tipo corregidos: {analysis.RebindCount}\n";
            if (analysis.CreatedCount > 0)
                report += $"✓ Parámetros creados: {analysis.CreatedCount}\n";

            int totalMismatch = analysis.GroupMismatch.Count;
            int notCorrected = totalMismatch - analysis.CorrectedCount;

            if (notCorrected > 0)
            {
                report += $"\n⚠ NO CORREGIDOS ({notCorrected}):\n";
                int shown = 0;
                foreach (var param in analysis.GroupMismatch)
                {
                    if (shown >= 12) break;
                    // Solo los que no fueron corregidos (protegidos o grupo PB inválido)
                    bool wasCorrected = !param.isProtected && param.targetForgeId != null;
                    if (wasCorrected) continue;

                    string reason = param.isProtected ? "🔒 PROTEGIDO" :
                                   param.targetForgeId == null ? "grupo PB inválido" : "error";
                    report += $"   • {param.name} ({reason})\n";
                    report += $"     {param.currentGroup} → {param.pbGroup}\n";
                    shown++;
                }
                if (notCorrected > 12)
                    report += $"   ... y {notCorrected - 12} más\n";
            }

            if (analysis.NotFound.Count > 0)
            {
                report += $"\n⚠ NO ENCONTRADOS ({analysis.NotFound.Count}):\n";
                foreach (var paramName in analysis.NotFound.Take(8))
                {
                    report += $"   • {paramName}\n";
                }
                if (analysis.NotFound.Count > 8)
                    report += $"   ... y {analysis.NotFound.Count - 8} más\n";
            }

            if (analysis.SkippedCategories.Count > 0)
            {
                report += $"\nℹ Categorías excluidas (límite Revit):\n";
                foreach (var cat in analysis.SkippedCategories)
                    report += $"   • {cat}: no admite parámetros compartidos\n";
            }

            if (analysis.ErrorMessages.Count > 0)
            {
                report += $"\n✗ Errores ({analysis.ErrorMessages.Count}):\n";
                foreach (var err in analysis.ErrorMessages.Take(5))
                    report += $"   • {err}\n";
            }

            report += "\n═══════════════════════════════════\n\n";

            if (analysis.NotFound.Count == 0 && totalMismatch == 0)
            {
                report += "✓ LISTO: Todos los parámetros están\n" +
                         "configurados correctamente.";
            }
            else if (analysis.CorrectedCount > 0)
            {
                report += $"✓ {analysis.CorrectedCount} parámetros corregidos.\n";
                if (notCorrected > 0)
                    report += $"⚠ {notCorrected} no se pudieron corregir\n   (revisar lista arriba).";
            }
            else
            {
                report += $"⚠ Encontradas diferencias pero ninguna\n   se pudo corregir automáticamente.";
            }

            return report;
        }

        private List<dynamic> FetchParameterConfig()
        {
            try
            {
                using (var client = new System.Net.Http.HttpClient())
                {
                    client.Timeout = System.TimeSpan.FromSeconds(10);
                    var url = "http://127.0.0.1:8090/api/collections/revit_shared_parameters/records?perPage=500";

                    var resp = client.GetAsync(url).Result;
                    if (!resp.IsSuccessStatusCode)
                        return null;

                    var json = resp.Content.ReadAsStringAsync().Result;
                    using (var doc = JsonDocument.Parse(json))
                    {
                        var configs = new List<dynamic>();
                        if (doc.RootElement.TryGetProperty("items", out var items))
                        {
                            foreach (var item in items.EnumerateArray())
                            {
                                string paramName = "";
                                if (item.TryGetProperty("parameter_name", out var pn))
                                    paramName = pn.GetString() ?? "";

                                configs.Add(new
                                {
                                    ParameterName = paramName,
                                    Group = GetJsonString(item, "group"),
                                    DataType = GetJsonString(item, "datatype"),
                                    Target = GetJsonString(item, "target"),
                                    Binding = GetJsonString(item, "binding"),
                                    BuiltInGroup = GetJsonString(item, "builtin_parameter_group")
                                });
                            }
                        }
                        return configs.Count > 0 ? configs : null;
                    }
                }
            }
            catch (Exception ex)
            {
                return null;
            }
        }

        private string GetJsonString(JsonElement elem, string propName)
        {
            if (elem.TryGetProperty(propName, out var prop))
                return prop.GetString() ?? "";
            return "";
        }

        private class AnalysisResult
        {
            public int TotalInPB { get; set; }
            public int TotalInModel { get; set; }
            public int SynchronizedCount { get; set; }
            public int CorrectedCount { get; set; }
            public int CreatedCount { get; set; }
            public int RebindCount { get; set; }
            public List<string> NotFound { get; set; } = new List<string>();
            public List<dynamic> Protected { get; set; } = new List<dynamic>();
            public List<dynamic> WithData { get; set; } = new List<dynamic>();
            public List<dynamic> GroupMismatch { get; set; } = new List<dynamic>();
            public List<string> ErrorMessages { get; set; } = new List<string>();
            /// <summary>Categorías omitidas por limitación de Revit (no muestran como error).</summary>
            public HashSet<string> SkippedCategories { get; set; } = new HashSet<string>();
        }
    }

    [Transaction(TransactionMode.ReadOnly)]
    public class XTS_Info : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            XtsCyberDialog.Show("XTS Suite",
                $"XTS Revit Suite v{App.Version}\n\n" +
                "Herramienta de gestión BIM para proyectos ferroviarios ADIF.\n\n" +
                "Conectado a: PocketBase (localhost:8090)");
            return Result.Succeeded;
        }
    }

    // ============================================================
    // ASSIGN MATERIAL — Asigna material a elementos seleccionados
    // ============================================================

    [Transaction(TransactionMode.Manual)]
    public class XTS_AssignMaterial : IExternalCommand
    {
        // Categorías MEP cuyo material viene del tipo/segmento
        private static readonly HashSet<BuiltInCategory> MEP_CATEGORIES = new HashSet<BuiltInCategory>
        {
            BuiltInCategory.OST_PipeCurves,
            BuiltInCategory.OST_DuctCurves,
            BuiltInCategory.OST_Conduit,
            BuiltInCategory.OST_CableTray,
            BuiltInCategory.OST_FlexPipeCurves,
            BuiltInCategory.OST_FlexDuctCurves
        };

        // Parámetro compartido que creamos para almacenar material en elementos MEP
        private const string XTS_MAT_PARAM_NAME = "Material";
        private const string XTS_MAT_GUID_STR   = "a2c8f9d0-4321-4567-8901-abcdef012345";
        private static readonly Guid XTS_MAT_GUID = new Guid(XTS_MAT_GUID_STR);

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            var uidoc = commandData.Application.ActiveUIDocument;
            var doc = uidoc.Document;

            // 1. Verificar selección
            var selectedIds = uidoc.Selection.GetElementIds().ToList();
            if (selectedIds.Count == 0)
            {
                XtsCyberDialog.Show("XTS Suite",
                    "⚠ Selecciona primero los elementos a los que quieres asignar el material.");
                return Result.Succeeded;
            }

            // 2. Separar elementos MEP (tubería, conducto…) de los demás
            var mepElements  = new List<Element>();
            var otherElements = new List<Element>();
            foreach (var id in selectedIds)
            {
                var elem = doc.GetElement(id);
                if (elem?.Category == null) continue;
                if (MEP_CATEGORIES.Contains(elem.Category.BuiltInCategory))
                    mepElements.Add(elem);
                else
                    otherElements.Add(elem);
            }

            // 3. Obtener materiales del modelo
            var materials = new FilteredElementCollector(doc)
                .OfClass(typeof(Material))
                .Cast<Material>()
                .OrderBy(m => m.Name)
                .ToList();

            if (materials.Count == 0)
            {
                XtsCyberDialog.Show("XTS Suite", "⚠ No se encontraron materiales en el modelo.");
                return Result.Succeeded;
            }

            // 4. Mostrar picker de material
            Material chosenMaterial = ShowMaterialPicker(materials, doc);
            if (chosenMaterial == null) return Result.Cancelled;

            // 4b. Si hay MEP, asegurar que el parámetro XTS_Material existe en el proyecto
            // (Se hace en transacción propia ANTES de la principal)
            if (mepElements.Count > 0)
                EnsureXtsMaterialParam(doc);

            int applied = 0, skipped = 0;
            var skippedNames = new List<string>();

            using (var trans = new Transaction(doc, "Asignar material"))
            {
                trans.Start();

                // 5a. Elementos NO-MEP: asignar parámetro material directamente
                foreach (var elem in otherElements)
                {
                    bool ok = TrySetMaterial(doc, elem, chosenMaterial.Id);
                    if (ok) applied++;
                    else { skipped++; skippedNames.Add($"{elem.Category?.Name ?? "?"} — {elem.Name}"); }
                }

                // 5b. Elementos MEP: escribir en parámetro XTS_Material (instancia)
                foreach (var elem in mepElements)
                {
                    try
                    {
                        if (doc.IsWorkshared)
                        {
                            var cs = WorksharingUtils.GetCheckoutStatus(doc, elem.Id);
                            if (cs != CheckoutStatus.OwnedByCurrentUser)
                                WorksharingUtils.CheckoutElements(doc, new System.Collections.Generic.HashSet<ElementId> { elem.Id });
                            if (WorksharingUtils.GetCheckoutStatus(doc, elem.Id) != CheckoutStatus.OwnedByCurrentUser)
                            { skipped++; skippedNames.Add($"No se pudo obtener propiedad: {elem.Category?.Name} id={elem.Id}"); continue; }
                        }
                        var p = GetXtsMaterialParam(elem);
                        if (p != null && !p.IsReadOnly && p.Set(chosenMaterial.Id))
                            applied++;
                        else
                        { skipped++; skippedNames.Add($"{elem.Category?.Name ?? "?"} id={elem.Id} — sin parámetro XTS_Material"); }
                    }
                    catch (Exception ex)
                    { skipped++; skippedNames.Add($"{elem.Category?.Name ?? "?"}: {ex.Message}"); }
                }

                trans.Commit();
            }

            // 6. Resultado
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"Material: {chosenMaterial.Name}");
            sb.AppendLine();
            sb.AppendLine($"✓ Aplicado: {applied} elementos");
            if (skipped > 0)
            {
                sb.AppendLine($"⚠ Sin cambio: {skipped} elementos");
                foreach (var n in skippedNames.Take(8))
                    sb.AppendLine($"  • {n}");
                if (skippedNames.Count > 8)
                    sb.AppendLine($"  ... y {skippedNames.Count - 8} más");
            }
            XtsCyberDialog.Show("Asignar Material", sb.ToString());
            return Result.Succeeded;
        }

        // Devuelve el parámetro XTS_Material del elemento (busca por GUID para evitar confusión con el sistema)
        private Parameter GetXtsMaterialParam(Element elem)
        {
            foreach (Parameter p in elem.Parameters)
            {
                if (p.Definition is ExternalDefinition ed && ed.GUID == XTS_MAT_GUID)
                    return p;
            }
            return null;
        }

        // Comprueba si XTS_Material ya está vinculado en este proyecto
        private bool IsXtsMaterialParamBound(Document doc)
        {
            var iter = doc.ParameterBindings.ForwardIterator();
            while (iter.MoveNext())
            {
                if (iter.Key is ExternalDefinition ed && ed.GUID == XTS_MAT_GUID)
                    return true;
            }
            return false;
        }

        // Crea el parámetro compartido XTS_Material y lo vincula a todas las categorías MEP
        private void EnsureXtsMaterialParam(Document doc)
        {
            if (IsXtsMaterialParamBound(doc)) return;

            string tempFile = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "xts_rvt_shared_params.txt");
            WriteXtsSharedParamFile(tempFile);

            var app = doc.Application;
            string originalFile = app.SharedParametersFilename;
            app.SharedParametersFilename = tempFile;

            try
            {
                var spFile = app.OpenSharedParameterFile();
                if (spFile == null) return;

                var group = spFile.Groups.get_Item("XTS_Materials") ?? spFile.Groups.Create("XTS_Materials");

                ExternalDefinition extDef = group.Definitions.get_Item(XTS_MAT_PARAM_NAME) as ExternalDefinition;
                if (extDef == null)
                {
                    var opts = new ExternalDefinitionCreationOptions(XTS_MAT_PARAM_NAME, SpecTypeId.Reference.Material)
                    {
                        GUID = XTS_MAT_GUID,
                        Description = "Material asignado por XTS Suite",
                        UserModifiable = true
                    };
                    extDef = group.Definitions.Create(opts) as ExternalDefinition;
                }
                if (extDef == null) return;

                var catSet = new CategorySet();
                foreach (BuiltInCategory bic in MEP_CATEGORIES)
                {
                    var cat = Category.GetCategory(doc, bic);
                    if (cat != null) catSet.Insert(cat);
                }

                var binding = new InstanceBinding(catSet);

                using (var tx = new Transaction(doc, "Crear parámetro XTS_Material"))
                {
                    tx.Start();
                    doc.ParameterBindings.Insert(extDef, binding, GroupTypeId.General);
                    tx.Commit();
                }
            }
            finally
            {
                app.SharedParametersFilename = originalFile ?? "";
            }
        }

        // Genera el archivo de parámetros compartidos mínimo para Material
        private void WriteXtsSharedParamFile(string path)
        {
            // Siempre reescribir para reflejar el nombre actual del parámetro

            var sb = new System.Text.StringBuilder();
            sb.AppendLine("# This is a Revit shared parameter file.");
            sb.AppendLine("# Do not edit manually.");
            sb.AppendLine("*META\tVERSION\tMINVERSION");
            sb.AppendLine("META\t2\t1");
            sb.AppendLine("*GROUP\tID\tNAME");
            sb.AppendLine("GROUP\t1\tXTS_Materials");
            sb.AppendLine("*PARAM\tGUID\tNAME\tDATATYPE\tDATACATEGORY\tGROUP\tVISIBLE\tDESCRIPTION\tUSERMODIFIABLE\tHIDEWHENNOVALUE");
            sb.AppendLine($"PARAM\t{XTS_MAT_GUID_STR}\t{XTS_MAT_PARAM_NAME}\tMATERIAL\t\t1\t1\tMaterial asignado por XTS Suite\t1\t0");
            System.IO.File.WriteAllText(path, sb.ToString(), System.Text.Encoding.UTF8);
        }

        /// <summary>
        /// Intenta escribir el material en el elemento. Prueba instancia primero, luego tipo.
        /// </summary>
        private bool TrySetMaterial(Document doc, Element elem, ElementId materialId)
        {
            // Worksharing: intentar hacer checkout del elemento antes de modificarlo
            if (doc.IsWorkshared)
            {
                try
                {
                    var checkoutStatus = WorksharingUtils.GetCheckoutStatus(doc, elem.Id);
                    if (checkoutStatus != CheckoutStatus.OwnedByCurrentUser)
                    {
                        var toCheckout = new System.Collections.Generic.HashSet<ElementId> { elem.Id };
                        WorksharingUtils.CheckoutElements(doc, toCheckout);
                        // Si sigue sin ser nuestro, no podemos editarlo
                        var statusAfter = WorksharingUtils.GetCheckoutStatus(doc, elem.Id);
                        if (statusAfter != CheckoutStatus.OwnedByCurrentUser)
                            return false;
                    }
                }
                catch { return false; }
            }

            // Construir candidatos en orden de prioridad (solo write + ElementId)
            bool TryWrite(Parameter c)
            {
                if (c == null || c.IsReadOnly || c.StorageType != StorageType.ElementId) return false;
                try
                {
                    c.Set(materialId);
                    // Verificar que el valor realmente cambió (no éxito silencioso)
                    return c.AsElementId() == materialId;
                }
                catch { return false; }
            }

            // 1. Parámetro de instancia llamado "Material"
            if (TryWrite(elem.LookupParameter("Material"))) return true;

            // 2. BuiltInParameter.MATERIAL_ID_PARAM de instancia
            if (TryWrite(elem.get_Parameter(BuiltInParameter.MATERIAL_ID_PARAM))) return true;

            // 3. Cualquier parámetro de instancia con "mater" en el nombre cuyo valor
            //    sea InvalidElementId o un Material (= "Por categoría" o material asignado)
            foreach (Parameter pr in elem.Parameters)
            {
                if (pr.IsReadOnly || pr.StorageType != StorageType.ElementId) continue;
                string pname = pr.Definition?.Name?.ToLower() ?? "";
                if (!pname.Contains("mater")) continue;
                var val = pr.AsElementId();
                bool isMaterialSlot = val == ElementId.InvalidElementId || doc.GetElement(val) is Material;
                if (isMaterialSlot && TryWrite(pr)) return true;
            }

            // 4. Último recurso: tipo del elemento
            var typeId = elem.GetTypeId();
            if (typeId != null && typeId != ElementId.InvalidElementId)
            {
                var elemType = doc.GetElement(typeId);
                if (elemType != null)
                {
                    if (TryWrite(elemType.LookupParameter("Material"))) return true;
                    if (TryWrite(elemType.get_Parameter(BuiltInParameter.MATERIAL_ID_PARAM))) return true;
                }
            }

            return false;
        }

        private Material ShowMaterialPicker(List<Material> materials, Document doc)
        {
            using (var form = new System.Windows.Forms.Form())
            {
                var dark      = System.Drawing.Color.FromArgb(28, 35, 44);
                var darkPanel = System.Drawing.Color.FromArgb(38, 50, 56);
                var accent    = System.Drawing.Color.FromArgb(0, 188, 212);
                var textColor = System.Drawing.Color.FromArgb(220, 220, 220);
                var subtle    = System.Drawing.Color.FromArgb(100, 120, 130);

                form.Text = "XTS — Asignar Material";
                form.Width = 420; form.Height = 520;
                form.StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen;
                form.BackColor = dark;
                form.ForeColor = textColor;
                form.Font = new System.Drawing.Font("Segoe UI", 9.5f);
                form.FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedDialog;
                form.MaximizeBox = false; form.MinimizeBox = false;

                // Título
                var lblTitle = new System.Windows.Forms.Label
                {
                    Text = "Seleccionar material",
                    Left = 14, Top = 14, Width = 370, Height = 22,
                    Font = new System.Drawing.Font("Segoe UI", 11f, System.Drawing.FontStyle.Bold),
                    ForeColor = accent
                };

                // Contador
                var lblCount = new System.Windows.Forms.Label
                {
                    Text = $"{materials.Count} materiales en el modelo",
                    Left = 14, Top = 38, Width = 370, Height = 18,
                    Font = new System.Drawing.Font("Segoe UI", 8.5f),
                    ForeColor = subtle
                };

                // Buscador
                var txtSearch = new System.Windows.Forms.TextBox
                {
                    Left = 14, Top = 64, Width = 374, Height = 26,
                    BackColor = darkPanel, ForeColor = textColor,
                    BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle
                };

                // Lista
                var listBox = new System.Windows.Forms.ListBox
                {
                    Left = 14, Top = 98, Width = 374, Height = 340,
                    BackColor = darkPanel, ForeColor = textColor,
                    BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle,
                    Font = new System.Drawing.Font("Segoe UI", 9.5f),
                    ScrollAlwaysVisible = true
                };

                void RefreshList(string query)
                {
                    listBox.Items.Clear();
                    foreach (var m in materials)
                        if (string.IsNullOrEmpty(query) || m.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                            listBox.Items.Add(m.Name);
                    if (listBox.Items.Count > 0) listBox.SelectedIndex = 0;
                }
                RefreshList("");

                txtSearch.TextChanged += (s, e) => RefreshList(txtSearch.Text);

                // Botones
                var btnOK = new System.Windows.Forms.Button
                {
                    Text = "Asignar", Left = 212, Top = 446, Width = 82, Height = 30,
                    BackColor = accent, ForeColor = System.Drawing.Color.Black,
                    FlatStyle = System.Windows.Forms.FlatStyle.Flat,
                    Font = new System.Drawing.Font("Segoe UI", 9f, System.Drawing.FontStyle.Bold),
                    DialogResult = System.Windows.Forms.DialogResult.OK
                };
                btnOK.FlatAppearance.BorderSize = 0;

                var btnCancel = new System.Windows.Forms.Button
                {
                    Text = "Cancelar", Left = 306, Top = 446, Width = 82, Height = 30,
                    BackColor = darkPanel, ForeColor = textColor,
                    FlatStyle = System.Windows.Forms.FlatStyle.Flat,
                    DialogResult = System.Windows.Forms.DialogResult.Cancel
                };
                btnCancel.FlatAppearance.BorderSize = 0;

                listBox.DoubleClick += (s, e) => { form.DialogResult = System.Windows.Forms.DialogResult.OK; form.Close(); };

                form.Controls.AddRange(new System.Windows.Forms.Control[]
                    { lblTitle, lblCount, txtSearch, listBox, btnOK, btnCancel });
                form.AcceptButton = btnOK;
                form.CancelButton = btnCancel;

                if (form.ShowDialog() != System.Windows.Forms.DialogResult.OK) return null;
                if (listBox.SelectedItem == null) return null;

                string chosen = listBox.SelectedItem.ToString();
                return materials.FirstOrDefault(m => m.Name == chosen);
            }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public class XTS_CleanMaterials : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            Document doc = commandData.Application.ActiveUIDocument.Document;

            // Obtener todos los materiales del documento
            var allMaterials = new FilteredElementCollector(doc)
                .OfClass(typeof(Material))
                .Cast<Material>()
                .ToList();

            // Obtener los materiales que están realmente asignados a elementos del modelo
            var usedMaterialIds = new HashSet<ElementId>();
            var collector = new FilteredElementCollector(doc)
                .WhereElementIsNotElementType()
                .WhereElementIsViewIndependent();

            foreach (Element elem in collector)
            {
                // Método 1: GetMaterialIds() para elementos que lo soporten
                try
                {
                    var materialIds = elem.GetMaterialIds(false);
                    if (materialIds != null)
                    {
                        foreach (ElementId matId in materialIds)
                        {
                            if (matId != ElementId.InvalidElementId)
                            {
                                usedMaterialIds.Add(matId);
                            }
                        }
                    }
                }
                catch { }

                // Método 2: Parámetro de material por familia/elemento
                try
                {
                    var matParam = elem.LookupParameter("Material");
                    if (matParam == null)
                        matParam = elem.get_Parameter(BuiltInParameter.MATERIAL_ID_PARAM);

                    if (matParam != null && matParam.HasValue)
                    {
                        ElementId matId = matParam.AsElementId();
                        if (matId != ElementId.InvalidElementId)
                        {
                            usedMaterialIds.Add(matId);
                        }
                    }
                }
                catch { }
            }

            // Identificar materiales a eliminar
            var toDelete = new List<Material>();
            int preservedMatCount = 0;

            foreach (var mat in allMaterials)
            {
                // Nunca eliminar "Default"
                if (mat.Name == "Default" || mat.Name == "<Not Set>")
                {
                    preservedMatCount++;
                    continue;
                }

                // Si está siendo usado, conservar
                if (usedMaterialIds.Contains(mat.Id))
                {
                    preservedMatCount++;
                    continue;
                }

                // Si comienza con MAT_ pero NO está siendo usado, marcar para eliminar
                // Si NO comienza con MAT_, marcar para eliminar
                toDelete.Add(mat);
            }

            // Realizar la eliminación en una transacción
            int deletedCount = 0;
            if (toDelete.Count > 0)
            {
                using (var tx = new Transaction(doc, "XTS Clean Materials"))
                {
                    tx.Start();
                    foreach (var mat in toDelete)
                    {
                        try
                        {
                            doc.Delete(mat.Id);
                            deletedCount++;
                        }
                        catch { }
                    }
                    tx.Commit();
                }
            }

            // Mostrar resultado
            XtsCyberDialog.Show("Clean Materials",
                $"Materiales eliminados: {deletedCount}\n" +
                $"Materiales conservados: {preservedMatCount}\n\n" +
                $"Se conservan solo los materiales usados en elementos del modelo.");

            return Result.Succeeded;
        }
    }

    // ============================================================
    // EXPORT IFC
    // ============================================================

    [Transaction(TransactionMode.Manual)]
    public class XTS_ExportIFC : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            try
            {
                UIApplication uiApp = commandData.Application;

                // Intentar diferentes IDs de comando posibles
                string[] possibleIds = new[]
                {
                    "ID_FILE_EXPORT_IFC",
                    "ID_EXPORT_IFC",
                    "ID_FILE_EXPORT",
                    "ID_EXPORT"
                };

                foreach (var cmdStr in possibleIds)
                {
                    var cmdId = RevitCommandId.LookupCommandId(cmdStr);
                    if (cmdId != null)
                    {
                        uiApp.PostCommand(cmdId);
                        return Result.Succeeded;
                    }
                }

                XtsCyberDialog.Show("Export IFC", "No se pudo abrir el diálogo de exportación IFC. Usa File > Export > IFC manualmente.");
                return Result.Failed;
            }
            catch (Exception ex)
            {
                XtsCyberDialog.Show("Export IFC Error", ex.Message);
                return Result.Failed;
            }
        }
    }
}

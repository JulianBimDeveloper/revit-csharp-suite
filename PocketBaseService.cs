using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace XTS_Revit_Suite
{
    public static class PocketBaseService
    {
        private static readonly HttpClient _client = new HttpClient();
        private const string BASE_URL = "http://localhost:8090/api/collections";

        /// <summary>
        /// Obtiene registros de una colección con filtro opcional.
        /// </summary>
        public static async Task<List<JsonElement>> GetRecordsAsync(string collection, string filter = "")
        {
            try
            {
                string url = $"{BASE_URL}/{collection}/records?perPage=500";
                if (!string.IsNullOrEmpty(filter))
                    url += $"&filter=({Uri.EscapeDataString(filter)})";

                var response = await _client.GetAsync(url).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                var json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                var doc = JsonDocument.Parse(json);
                return doc.RootElement.GetProperty("items").EnumerateArray().ToList();
            }
            catch { return new List<JsonElement>(); }
        }

        /// <summary>
        /// Obtiene TODOS los registros (paginación automática).
        /// </summary>
        public static async Task<List<JsonElement>> GetAllRecordsAsync(string collection, string filter = "")
        {
            var all = new List<JsonElement>();
            int page = 1;
            int totalPages = 1;

            try
            {
                while (page <= totalPages)
                {
                    string url = $"{BASE_URL}/{collection}/records?perPage=500&page={page}";
                    if (!string.IsNullOrEmpty(filter))
                        url += $"&filter=({Uri.EscapeDataString(filter)})";

                    var response = await _client.GetAsync(url).ConfigureAwait(false);
                    response.EnsureSuccessStatusCode();
                    var json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    var doc = JsonDocument.Parse(json);
                    var root = doc.RootElement;

                    totalPages = root.GetProperty("totalPages").GetInt32();
                    all.AddRange(root.GetProperty("items").EnumerateArray());
                    page++;
                }
            }
            catch { }
            return all;
        }

        /// <summary>
        /// Upsert: Busca un registro existente por filtro. Si existe lo actualiza, si no lo crea.
        /// </summary>
        public static async Task<bool> UpsertAsync(string collection, string filterField, string filterValue, Dictionary<string, object> data)
        {
            try
            {
                // 1. Buscar si existe
                string filter = $"{filterField}='{Uri.EscapeDataString(filterValue)}'";
                var existing = await GetRecordsAsync(collection, filter).ConfigureAwait(false);

                string jsonBody = JsonSerializer.Serialize(data);
                var content = new StringContent(jsonBody, Encoding.UTF8, "application/json");

                if (existing.Count > 0)
                {
                    // UPDATE
                    string id = existing[0].GetProperty("id").GetString() ?? "";
                    var response = await _client.PatchAsync($"{BASE_URL}/{collection}/records/{id}", content).ConfigureAwait(false);
                    return response.IsSuccessStatusCode;
                }
                else
                {
                    // CREATE
                    var response = await _client.PostAsync($"{BASE_URL}/{collection}/records", content).ConfigureAwait(false);
                    return response.IsSuccessStatusCode;
                }
            }
            catch { return false; }
        }

        /// <summary>
        /// Helper: obtiene propiedad case-insensitive de un JsonElement.
        /// </summary>
        public static string GetPropCI(JsonElement item, string key)
        {
            foreach (var prop in item.EnumerateObject())
                if (string.Equals(prop.Name, key, StringComparison.OrdinalIgnoreCase))
                    return prop.Value.GetString()?.Trim() ?? "";
            return "";
        }
    }
}

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;

namespace XTS_Revit_Suite
{
    public static class MasterCache
    {
        private static List<JsonElement> _cachedProducts;
        private static List<JsonElement> _cachedZones;
        private static List<JsonElement> _cachedStates;
        private static DateTime _lastCacheTime = DateTime.MinValue;
        private const int CACHE_DURATION_MINUTES = 10;

        public static async Task<(List<JsonElement> products, List<JsonElement> zones, List<JsonElement> states)> GetMastersAsync(bool forceRefresh = false)
        {
            // Si el caché es válido y no forzamos refresh, devolvemos lo cacheado
            if (!forceRefresh && _cachedProducts != null && DateTime.Now.Subtract(_lastCacheTime).TotalMinutes < CACHE_DURATION_MINUTES)
            {
                return (_cachedProducts, _cachedZones, _cachedStates);
            }

            // Si no, descargamos de PocketBase
            var taskProducts = PocketBaseService.GetAllRecordsAsync("master_productos");
            var taskZones = PocketBaseService.GetAllRecordsAsync("master_zonificacion");
            var taskStates = PocketBaseService.GetAllRecordsAsync("master_estados");

            await Task.WhenAll(taskProducts, taskZones, taskStates).ConfigureAwait(false);

            _cachedProducts = taskProducts.Result;
            _cachedZones = taskZones.Result;
            _cachedStates = taskStates.Result;
            _lastCacheTime = DateTime.Now;

            return (_cachedProducts, _cachedZones, _cachedStates);
        }

        public static void ClearCache()
        {
            _cachedProducts = null;
            _cachedZones = null;
            _cachedStates = null;
            _lastCacheTime = DateTime.MinValue;
        }

        public static bool IsCacheValid => _cachedProducts != null && DateTime.Now.Subtract(_lastCacheTime).TotalMinutes < CACHE_DURATION_MINUTES;
    }
}

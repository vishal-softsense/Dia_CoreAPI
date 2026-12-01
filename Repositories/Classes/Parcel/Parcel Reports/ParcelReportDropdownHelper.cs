using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Dia_CoreAPI.DataAccess;

namespace Dia_CoreAPI.Repositories.Classes.Parcel.Parcel_Reports
{
    /// <summary>
    /// Merges Category and ProductType options from GetAllMasterDataForItemMaster into report dropdown results.
    /// </summary>
    internal static class ParcelReportDropdownHelper
    {
        public static async Task<List<T>> LoadMergedDropdownsAsync<T>(
            ISqlDataAccess sqlDataAccess,
            string primaryStoredProc,
            string companyId,
            Func<T, string?> getType,
            Func<T, string?> getId,
            Func<T, string?> getName)
        {
            var primaryTask = sqlDataAccess.SelectDataFromSP<T>(
                primaryStoredProc,
                new Dictionary<string, object>(),
                companyId);

            var itemMasterTask = sqlDataAccess.SelectDataFromSP<T>(
                "GetAllMasterDataForItemMaster",
                new Dictionary<string, object>(),
                companyId);

            await Task.WhenAll(primaryTask, itemMasterTask);

            string BuildKey(T item) => $"{getType(item)?.Trim()}|{getId(item)?.Trim()}|{getName(item)?.Trim()}";

            var combined = (await primaryTask).ToList();
            var existingKeys = new HashSet<string>(combined.Select(BuildKey), StringComparer.OrdinalIgnoreCase);

            foreach (var item in (await itemMasterTask).Where(x =>
                string.Equals(getType(x), "Category", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(getType(x), "ProductType", StringComparison.OrdinalIgnoreCase)))
            {
                if (existingKeys.Add(BuildKey(item)))
                {
                    combined.Add(item);
                }
            }

            return combined;
        }
    }
}


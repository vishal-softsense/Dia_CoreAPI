using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Dia_CoreAPI.DataAccess;

namespace Dia_CoreAPI.Utilities
{
    /// <summary>
    /// Resolves missing print Size / SizeId values from TabItemMaster (by ItemCode or LotNo)
    /// when a transaction print SP row leaves PSize/SizeId blank.
    /// </summary>
    public static class MixPrintSizeHelper
    {
        private sealed class ItemSizeLookupRow
        {
            public long ItemCode { get; set; }
            public string? LotNo { get; set; }
            public string? SizeId { get; set; }
            public string? SieveId { get; set; }
        }

        public static string? FirstNonEmpty(params string?[] values)
        {
            foreach (var v in values)
            {
                if (!string.IsNullOrWhiteSpace(v))
                    return v.Trim();
            }
            return null;
        }

        public static async Task ResolveMissingSizesAsync<TItem>(
            ISqlDataAccess sqlDataAccess,
            string companyId,
            IList<TItem> items,
            Func<int, long> getItemCode,
            Func<TItem, string?> getLotNo,
            Func<TItem, string?> getSize,
            Func<TItem, bool> isJewellery,
            Action<TItem, string> setSize)
        {
            if (sqlDataAccess == null || string.IsNullOrWhiteSpace(companyId) || items == null || items.Count == 0)
                return;

            var missingCodes = new HashSet<long>();
            var missingLots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (!string.IsNullOrWhiteSpace(getSize(item)) || isJewellery(item))
                    continue;

                long code = getItemCode(i);
                if (code > 0)
                    missingCodes.Add(code);

                var lot = getLotNo(item);
                if (!string.IsNullOrWhiteSpace(lot))
                    missingLots.Add(lot.Trim());
            }

            if (missingCodes.Count == 0 && missingLots.Count == 0)
                return;

            try
            {
                var clauses = new List<string>();
                if (missingCodes.Count > 0)
                    clauses.Add($"ItemCode IN ({string.Join(",", missingCodes)})");
                if (missingLots.Count > 0)
                    clauses.Add($"LotNo IN ({string.Join(",", missingLots.Select(l => $"'{l.Replace("'", "''")}'"))})");

                var sql = $@"
                    SELECT ItemCode, LotNo, SizeId, SieveId
                    FROM TabItemMaster
                    WHERE ISNULL(DeleteFlag, 0) <> 1
                      AND ({string.Join(" OR ", clauses)})";

                var masterRows = (await sqlDataAccess.SelectRawSql<ItemSizeLookupRow>(sql, companyId)).ToList();
                var byCode = new Dictionary<long, string>();
                var byLot = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                foreach (var mr in masterRows)
                {
                    var clean = FirstNonEmpty(mr.SizeId, mr.SieveId);
                    if (string.IsNullOrWhiteSpace(clean))
                        continue;
                    if (mr.ItemCode > 0 && !byCode.ContainsKey(mr.ItemCode))
                        byCode[mr.ItemCode] = clean;
                    if (!string.IsNullOrWhiteSpace(mr.LotNo))
                        byLot.TryAdd(mr.LotNo.Trim(), clean);
                }

                for (int i = 0; i < items.Count; i++)
                {
                    var item = items[i];
                    if (!string.IsNullOrWhiteSpace(getSize(item)))
                        continue;

                    string? found = null;
                    long code = getItemCode(i);
                    if (code > 0 && byCode.TryGetValue(code, out var codeVal))
                        found = codeVal;
                    else
                    {
                        var lot = getLotNo(item);
                        if (!string.IsNullOrWhiteSpace(lot) && byLot.TryGetValue(lot.Trim(), out var lotVal))
                            found = lotVal;
                    }

                    if (!string.IsNullOrWhiteSpace(found))
                        setSize(item, found);
                }
            }
            catch
            {
                // Keep print rendering if TabItemMaster lookup fails
            }
        }
    }
}

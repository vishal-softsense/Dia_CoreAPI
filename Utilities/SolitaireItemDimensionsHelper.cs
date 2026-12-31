using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Dia_CoreAPI.DataAccess;

namespace Dia_CoreAPI.Utilities
{
    /// <summary>
    /// Enriches Solitaire report rows with L, W, D, Measurement/Diam, TotDepth, TablePer,
    /// LABComments, MfgSeriesID, and MfgPacketID from dbo.TabItemMaster without modifying DB SPs.
    /// </summary>
    public static class SolitaireItemDimensionsHelper
    {
        public sealed class ItemDetails
        {
            public string LotNo { get; set; } = string.Empty;
            public double L { get; set; }
            public double W { get; set; }
            public double D { get; set; }
            public string? Diam { get; set; }
            public double TotDepth { get; set; }
            public double TablePer { get; set; }
            public string? LABComments { get; set; }
            public string? MfgSeriesID { get; set; }
            public string? MfgPacketID { get; set; }
        }

        private static readonly string[] DesiredColumns =
        {
            "LotNo", "L", "W", "D", "Measurement",
            "TotDepth", "TablePer", "LABComments",
            "MfgSeriesID", "MfgPacketID"
        };

        public static async Task EnrichByLotNoAsync<T>(
            ISqlDataAccess db,
            string companyId,
            List<T> rows,
            Func<T, string?> getLotNo,
            Action<T, ItemDetails> applyDetails)
        {
            if (rows == null || rows.Count == 0)
                return;

            var uniqueLots = rows
                .Select(r => (getLotNo(r) ?? string.Empty).Trim())
                .Where(l => !string.IsNullOrEmpty(l))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (uniqueLots.Count == 0)
                return;

            HashSet<string> existingCols;
            try
            {
                const string colSql = @"
                    SELECT COLUMN_NAME
                    FROM INFORMATION_SCHEMA.COLUMNS
                    WHERE TABLE_SCHEMA = 'dbo' AND TABLE_NAME = 'TabItemMaster'";
                var colRows = await db.SelectDataAdoDynamic(colSql, companyId);
                existingCols = new HashSet<string>(
                    colRows
                        .Cast<object>()
                        .Select(r => ReadString(r, "COLUMN_NAME") ?? string.Empty)
                        .Where(c => !string.IsNullOrEmpty(c)),
                    StringComparer.OrdinalIgnoreCase);
            }
            catch
            {
                return;
            }

            if (!existingCols.Contains("LotNo"))
                return;

            var selectCols = DesiredColumns
                .Where(c => existingCols.Contains(c))
                .ToList();

            if (selectCols.Count <= 1)
                return;

            string selectClause = string.Join(", ", selectCols.Select(c => $"[{c}]"));
            var detailsByLot = new Dictionary<string, ItemDetails>(StringComparer.OrdinalIgnoreCase);

            const int chunkSize = 500;
            for (int i = 0; i < uniqueLots.Count; i += chunkSize)
            {
                var chunk = uniqueLots.Skip(i).Take(chunkSize).ToList();
                string lotIn = string.Join(",", chunk.Select(l => $"'{l.Replace("'", "''")}'"));
                string sql = $"SELECT {selectClause} FROM dbo.TabItemMaster WHERE LotNo IN ({lotIn})";

                try
                {
                    var dbRows = await db.SelectDataAdoDynamic(sql, companyId);
                    foreach (object dbRow in dbRows)
                    {
                        var lot = (ReadString(dbRow, "LotNo") ?? string.Empty).Trim();
                        if (string.IsNullOrEmpty(lot) || detailsByLot.ContainsKey(lot))
                            continue;

                        double lVal = ReadDouble(dbRow, "L");
                        double wVal = ReadDouble(dbRow, "W");
                        double dVal = ReadDouble(dbRow, "D");
                        string? rawMeas = NormalizeOptionalText(ReadString(dbRow, "Measurement"));

                        string? diam = rawMeas;
                        if (string.IsNullOrEmpty(diam) && (lVal > 0 || wVal > 0 || dVal > 0))
                        {
                            diam = string.Create(
                                CultureInfo.InvariantCulture,
                                $"{lVal:0.##}-{wVal:0.##}*{dVal:0.##}");
                        }

                        detailsByLot[lot] = new ItemDetails
                        {
                            LotNo = lot,
                            L = lVal,
                            W = wVal,
                            D = dVal,
                            Diam = diam,
                            TotDepth = ReadDouble(dbRow, "TotDepth"),
                            TablePer = ReadDouble(dbRow, "TablePer"),
                            LABComments = NormalizeOptionalText(ReadString(dbRow, "LABComments")),
                            MfgSeriesID = NormalizeOptionalText(ReadString(dbRow, "MfgSeriesID")),
                            MfgPacketID = NormalizeOptionalText(ReadString(dbRow, "MfgPacketID"))
                        };
                    }
                }
                catch
                {
                    // Non-fatal enrichment: preserve report rows if item lookup fails
                }
            }

            if (detailsByLot.Count == 0)
                return;

            foreach (var row in rows)
            {
                var lot = (getLotNo(row) ?? string.Empty).Trim();
                if (!string.IsNullOrEmpty(lot) && detailsByLot.TryGetValue(lot, out var details))
                {
                    applyDetails(row, details);
                }
            }
        }

        private static string? NormalizeOptionalText(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            var trimmed = value.Trim();
            return trimmed == "0" ? null : trimmed;
        }

        private static object? GetRaw(object? row, string key)
        {
            if (row is IDictionary<string, object> dict)
            {
                var match = dict.Keys.FirstOrDefault(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
                if (match != null)
                {
                    var val = dict[match];
                    if (val != null && val != DBNull.Value) return val;
                }
            }
            return null;
        }

        private static string? ReadString(object? row, string key)
        {
            return GetRaw(row, key)?.ToString();
        }

        private static double ReadDouble(object? row, string key)
        {
            var val = GetRaw(row, key);
            if (val == null) return 0;
            return double.TryParse(
                Convert.ToString(val, CultureInfo.InvariantCulture),
                NumberStyles.Any,
                CultureInfo.InvariantCulture,
                out double n)
                ? n
                : 0;
        }
    }
}

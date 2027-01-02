using Dia_CoreAPI.DataAccess;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Caching.Memory;
using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Dia_CoreAPI.Utilities
{
    /// <summary>
    /// Central helper for Dynamic Item Name formatting driven by TabSettingMaster ('ItemNameDefination').
    /// When empty or 'DEFAULT', preserves the existing default ItemName / Description untouched.
    /// </summary>
    public static class ItemNameFormatHelper
    {
        public const string SettingName = "ItemNameDefination";
        public const string SettingGroup = "DEFAULT STOCK SETTING";

        private static string GetCacheKey(string companyId) => $"ItemNameFormat_{companyId}";

        public static void InvalidateCache(IMemoryCache? cache, string companyId)
        {
            if (cache == null || string.IsNullOrWhiteSpace(companyId))
                return;

            cache.Remove(GetCacheKey(companyId));
        }

        public static bool IsCustomFormat(string? template)
        {
            if (string.IsNullOrWhiteSpace(template))
                return false;

            var trimmed = template.Trim();
            return !string.Equals(trimmed, "DEFAULT", StringComparison.OrdinalIgnoreCase);
        }

        public static async Task<string> GetItemNameFormatAsync(
            ISqlDataAccess sqlDataAccess,
            IMemoryCache? cache,
            string companyId)
        {
            if (string.IsNullOrWhiteSpace(companyId))
                return string.Empty;

            string cacheKey = GetCacheKey(companyId);
            if (cache != null && cache.TryGetValue(cacheKey, out string? cached))
                return cached ?? string.Empty;

            string resolved = string.Empty;
            try
            {
                const string sql = @"
                    SELECT TOP 1 LTRIM(RTRIM(CAST(ISNULL(Value, '') AS NVARCHAR(500))))
                    FROM TabSettingMaster
                    WHERE Name = @Name
                      AND ISNULL(Active, 1) = 1";

                var connStr = await sqlDataAccess.GetClientConnectionString(companyId);
                await using var conn = new SqlConnection(connStr);
                await conn.OpenAsync();
                await using var cmd = new SqlCommand(sql, conn);
                cmd.Parameters.AddWithValue("@Name", SettingName);
                var obj = await cmd.ExecuteScalarAsync();
                resolved = obj?.ToString()?.Trim() ?? string.Empty;
            }
            catch
            {
                resolved = string.Empty;
            }

            if (cache != null)
            {
                cache.Set(cacheKey, resolved, new MemoryCacheEntryOptions
                {
                    AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10)
                });
            }

            return resolved;
        }

        public static async Task<string> GetLoginItemNameFormatAsync(
            SqlConnection openConnection,
            SqlTransaction? transaction = null)
        {
            try
            {
                if (openConnection.State != ConnectionState.Open)
                    await openConnection.OpenAsync();

                const string sql = @"
                    SELECT TOP 1 LTRIM(RTRIM(CAST(ISNULL(Value, '') AS NVARCHAR(500))))
                    FROM TabSettingMaster
                    WHERE Name = @Name
                      AND ISNULL(Active, 1) = 1";

                await using var cmd = new SqlCommand(sql, openConnection, transaction);
                cmd.Parameters.AddWithValue("@Name", SettingName);
                var obj = await cmd.ExecuteScalarAsync();
                return obj?.ToString()?.Trim() ?? string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

        private sealed record SettingColumnMeta(string Name, bool IsIdentity, bool IsComputed, string DataType, bool IsNullable);

        /// <summary>
        /// Ensures TabSettingMaster has ItemNameDefination active under 'DEFAULT STOCK SETTING'.
        /// Never overwrites an existing Value.
        /// </summary>
        public static async Task EnsureItemNameSettingAsync(ISqlDataAccess sqlDataAccess, string companyId)
        {
            if (string.IsNullOrWhiteSpace(companyId))
                return;

            try
            {
                var connStr = await sqlDataAccess.GetClientConnectionString(companyId);
                await using var conn = new SqlConnection(connStr);
                await conn.OpenAsync();

                var columns = await LoadTabSettingColumnsAsync(conn);
                if (columns.Count == 0)
                    return;

                bool hasGroupCol = columns.Any(c => string.Equals(c.Name, "GroupId", StringComparison.OrdinalIgnoreCase));
                bool hasActiveCol = columns.Any(c => string.Equals(c.Name, "Active", StringComparison.OrdinalIgnoreCase));

                string checkCols = "Name"
                    + (hasGroupCol ? ", CAST(GroupId AS NVARCHAR(200)) AS GroupId" : ", CAST(NULL AS NVARCHAR(200)) AS GroupId")
                    + (hasActiveCol ? ", CAST(Active AS NVARCHAR(20)) AS Active" : ", CAST('1' AS NVARCHAR(20)) AS Active");

                bool exists = false;
                string? existingGroup = null;
                bool existingActive = true;

                await using (var checkCmd = new SqlCommand($"SELECT TOP 1 {checkCols} FROM TabSettingMaster WHERE Name = @Name", conn))
                {
                    checkCmd.Parameters.AddWithValue("@Name", SettingName);
                    await using var reader = await checkCmd.ExecuteReaderAsync();
                    if (await reader.ReadAsync())
                    {
                        exists = true;
                        existingGroup = reader["GroupId"] == DBNull.Value ? null : reader["GroupId"]?.ToString()?.Trim();
                        var actStr = reader["Active"]?.ToString()?.Trim() ?? "1";
                        existingActive = actStr == "1" || string.Equals(actStr, "true", StringComparison.OrdinalIgnoreCase);
                    }
                }

                if (exists)
                {
                    bool needsGroupFix = hasGroupCol && !string.Equals(existingGroup, SettingGroup, StringComparison.OrdinalIgnoreCase);
                    bool needsActiveFix = hasActiveCol && !existingActive;
                    if (needsGroupFix || needsActiveFix)
                    {
                        var sets = new List<string>();
                        if (needsGroupFix) sets.Add($"[GroupId] = '{SettingGroup}'");
                        if (needsActiveFix) sets.Add("[Active] = 1");

                        await using var fixCmd = new SqlCommand($"UPDATE TabSettingMaster SET {string.Join(", ", sets)} WHERE Name = @Name", conn);
                        fixCmd.Parameters.AddWithValue("@Name", SettingName);
                        await fixCmd.ExecuteNonQueryAsync();
                    }
                    return;
                }

                var idCol = columns.FirstOrDefault(c => string.Equals(c.Name, "Id", StringComparison.OrdinalIgnoreCase));
                int nextId = 0;
                if (idCol != null && !idCol.IsIdentity)
                {
                    await using var maxCmd = new SqlCommand($"SELECT ISNULL(MAX([{idCol.Name}]), 0) FROM TabSettingMaster", conn);
                    nextId = Convert.ToInt32(await maxCmd.ExecuteScalarAsync() ?? 0, CultureInfo.InvariantCulture) + 1;
                }

                var insertableCols = columns.Where(c => !c.IsIdentity && !c.IsComputed).ToList();
                var colNames = new List<string>();
                var paramNames = new List<string>();
                await using var insertCmd = new SqlCommand { Connection = conn };
                int pIdx = 0;

                foreach (var col in insertableCols)
                {
                    object? val = null;
                    bool hasVal = false;

                    if (string.Equals(col.Name, "Id", StringComparison.OrdinalIgnoreCase))
                    {
                        val = nextId; hasVal = true;
                    }
                    else if (string.Equals(col.Name, "Name", StringComparison.OrdinalIgnoreCase))
                    {
                        val = SettingName; hasVal = true;
                    }
                    else if (string.Equals(col.Name, "Value", StringComparison.OrdinalIgnoreCase))
                    {
                        val = string.Empty; hasVal = true;
                    }
                    else if (string.Equals(col.Name, "Description", StringComparison.OrdinalIgnoreCase))
                    {
                        val = "Dynamic Item Name Format (blank = Default)"; hasVal = true;
                    }
                    else if (string.Equals(col.Name, "COMMENT", StringComparison.OrdinalIgnoreCase))
                    {
                        val = "Tokens: {ItemName}, {LotNo}, {Size}, {Shape}, {Color}, {Clarity}, {Sieve}, {Lab}, {CertNo}"; hasVal = true;
                    }
                    else if (string.Equals(col.Name, "GroupId", StringComparison.OrdinalIgnoreCase))
                    {
                        val = SettingGroup; hasVal = true;
                    }
                    else if (string.Equals(col.Name, "Active", StringComparison.OrdinalIgnoreCase))
                    {
                        val = col.DataType.Contains("bit", StringComparison.OrdinalIgnoreCase) ? true : 1; hasVal = true;
                    }
                    else if (string.Equals(col.Name, "Priority", StringComparison.OrdinalIgnoreCase))
                    {
                        val = 99; hasVal = true;
                    }

                    if (!hasVal)
                    {
                        if (!col.IsNullable)
                        {
                            val = GetDefaultForSqlType(col.DataType);
                            hasVal = true;
                        }
                        else
                        {
                            continue;
                        }
                    }

                    var pName = $"@p{pIdx++}";
                    colNames.Add($"[{col.Name}]");
                    paramNames.Add(pName);
                    insertCmd.Parameters.AddWithValue(pName, val ?? DBNull.Value);
                }

                if (colNames.Count > 0)
                {
                    insertCmd.CommandText = $"INSERT INTO TabSettingMaster ({string.Join(", ", colNames)}) VALUES ({string.Join(", ", paramNames)})";
                    await insertCmd.ExecuteNonQueryAsync();
                }
            }
            catch
            {
                // Never block Setting Master listing
            }
        }

        public static string FormatItemName(
            string? template,
            string? baseItemName,
            string? lotNo,
            string? size,
            string? shape = null,
            string? color = null,
            string? clarity = null,
            string? sieve = null,
            string? lab = null,
            string? certNo = null)
        {
            string cleanBase = (baseItemName ?? string.Empty).Trim();
            if (!IsCustomFormat(template))
                return cleanBase;

            string result = template!.Trim();
            var tokens = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "{ItemName}", cleanBase },
                { "{LotNo}", (lotNo ?? string.Empty).Trim() },
                { "{StockId}", (lotNo ?? string.Empty).Trim() },
                { "{StockNo}", (lotNo ?? string.Empty).Trim() },
                { "{Size}", (size ?? string.Empty).Trim() },
                { "{SizeId}", (size ?? string.Empty).Trim() },
                { "{Shape}", (shape ?? string.Empty).Trim() },
                { "{ShapeId}", (shape ?? string.Empty).Trim() },
                { "{Color}", (color ?? string.Empty).Trim() },
                { "{ColorId}", (color ?? string.Empty).Trim() },
                { "{Clarity}", (clarity ?? string.Empty).Trim() },
                { "{ClarityId}", (clarity ?? string.Empty).Trim() },
                { "{Sieve}", (sieve ?? string.Empty).Trim() },
                { "{SieveId}", (sieve ?? string.Empty).Trim() },
                { "{Lab}", (lab ?? string.Empty).Trim() },
                { "{Cert}", (lab ?? string.Empty).Trim() },
                { "{CertId}", (lab ?? string.Empty).Trim() },
                { "{CertNo}", (certNo ?? string.Empty).Trim() },
                { "{CertificateNo}", (certNo ?? string.Empty).Trim() }
            };

            foreach (var kv in tokens)
            {
                result = Regex.Replace(result, Regex.Escape(kv.Key), kv.Value.Replace("$", "$$"), RegexOptions.IgnoreCase);
            }

            // Clean empty brackets/parens and stray separators resulting from blank optional fields
            result = Regex.Replace(result, @"\(\s*[-/,|:\s]*\)", string.Empty);
            result = Regex.Replace(result, @"\[\s*[-/,|:\s]*\]", string.Empty);
            result = Regex.Replace(result, @"\(\s*[-/,|:]+\s*", "(");
            result = Regex.Replace(result, @"\s*[-/,|:]+\s*\)", ")");
            result = Regex.Replace(result, @"\s{2,}", " ");
            result = Regex.Replace(result, @"(?:\s+[-/|]+\s+){2,}", " - ");
            result = result.Trim();
            result = Regex.Replace(result, @"^[-/,|:]+\s*", string.Empty);
            result = Regex.Replace(result, @"\s*[-/,|:]+$", string.Empty).Trim();

            return string.IsNullOrWhiteSpace(result) ? cleanBase : result;
        }

        private static readonly string[] TargetProcedures = new[]
        {
            // Invoices / Prints
            "GetMixSalepurRecordWithDetailsForINV",
            "GetSalepurRecordWithDetailsForINV",
            "SoliPrintCurStatusInv",
            // Forms: Lot lookup, Edit tran, Conversions, Returns
            "GetLotNoDataForAll",
            "GetLotNoData",
            "GetLotNoDataForStockTransfer",
            "GetSalepurTran",
            "GetSalepurTran_Sale",
            "GetSalepurTran_MemoWithStatus",
            "GetSalepurTran_JMemoWithStatus",
            "GetSalepurTranJew_Sale",
            "GetSalepurTranWithStatus",
            "Sp_SelectMixMemoForMixSale",
            "Sp_SelectMixConsignmentForMixPurchase",
            "Sp_SelectCSaleForCSaleRtn",
            "Sp_SelectCPurForCPurRtn",
            "Sp_SelectMemoForSale",
            "Sp_SelectConsignmentForPurchase",
            "Sp_SelectSaleForSaleRtn",
            "Sp_SelectPMemoForPSale",
            "Sp_SelectPConsignmentForPPurchase",
            "Sp_SelectPSaleForPSaleRtn",
            "Sp_SelectJewMemoForJewSale",
            "Sp_SelectJewConsignmentForJewPurchase",
            "Sp_SelectJewSaleForJewSaleRtn",
            "GetmixmemoDataForreturn",
            "GetmemoDataForreturn",
            "GetjewmemoDataForreturn",
            // Item Master List & Stock Dropdown
            "GetItemDataUsingPageNo",
            "GetMixlotDataForDropdown",
            "GetDiamondLotDropdown",
            "GetlotandmetalDataForDropdown",
            // Transaction & Stock Reports
            "GetStockReportData",
            "ParcelGetStockReportData",
            "GetMixMemoReportData",
            "GetMixMemoRtnReportData",
            "GetMixMemoInRtnReportData",
            "GetMixPurRtnReportData",
            "GetGeneralSaleReportData",
            "GetGeneralSaleReturnReportData",
            "GetGeneralPurReportData",
            "GetParcelSaleReportData",
            "GetParcelSaleReturnReportData",
            "GetParcelPurReportData",
            "GetParcelPurReturnReportData",
            "GetParcelConsignmentReportData",
            "GetPConsignmentReportData",
            "GetPMemoReturnReportData",
            "GetPMemoInRtnReportData",
            "GetSaleReportData",
            "GetSaleRtnReportData",
            "GetPurchaseReportData",
            "GetPurchaseReturnReportData",
            "GetMemoReportData",
            "GetMemoPendingReport",
            "GetSoliMemoOutRtnReportData",
            "GetSoliMemoInRtnReportData",
            "GetAdminReportData",
            "GetStockApiReportData",
            "GetStockRegister",
            "GetStockRegisterParcel",
            "GetStockTransferDataUsingPageNo",
            "GetJewelleryStockReportData",
            "GetJewSaleReportData",
            "GetJewSaleReturnReportData",
            "GetJewPurchaseReportData",
            "GetJewPurchaseReturnReportData",
            "GetJewMemoReportData",
            "GetJewMemoOutRtnReportData",
            "GetJewMemoInRtnReportData"
        };

        private static readonly string[] ExcludedProcedures = new[]
        {
            "GetItemDataForEdit",
            "GetAllMasterDataForItemMaster",
            "GetALLMasterList",
            "GetAllCommonData"
        };

        public static bool ShouldFormatSpOrSql(string? spOrSql)
        {
            if (string.IsNullOrWhiteSpace(spOrSql))
                return false;

            foreach (var ex in ExcludedProcedures)
            {
                if (spOrSql.IndexOf(ex, StringComparison.OrdinalIgnoreCase) >= 0)
                    return false;
            }

            foreach (var target in TargetProcedures)
            {
                if (spOrSql.IndexOf(target, StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }

            return false;
        }

        private sealed class ItemMetaInfo
        {
            public int Code { get; set; }
            public string LotNo { get; set; } = string.Empty;
            public string BaseItemName { get; set; } = string.Empty;
            public string Size { get; set; } = string.Empty;
            public string Shape { get; set; } = string.Empty;
            public string Color { get; set; } = string.Empty;
            public string Clarity { get; set; } = string.Empty;
            public string Sieve { get; set; } = string.Empty;
            public string Lab { get; set; } = string.Empty;
            public string CertNo { get; set; } = string.Empty;
        }

        public static async Task ApplyDynamicItemNameAsync<T>(
            List<T> rows,
            string? spOrSql,
            ISqlDataAccess sqlDataAccess,
            IMemoryCache? cache,
            string companyId)
        {
            if (rows == null || rows.Count == 0 || !ShouldFormatSpOrSql(spOrSql))
                return;

            // Primitive lists (string/int) never carry item rows
            var type = typeof(T);
            if (type == typeof(string) || type.IsPrimitive || type == typeof(decimal))
                return;

            string template = await GetItemNameFormatAsync(sqlDataAccess, cache, companyId);
            if (!IsCustomFormat(template))
                return;

            bool isPrintSp = IsPrintInvoiceSp(spOrSql);
            bool isDropdownSp = IsStockDropdownSp(spOrSql);
            bool needsMasterLookup = NeedsMasterLookup(spOrSql);

            var props = new Dictionary<string, PropertyInfo>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                // Legacy row/DTO classes may define case-only aliases (e.g., ZipCode/Zipcode, LotNo/lotno).
                props.TryAdd(p.Name, p);
            }

            var itemCodes = new HashSet<int>();
            var lotNos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (needsMasterLookup)
            {
                foreach (var row in rows)
                {
                    if (row == null) continue;
                    int? code = ReadIntProp(row, props, "ItemCode", "JewCode");
                    if (code.HasValue && code.Value > 0) itemCodes.Add(code.Value);

                    string? lot = ReadStrProp(row, props, "LotNo", "lotno", "Stock_ID", "StockNo", "JewItem", "Name");
                    if (!string.IsNullOrWhiteSpace(lot)) lotNos.Add(lot.Trim());
                }
            }

            var meta = needsMasterLookup
                ? await LoadItemMetadataAsync(sqlDataAccess, companyId, itemCodes, lotNos)
                : CreateEmptyMetadata();

            foreach (var row in rows)
            {
                if (row == null) continue;
                FormatTypedRow(row, props, template, meta, isPrintSp, isDropdownSp);
            }
        }

        public static async Task ApplyDynamicItemNameDynamicAsync(
            List<dynamic> rows,
            string? spOrSql,
            ISqlDataAccess sqlDataAccess,
            IMemoryCache? cache,
            string companyId)
        {
            if (rows == null || rows.Count == 0 || !ShouldFormatSpOrSql(spOrSql))
                return;

            string template = await GetItemNameFormatAsync(sqlDataAccess, cache, companyId);
            if (!IsCustomFormat(template))
                return;

            bool isPrintSp = IsPrintInvoiceSp(spOrSql);
            bool isDropdownSp = IsStockDropdownSp(spOrSql);
            bool needsMasterLookup = NeedsMasterLookup(spOrSql);

            var itemCodes = new HashSet<int>();
            var lotNos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (needsMasterLookup)
            {
                foreach (var rowObj in rows)
                {
                    if (rowObj is not IDictionary<string, object?> dict) continue;
                    int? code = ReadIntDict(dict, "ItemCode", "JewCode");
                    if (code.HasValue && code.Value > 0) itemCodes.Add(code.Value);

                    string? lot = ReadStrDict(dict, "LotNo", "lotno", "Stock_ID", "StockNo", "JewItem", "Name");
                    if (!string.IsNullOrWhiteSpace(lot)) lotNos.Add(lot.Trim());
                }
            }

            var meta = needsMasterLookup
                ? await LoadItemMetadataAsync(sqlDataAccess, companyId, itemCodes, lotNos)
                : CreateEmptyMetadata();

            foreach (var rowObj in rows)
            {
                if (rowObj is not IDictionary<string, object?> dict) continue;
                FormatDictRow(dict, template, meta, isPrintSp, isDropdownSp);
            }
        }

        private static bool IsStockDropdownSp(string? spOrSql) =>
            spOrSql != null && (
                spOrSql.IndexOf("GetMixlotDataForDropdown", StringComparison.OrdinalIgnoreCase) >= 0 ||
                spOrSql.IndexOf("GetDiamondLotDropdown", StringComparison.OrdinalIgnoreCase) >= 0 ||
                spOrSql.IndexOf("GetlotandmetalDataForDropdown", StringComparison.OrdinalIgnoreCase) >= 0);

        private static bool IsPrintInvoiceSp(string? spOrSql) =>
            spOrSql != null && (
                spOrSql.IndexOf("RecordWithDetailsForINV", StringComparison.OrdinalIgnoreCase) >= 0 ||
                spOrSql.IndexOf("SoliPrintCurStatusInv", StringComparison.OrdinalIgnoreCase) >= 0);

        private static bool NeedsMasterLookup(string? spOrSql) =>
            spOrSql != null && (
                spOrSql.IndexOf("RecordWithDetailsForINV", StringComparison.OrdinalIgnoreCase) >= 0 ||
                spOrSql.IndexOf("SoliPrintCurStatusInv", StringComparison.OrdinalIgnoreCase) >= 0 ||
                spOrSql.IndexOf("GetSalepurTran", StringComparison.OrdinalIgnoreCase) >= 0 ||
                spOrSql.IndexOf("Sp_Select", StringComparison.OrdinalIgnoreCase) >= 0 ||
                spOrSql.IndexOf("memoDataForreturn", StringComparison.OrdinalIgnoreCase) >= 0 ||
                IsStockDropdownSp(spOrSql) ||
                spOrSql.IndexOf("GetLotNoData", StringComparison.OrdinalIgnoreCase) >= 0);

        private static (Dictionary<int, ItemMetaInfo>, Dictionary<string, ItemMetaInfo>, Dictionary<int, ItemMetaInfo>, Dictionary<string, ItemMetaInfo>) CreateEmptyMetadata() =>
            (new Dictionary<int, ItemMetaInfo>(), new Dictionary<string, ItemMetaInfo>(StringComparer.OrdinalIgnoreCase), new Dictionary<int, ItemMetaInfo>(), new Dictionary<string, ItemMetaInfo>(StringComparer.OrdinalIgnoreCase));

        private static void FormatTypedRow<T>(
            T row,
            Dictionary<string, PropertyInfo> props,
            string template,
            (Dictionary<int, ItemMetaInfo> diamondByCode, Dictionary<string, ItemMetaInfo> diamondByLot, Dictionary<int, ItemMetaInfo> jewByCode, Dictionary<string, ItemMetaInfo> jewByLot) meta,
            bool isPrintSp,
            bool isDropdownSp)
        {
            int code = ReadIntProp(row, props, "ItemCode", "JewCode") ?? 0;
            string? stockType = ReadStrProp(row, props, "StockType");
            string? lotNo = ReadStrProp(row, props, "LotNo", "lotno", "Stock_ID", "StockNo", "JewItem", isDropdownSp ? "Name" : "");
            if (isDropdownSp)
            {
                // Format TextName or ItemName if applicable without altering LotNo/[Name]
                var resolved = ResolveMeta(code, lotNo, stockType, meta);
                string? rowItem = ReadStrProp(row, props, "ItemName", "TextName");
                string baseName = resolved?.BaseItemName ?? rowItem ?? string.Empty;
                if (resolved != null && props.TryGetValue("TextName", out var tnProp) && tnProp.CanWrite && tnProp.PropertyType == typeof(string))
                {
                    string formatted = FormatItemName(template, baseName, resolved.LotNo, resolved.Size, resolved.Shape, resolved.Color, resolved.Clarity, resolved.Sieve, resolved.Lab, resolved.CertNo);
                    if (!string.IsNullOrWhiteSpace(formatted))
                        tnProp.SetValue(row, formatted);
                }
                return;
            }

            var info = ResolveMeta(code, lotNo, stockType, meta);
            string? curItemName = ReadStrProp(row, props, "ItemName");
            string? curDesc = ReadStrProp(row, props, "Description");

            string baseItemName = !string.IsNullOrWhiteSpace(info?.BaseItemName)
                ? info!.BaseItemName
                : (!string.IsNullOrWhiteSpace(curItemName) ? curItemName! : (curDesc ?? string.Empty));

            string effectiveLot = !string.IsNullOrWhiteSpace(lotNo) ? lotNo!.Trim() : (info?.LotNo ?? string.Empty);
            string size = FirstNonEmpty(ReadStrProp(row, props, "SizeId", "Size", "PSize", "JewSize"), info?.Size);
            string shape = FirstNonEmpty(ReadStrProp(row, props, "ShapeId", "Shape", "Shp", "PShape"), info?.Shape);
            string color = FirstNonEmpty(ReadStrProp(row, props, "ColorId", "Color", "Col", "PColor"), info?.Color);
            string clarity = FirstNonEmpty(ReadStrProp(row, props, "ClarityId", "Clarity", "Cla", "PClarity"), info?.Clarity);
            string sieve = FirstNonEmpty(ReadStrProp(row, props, "SieveId", "Sieve", "PSieve"), info?.Sieve);
            string lab = FirstNonEmpty(ReadStrProp(row, props, "CertId", "LAB", "Lab", "JewelleryCertificate"), info?.Lab);
            string certNo = FirstNonEmpty(ReadStrProp(row, props, "CertificateNo", "CertNo", "JewelleryCerNo"), info?.CertNo);

            if (string.IsNullOrWhiteSpace(baseItemName) && string.IsNullOrWhiteSpace(effectiveLot))
                return;

            string formattedName = FormatItemName(template, baseItemName, effectiveLot, size, shape, color, clarity, sieve, lab, certNo);

            if (props.TryGetValue("ItemName", out var itemProp) && itemProp.CanWrite && itemProp.PropertyType == typeof(string))
            {
                itemProp.SetValue(row, formattedName);
            }
            if (isPrintSp && props.TryGetValue("Description", out var descProp) && descProp.CanWrite && descProp.PropertyType == typeof(string))
            {
                descProp.SetValue(row, formattedName);
            }
        }

        private static void FormatDictRow(
            IDictionary<string, object?> dict,
            string template,
            (Dictionary<int, ItemMetaInfo> diamondByCode, Dictionary<string, ItemMetaInfo> diamondByLot, Dictionary<int, ItemMetaInfo> jewByCode, Dictionary<string, ItemMetaInfo> jewByLot) meta,
            bool isPrintSp,
            bool isDropdownSp)
        {
            int code = ReadIntDict(dict, "ItemCode", "JewCode") ?? 0;
            string? stockType = ReadStrDict(dict, "StockType");
            string? lotNo = ReadStrDict(dict, "LotNo", "lotno", "Stock_ID", "StockNo", "JewItem", isDropdownSp ? "Name" : "");
            if (isDropdownSp)
            {
                var resolved = ResolveMeta(code, lotNo, stockType, meta);
                string? rowText = ReadStrDict(dict, "ItemName", "TextName");
                if (resolved != null && FindDictKey(dict, "TextName") is string tKey)
                {
                    string formatted = FormatItemName(template, resolved.BaseItemName ?? rowText, resolved.LotNo, resolved.Size, resolved.Shape, resolved.Color, resolved.Clarity, resolved.Sieve, resolved.Lab, resolved.CertNo);
                    if (!string.IsNullOrWhiteSpace(formatted))
                        dict[tKey] = formatted;
                }
                return;
            }

            var info = ResolveMeta(code, lotNo, stockType, meta);
            string? curItemName = ReadStrDict(dict, "ItemName");
            string? curDesc = ReadStrDict(dict, "Description");

            string baseItemName = !string.IsNullOrWhiteSpace(info?.BaseItemName)
                ? info!.BaseItemName
                : (!string.IsNullOrWhiteSpace(curItemName) ? curItemName! : (curDesc ?? string.Empty));

            string effectiveLot = !string.IsNullOrWhiteSpace(lotNo) ? lotNo!.Trim() : (info?.LotNo ?? string.Empty);
            string size = FirstNonEmpty(ReadStrDict(dict, "SizeId", "Size", "PSize", "JewSize"), info?.Size);
            string shape = FirstNonEmpty(ReadStrDict(dict, "ShapeId", "Shape", "Shp", "PShape"), info?.Shape);
            string color = FirstNonEmpty(ReadStrDict(dict, "ColorId", "Color", "Col", "PColor"), info?.Color);
            string clarity = FirstNonEmpty(ReadStrDict(dict, "ClarityId", "Clarity", "Cla", "PClarity"), info?.Clarity);
            string sieve = FirstNonEmpty(ReadStrDict(dict, "SieveId", "Sieve", "PSieve"), info?.Sieve);
            string lab = FirstNonEmpty(ReadStrDict(dict, "CertId", "LAB", "Lab", "JewelleryCertificate"), info?.Lab);
            string certNo = FirstNonEmpty(ReadStrDict(dict, "CertificateNo", "CertNo", "JewelleryCerNo"), info?.CertNo);

            if (string.IsNullOrWhiteSpace(baseItemName) && string.IsNullOrWhiteSpace(effectiveLot))
                return;

            string formattedName = FormatItemName(template, baseItemName, effectiveLot, size, shape, color, clarity, sieve, lab, certNo);

            if (FindDictKey(dict, "ItemName") is string itemKey)
            {
                dict[itemKey] = formattedName;
            }
            if (isPrintSp)
            {
                if (FindDictKey(dict, "Description") is string descKey)
                    dict[descKey] = formattedName;
                else
                    dict["Description"] = formattedName;
            }
        }

        private static ItemMetaInfo? ResolveMeta(
            int code,
            string? lotNo,
            string? stockType,
            (Dictionary<int, ItemMetaInfo> diamondByCode, Dictionary<string, ItemMetaInfo> diamondByLot, Dictionary<int, ItemMetaInfo> jewByCode, Dictionary<string, ItemMetaInfo> jewByLot) meta)
        {
            bool isJew = string.Equals(stockType?.Trim(), "Jewellery", StringComparison.OrdinalIgnoreCase);
            string lotKey = (lotNo ?? string.Empty).Trim();

            if (isJew)
            {
                if (code > 0 && meta.jewByCode.TryGetValue(code, out var jb)) return jb;
                if (!string.IsNullOrEmpty(lotKey) && meta.jewByLot.TryGetValue(lotKey, out var jl)) return jl;
            }

            if (code > 0 && meta.diamondByCode.TryGetValue(code, out var db)) return db;
            if (!string.IsNullOrEmpty(lotKey) && meta.diamondByLot.TryGetValue(lotKey, out var dl)) return dl;

            if (!isJew)
            {
                if (code > 0 && meta.jewByCode.TryGetValue(code, out var jb2)) return jb2;
                if (!string.IsNullOrEmpty(lotKey) && meta.jewByLot.TryGetValue(lotKey, out var jl2)) return jl2;
            }

            return null;
        }

        private static async Task<(Dictionary<int, ItemMetaInfo> diamondByCode, Dictionary<string, ItemMetaInfo> diamondByLot, Dictionary<int, ItemMetaInfo> jewByCode, Dictionary<string, ItemMetaInfo> jewByLot)> LoadItemMetadataAsync(
            ISqlDataAccess sqlDataAccess,
            string companyId,
            HashSet<int> itemCodes,
            HashSet<string> lotNos)
        {
            var diamondByCode = new Dictionary<int, ItemMetaInfo>();
            var diamondByLot = new Dictionary<string, ItemMetaInfo>(StringComparer.OrdinalIgnoreCase);
            var jewByCode = new Dictionary<int, ItemMetaInfo>();
            var jewByLot = new Dictionary<string, ItemMetaInfo>(StringComparer.OrdinalIgnoreCase);

            if (itemCodes.Count == 0 && lotNos.Count == 0)
                return (diamondByCode, diamondByLot, jewByCode, jewByLot);

            try
            {
                var connStr = await sqlDataAccess.GetClientConnectionString(companyId);
                await using var conn = new SqlConnection(connStr);
                await conn.OpenAsync();

                var allCodes = itemCodes.ToList();
                var allLots = lotNos.ToList();
                const int batchSize = 400;
                int totalBatches = Math.Max(
                    (int)Math.Ceiling(allCodes.Count / (double)batchSize),
                    (int)Math.Ceiling(allLots.Count / (double)batchSize));

                for (int b = 0; b < totalBatches; b++)
                {
                    var codeBatch = allCodes.Skip(b * batchSize).Take(batchSize).ToList();
                    var lotBatch = allLots.Skip(b * batchSize).Take(batchSize).ToList();

                    var codeList = string.Join(",", codeBatch);
                    var lotList = string.Join(",", lotBatch.Select(l => $"N'{l.Replace("'", "''")}'"));

                    var whereParts = new List<string>();
                    if (!string.IsNullOrEmpty(codeList)) whereParts.Add($"ItemCode IN ({codeList})");
                    if (!string.IsNullOrEmpty(lotList)) whereParts.Add($"LotNo IN ({lotList})");

                    if (whereParts.Count > 0)
                    {
                        string qDim = $@"
                            SELECT ItemCode, LotNo, ItemName, SizeId, ShapeId, ColorId, ClarityId, SieveId, CertId, CertificateNo
                            FROM TabItemMaster
                            WHERE ISNULL(DeleteFlag, 0) <> 1 AND ({string.Join(" OR ", whereParts)})";

                        await using var cmd = new SqlCommand(qDim, conn);
                        await using var rdr = await cmd.ExecuteReaderAsync();
                        while (await rdr.ReadAsync())
                        {
                            var info = new ItemMetaInfo
                            {
                                Code = rdr["ItemCode"] != DBNull.Value ? Convert.ToInt32(rdr["ItemCode"]) : 0,
                                LotNo = rdr["LotNo"]?.ToString()?.Trim() ?? string.Empty,
                                BaseItemName = rdr["ItemName"]?.ToString()?.Trim() ?? string.Empty,
                                Size = rdr["SizeId"]?.ToString()?.Trim() ?? string.Empty,
                                Shape = rdr["ShapeId"]?.ToString()?.Trim() ?? string.Empty,
                                Color = rdr["ColorId"]?.ToString()?.Trim() ?? string.Empty,
                                Clarity = rdr["ClarityId"]?.ToString()?.Trim() ?? string.Empty,
                                Sieve = rdr["SieveId"]?.ToString()?.Trim() ?? string.Empty,
                                Lab = rdr["CertId"]?.ToString()?.Trim() ?? string.Empty,
                                CertNo = rdr["CertificateNo"]?.ToString()?.Trim() ?? string.Empty
                            };
                            if (info.Code > 0 && !diamondByCode.ContainsKey(info.Code)) diamondByCode[info.Code] = info;
                            if (!string.IsNullOrEmpty(info.LotNo) && !diamondByLot.ContainsKey(info.LotNo)) diamondByLot[info.LotNo] = info;
                        }
                    }

                    var jWhere = new List<string>();
                    if (!string.IsNullOrEmpty(codeList)) jWhere.Add($"JewCode IN ({codeList})");
                    if (!string.IsNullOrEmpty(lotList)) jWhere.Add($"Stock_ID IN ({lotList})");

                    if (jWhere.Count > 0)
                    {
                        try
                        {
                            string qJew = $@"
                                SELECT JewCode, Stock_ID, Description, DesignName, JewSize, Color, JewelleryCertificate, JewelleryCerNo
                                FROM TabJewStockMaster
                                WHERE ({string.Join(" OR ", jWhere)})";

                            await using var jCmd = new SqlCommand(qJew, conn);
                            await using var jRdr = await jCmd.ExecuteReaderAsync();
                            while (await jRdr.ReadAsync())
                            {
                                var desc = jRdr["Description"]?.ToString()?.Trim() ?? string.Empty;
                                var design = jRdr["DesignName"]?.ToString()?.Trim() ?? string.Empty;
                                var stockId = jRdr["Stock_ID"]?.ToString()?.Trim() ?? string.Empty;
                                var info = new ItemMetaInfo
                                {
                                    Code = jRdr["JewCode"] != DBNull.Value ? Convert.ToInt32(jRdr["JewCode"]) : 0,
                                    LotNo = stockId,
                                    BaseItemName = !string.IsNullOrEmpty(desc) ? desc : (!string.IsNullOrEmpty(design) ? design : stockId),
                                    Size = jRdr["JewSize"]?.ToString()?.Trim() ?? string.Empty,
                                    Color = jRdr["Color"]?.ToString()?.Trim() ?? string.Empty,
                                    Lab = jRdr["JewelleryCertificate"]?.ToString()?.Trim() ?? string.Empty,
                                    CertNo = jRdr["JewelleryCerNo"]?.ToString()?.Trim() ?? string.Empty
                                };
                                if (info.Code > 0 && !jewByCode.ContainsKey(info.Code)) jewByCode[info.Code] = info;
                                if (!string.IsNullOrEmpty(info.LotNo) && !jewByLot.ContainsKey(info.LotNo)) jewByLot[info.LotNo] = info;
                            }
                        }
                        catch
                        {
                            // Optional if client DB omits jewellery columns
                        }
                    }
                }
            }
            catch
            {
                // Return best-effort metadata collected
            }

            return (diamondByCode, diamondByLot, jewByCode, jewByLot);
        }

        private static string FirstNonEmpty(string? a, string? b)
        {
            if (!string.IsNullOrWhiteSpace(a)) return a.Trim();
            if (!string.IsNullOrWhiteSpace(b)) return b.Trim();
            return string.Empty;
        }

        private static int? ReadIntProp<T>(T row, Dictionary<string, PropertyInfo> props, params string[] names)
        {
            foreach (var n in names)
            {
                if (string.IsNullOrEmpty(n)) continue;
                if (props.TryGetValue(n, out var p))
                {
                    var val = p.GetValue(row);
                    if (val != null && int.TryParse(val.ToString(), out int i) && i > 0)
                        return i;
                }
            }
            return null;
        }

        private static string? ReadStrProp<T>(T row, Dictionary<string, PropertyInfo> props, params string[] names)
        {
            foreach (var n in names)
            {
                if (string.IsNullOrEmpty(n)) continue;
                if (props.TryGetValue(n, out var p))
                {
                    var val = p.GetValue(row)?.ToString()?.Trim();
                    if (!string.IsNullOrEmpty(val))
                        return val;
                }
            }
            return null;
        }

        private static int? ReadIntDict(IDictionary<string, object?> dict, params string[] names)
        {
            foreach (var n in names)
            {
                if (string.IsNullOrEmpty(n)) continue;
                var key = FindDictKey(dict, n);
                if (key != null && dict[key] != null && dict[key] != DBNull.Value &&
                    int.TryParse(dict[key]!.ToString(), out int i) && i > 0)
                    return i;
            }
            return null;
        }

        private static string? ReadStrDict(IDictionary<string, object?> dict, params string[] names)
        {
            foreach (var n in names)
            {
                if (string.IsNullOrEmpty(n)) continue;
                var key = FindDictKey(dict, n);
                if (key != null && dict[key] != null && dict[key] != DBNull.Value)
                {
                    var val = dict[key]!.ToString()?.Trim();
                    if (!string.IsNullOrEmpty(val))
                        return val;
                }
            }
            return null;
        }

        private static string? FindDictKey(IDictionary<string, object?> dict, string target)
        {
            foreach (var k in dict.Keys)
            {
                if (string.Equals(k, target, StringComparison.OrdinalIgnoreCase))
                    return k;
            }
            return null;
        }

        private static async Task<List<SettingColumnMeta>> LoadTabSettingColumnsAsync(SqlConnection conn)
        {
            const string sql = @"
                SELECT
                    c.name AS ColumnName,
                    CAST(ISNULL(COLUMNPROPERTY(c.object_id, c.name, 'IsIdentity'), 0) AS INT) AS IsIdentity,
                    CAST(c.is_computed AS INT) AS IsComputed,
                    t.name AS DataType,
                    CAST(c.is_nullable AS INT) AS IsNullable
                FROM sys.columns c
                INNER JOIN sys.types t ON c.user_type_id = t.user_type_id
                WHERE c.object_id = OBJECT_ID('TabSettingMaster')
                ORDER BY c.column_id";

            var result = new List<SettingColumnMeta>();
            await using var cmd = new SqlCommand(sql, conn);
            await using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                result.Add(new SettingColumnMeta(
                    reader["ColumnName"]?.ToString() ?? string.Empty,
                    Convert.ToInt32(reader["IsIdentity"], CultureInfo.InvariantCulture) == 1,
                    Convert.ToInt32(reader["IsComputed"], CultureInfo.InvariantCulture) == 1,
                    reader["DataType"]?.ToString() ?? "nvarchar",
                    Convert.ToInt32(reader["IsNullable"], CultureInfo.InvariantCulture) == 1));
            }
            return result;
        }

        private static object GetDefaultForSqlType(string dataType)
        {
            var dt = (dataType ?? string.Empty).ToLowerInvariant();
            if (dt.Contains("int") || dt.Contains("decimal") || dt.Contains("numeric") || dt.Contains("float") || dt.Contains("real") || dt.Contains("money"))
                return 0;
            if (dt == "bit")
                return false;
            if (dt.Contains("date") || dt.Contains("time"))
                return DateTime.Now;
            if (dt == "uniqueidentifier")
                return Guid.NewGuid();
            return string.Empty;
        }
    }
}

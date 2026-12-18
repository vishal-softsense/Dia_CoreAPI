using Dia_CoreAPI.DataAccess;
using Dia_CoreAPI.Utilities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Dia_CoreAPI.Repositories.Classes.Parcel.Parcel_Transaction
{
    /// <summary>
    /// Shared read-only helper for resolving Jewellery print metadata (image bytes / Drive data URL,
    /// GrossWeight, TotalDiamondCarat) across Mix Sale, Memo Out, Consignment, Purchase, and Return prints.
    /// </summary>
    internal static class MixJewelleryPrintHelper
    {
        public static bool IsJewelleryStockType(string? stockType) =>
            !string.IsNullOrWhiteSpace(stockType) &&
            (string.Equals(stockType.Trim(), "Jewellery", StringComparison.OrdinalIgnoreCase)
             || string.Equals(stockType.Trim(), "Jewelry", StringComparison.OrdinalIgnoreCase)
             || string.Equals(stockType.Trim(), "Jew", StringComparison.OrdinalIgnoreCase));

        public static bool IsJewelleryRow(string? stockType, double? grossWeight, double? totalDiamondCarat)
        {
            // If StockType is explicitly set (e.g. "Diamond", "Shipping"), trust it and never misclassify as Jewellery
            if (!string.IsNullOrWhiteSpace(stockType))
                return IsJewelleryStockType(stockType);
            return (grossWeight.HasValue && grossWeight.Value > 0)
                || (totalDiamondCarat.HasValue && totalDiamondCarat.Value > 0);
        }

        public static string? GetPrimaryImagePath(string? imagePath)
        {
            if (string.IsNullOrWhiteSpace(imagePath))
                return null;
            var primary = imagePath.Split(new[] { '|', ';' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(p => p.Trim())
                .FirstOrDefault(p => !string.IsNullOrWhiteSpace(p) && !string.Equals(p, "null", StringComparison.OrdinalIgnoreCase));
            return string.IsNullOrWhiteSpace(primary) ? null : primary;
        }

        private static bool LooksLikeDriveImagePath(string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return false;
            var val = path.Trim();
            if (val.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                return false;
            if (GoogleDriveHelper.ExtractFileId(val) != null)
                return true;
            if (val.IndexOf("drive.google.com", StringComparison.OrdinalIgnoreCase) >= 0 ||
                val.IndexOf("googleusercontent.com", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            if (val.IndexOf('/') < 0 && val.IndexOf('\\') < 0 &&
                Regex.IsMatch(val, @"\.(png|jpe?g|gif|bmp|webp)$", RegexOptions.IgnoreCase))
                return true;
            return false;
        }

        private static byte[]? TryLoadDrivePrintImageBytes(
            string imagePath,
            List<KeyValuePair<string, string?>> settings)
        {
            var primary = GetPrimaryImagePath(imagePath);
            if (string.IsNullOrWhiteSpace(primary) || !LooksLikeDriveImagePath(primary))
                return null;

            try
            {
                string? fileId = GoogleDriveHelper.ExtractFileId(primary);
                if (string.IsNullOrWhiteSpace(fileId))
                {
                    string settingName;
                    string? folderId = GoogleDriveHelper.ResolveFolderIdFromSettings(settings, false, out settingName);
                    if (string.IsNullOrWhiteSpace(folderId))
                        return null;

                    if (!GoogleDriveHelper.TryResolveFileByName(folderId, primary, settingName, out var file, out _)
                        || file == null || string.IsNullOrEmpty(file.Id))
                        return null;

                    fileId = file.Id;
                }

                var bytes = GoogleDriveHelper.DownloadFileBytes(fileId, out _);
                return bytes != null && bytes.Length > 0 ? bytes : null;
            }
            catch
            {
                return null;
            }
        }

        private static async Task<List<KeyValuePair<string, string?>>> LoadPrintJewSettingPairsAsync(
            ISqlDataAccess sqlDataAccess,
            string companyId)
        {
            try
            {
                var settings = (await sqlDataAccess.SelectDataFromSP<Dia_CoreAPI.DTOs.StockAccount.SettingMasterDto>(
                    "GetALLMasterList",
                    new Dictionary<string, object>
                    {
                        { "@Type", "Setting" },
                        { "@Where", "" }
                    },
                    companyId)).ToList();

                var pairs = settings
                    .Where(s => !string.IsNullOrWhiteSpace(s.Name))
                    .Select(s => new KeyValuePair<string, string?>(s.Name!, s.Value))
                    .ToList();

                if (pairs.Count > 0)
                    return pairs;

                foreach (var settingName in new[] { "AddJewImages", "AddJewlImages", "AddJewImage", "AddJewlImage" })
                {
                    var val = await sqlDataAccess.ExecuteQuerySingle<string>(
                        $"SELECT TOP 1 Value FROM TabSettingMaster WHERE Name = '{settingName.Replace("'", "''")}'",
                        new { },
                        companyId);
                    if (!string.IsNullOrWhiteSpace(val))
                        pairs.Add(new KeyValuePair<string, string?>(settingName, val));
                }
                return pairs;
            }
            catch
            {
                return new List<KeyValuePair<string, string?>>();
            }
        }

        /// <summary>
        /// Resolves primary Jewellery image (embedded data URL + raw bytes) for a single print row.
        /// Skips all lookups for non-Jewellery rows so Diamond prints incur zero overhead.
        /// </summary>
        public static async Task<(byte[]? ImageFullPath, string? ImagePath, List<KeyValuePair<string, string?>>? DriveSettings)>
            ResolveJewelleryImageAsync(
                ISqlDataAccess sqlDataAccess,
                string companyId,
                string? stockNo,
                byte[]? imageBytesFromRow,
                string? imagePathFromRow,
                List<KeyValuePair<string, string?>>? driveSettingsCache)
        {
            byte[]? imgBytes = imageBytesFromRow != null && imageBytesFromRow.Length > 0 ? imageBytesFromRow : null;
            string? imgPath = GetPrimaryImagePath(imagePathFromRow);

            if (imgBytes == null && string.IsNullOrWhiteSpace(imgPath) && !string.IsNullOrWhiteSpace(stockNo))
            {
                try
                {
                    var escaped = stockNo.Trim().Replace("'", "''");
                    var sql = $"EXEC [GetLotNoDataForAll] @Type = 'JewStockData', @Where = ' AND Stock_ID = ''{escaped}'' '";
                    var lotRows = (await sqlDataAccess.SelectDataAdoDynamic(sql, companyId)).ToList();
                    foreach (var row in lotRows)
                    {
                        if (row is not IDictionary<string, object> dict)
                            continue;

                        foreach (var kvp in dict)
                        {
                            if (kvp.Key.StartsWith("ImageFullPath", StringComparison.OrdinalIgnoreCase) &&
                                kvp.Value is byte[] bytes && bytes.Length > 0)
                            {
                                imgBytes = bytes;
                                break;
                            }
                        }
                        if (imgBytes != null) break;

                        foreach (var kvp in dict)
                        {
                            if (!kvp.Key.StartsWith("ImagePath", StringComparison.OrdinalIgnoreCase) ||
                                kvp.Key.StartsWith("ImageFullPath", StringComparison.OrdinalIgnoreCase))
                                continue;
                            var primary = GetPrimaryImagePath(kvp.Value?.ToString());
                            if (!string.IsNullOrWhiteSpace(primary))
                            {
                                imgPath = primary;
                                break;
                            }
                        }
                        if (!string.IsNullOrWhiteSpace(imgPath)) break;
                    }
                }
                catch
                {
                    // Image lookup must never block invoice print
                }
            }

            if ((imgBytes == null || imgBytes.Length == 0) && !string.IsNullOrWhiteSpace(imgPath))
            {
                driveSettingsCache ??= await LoadPrintJewSettingPairsAsync(sqlDataAccess, companyId);
                imgBytes = TryLoadDrivePrintImageBytes(imgPath, driveSettingsCache);
            }

            if (imgBytes != null && imgBytes.Length > 0)
                imgPath = $"data:image/jpeg;base64,{Convert.ToBase64String(imgBytes)}";

            return (imgBytes, imgPath, driveSettingsCache);
        }
    }
}


using Dia_CoreAPI.DTOs.StockAccount;
using Dia_CoreAPI.Repositories.Interfaces.StockAccount;
using Dia_CoreAPI.Services.Interfaces.StockAccount;
using Dia_CoreAPI.Utilities;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;

namespace Dia_CoreAPI.Services.Classes.StockAccount
{
    public class JewStockMasterService : IJewStockMasterService
    {
        private readonly IJewStockMasterRepository _repository;
        private readonly IWebHostEnvironment _env;
        private readonly IHttpContextAccessor _httpContextAccessor;
        private readonly IConfiguration _configuration;

        public JewStockMasterService(
            IJewStockMasterRepository repository,
            IWebHostEnvironment env,
            IHttpContextAccessor httpContextAccessor,
            IConfiguration configuration)
        {
            _repository = repository;
            _env = env;
            _httpContextAccessor = httpContextAccessor;
            _configuration = configuration;
        }

        public async Task<int> CheckUserPermissionAsync(string userTypeId, string formName, string actionType, string companyId)
        {
            return await _repository.CheckUserPermissionAsync(userTypeId, formName, actionType, companyId);
        }

        public async Task<IEnumerable<JewStockMasterDto>> GetMountingStockAsync(string companyId, string whereClause = "")
        {
            return await _repository.GetMountingStockAsync(companyId, whereClause);
        }

        public async Task<IEnumerable<JewMetalMasterDto>> GetJewMetalMasterAsync(string companyId, string whereClause = "")
        {
            return await _repository.GetJewMetalMasterAsync(companyId, whereClause);
        }

        public async Task<IEnumerable<JewColorMasterDto>> GetJewColorMasterAsync(string companyId, string whereClause = "")
        {
            return await _repository.GetJewColorMasterAsync(companyId, whereClause);
        }

        public async Task<IEnumerable<GetJewPurityDto>> GetJewPurityAsync(string companyId,string metalType)
        {
            return await _repository.GetJewPurityAsync(companyId, metalType);
        }
        public async Task<double> GetPureRatioAsync(string companyId,string metalType,string metalPurity)
        {
            return await _repository.GetPureRatioAsync(companyId, metalType, metalPurity);
        }

        public async Task<AddMountingStockDto> GetAddMountingStockDataAsync(string companyId)
        {
            return await _repository.GetAddMountingStockDataAsync(companyId);
        }

        public async Task<List<JewCategoryDto>> GetJewCategoryMasterAsync(string companyId,string whereClause = "")
        {
            return await _repository.GetJewCategoryMasterAsync(companyId, whereClause);
        }

        public async Task<List<JewSubCategoryDto>> GetJewSubCategoryMasterAsync(string companyId, string whereClause = "")
        {
            return await _repository.GetJewSubCategoryMasterAsync(companyId, whereClause);
        }

        public async Task<List<SettingMasterDto>> GetJewSettingValueAsync(string companyId)
        {
            return await _repository.GetJewSettingValueAsync(companyId);
        }

        // Mounting-specific service methods
        public async Task<JewStockMasterDto?> GetMountingStockByIdAsync(int id, string companyId)
        {
            var data = await _repository.GetMountingStockByIdAsync(id, companyId);
            if (data != null)
                await ApplyDriveShareLinksAsync(data, companyId);
            return data;
        }

        public async Task<bool> CheckStockIdExistsAsync(string stockId, string companyId, int? excludeId = null)
        {
            return await _repository.CheckStockIdExistsAsync(stockId, companyId, excludeId);
        }

        public async Task<(bool success, string message)> SaveMountingStockAsync(JewStockMasterDto model, List<DiamondDetails> diamond, List<SettingDetails> setting, string actionType, string userTypeId, string companyId)
        {
            if (string.IsNullOrWhiteSpace(model.DesignID) && string.IsNullOrWhiteSpace(model.Stock_ID))
            {
                return (false, "Stock Name is required.");
            }

            if (model.JewCode == 0 && actionType == "insert")
            {
                // Check if stock ID already exists
                if (!string.IsNullOrWhiteSpace(model.Stock_ID))
                {
                    bool exists = await _repository.CheckStockIdExistsAsync(model.Stock_ID.Trim(), companyId);
                    if (exists)
                    {
                        return (false, "This Stock ID already exists. Please use a different Stock ID.");
                    }
                }

                // Check if UseMounting is already used
                if (!string.IsNullOrWhiteSpace(model.UseMounting))
                {
                    bool isUsed = await _repository.CheckMountingUsedAsync(model.UseMounting, companyId);
                    if (isUsed)
                    {
                        return (false, "This Mounting Lot No is already used in another stock.");
                    }
                }

                // Permission check AFTER validation (matching MVC FINAL logic)
                int permission = await _repository.CheckUserPermissionAsync(userTypeId, "Jew Stock Master", "insert", companyId);
                if (permission != 1)
                {
                    return (false, "You are not authorized to perform this task.");
                }
            }
            else if (actionType == "update")
            {
                // Check if stock ID already exists in another record
                if (!string.IsNullOrWhiteSpace(model.Stock_ID))
                {
                    bool exists = await _repository.CheckStockIdExistsAsync(model.Stock_ID.Trim(), companyId, model.JewCode);
                    if (exists)
                    {
                        return (false, "This Stock ID already exists. Please use a different Stock ID.");
                    }
                }

                // Check if UseMounting is already used by another stock
                if (!string.IsNullOrWhiteSpace(model.UseMounting)
                    && !string.Equals(model.UseMounting.Trim(), "Use Mounting", StringComparison.OrdinalIgnoreCase))
                {
                    bool isUsed = await _repository.CheckMountingUsedAsync(model.UseMounting.Trim(), companyId, model.JewCode);
                    if (isUsed)
                    {
                        return (false, "This Mounting Lot No is already used in another stock.");
                    }
                }

                // Permission check for update
                int permission = await _repository.CheckUserPermissionAsync(userTypeId, "Jew Stock Master", "edit", companyId);
                if (permission != 1)
                {
                    return (false, "You are not authorized to perform this task.");
                }
            }

            model.ImageBinary = ResolveImageBinary(model.ImagePath, model.ImageBinary);

            bool saveSuccess = await _repository.SaveMountingStockAsync(model, diamond, setting, actionType, companyId);
            if (saveSuccess)
            {
                string successMsg = actionType == "update" ? "Jewellery Stock record update successfully." : "Jewellery Stock record saved successfully.";
                return (true, successMsg);
            }
            return (false, $"Failed to {actionType} Jewellery Stock record.");
        }

        public async Task<(bool success, string message)> DeleteMountingStockMasterAsync(int id, string companyId)
        {
            bool deleteSuccess = await _repository.DeleteMountingStockMasterAsync(id, companyId);
            if (deleteSuccess)
            {
                return (true, "Record Deleted.");
            }
            return (false, "Record not found.");
        }

        public async Task<(bool success, string message, JewGridData? data)> AddMountingItemInGridAsync(AddJewLotNo item, List<JewDiamondDetails> existingGrid)
        {
            try
            {
                double totalCarats = 0;
                double totalAmount = 0;
                int totPcs = 0;

                float purRate = item.Rate != 0 ? item.Rate : 0;
                float back = item.Back != 0 ? item.Back : 0;
                double issueCarats = item.IssueCarats;

                if (issueCarats <= 0)
                {
                    return (false, "Carat is invalid.", null);
                }

                if (purRate == 0 && back == 0)
                {
                    return (false, "Rate and Discount both can not be 0.", null);
                }

                if (purRate != 0 && issueCarats != 0)
                {
                    back = (float)(((purRate * 100) / issueCarats) - 100);
                }

                var jewDiamond = new JewDiamondDetails
                {
                    Category = item.Category,
                    LotNo = item.LotNo,
                    Shape = item.ShapeId,
                    Size = item.SizeId,
                    Color = item.ColorId,
                    Clarity = item.ClarityId,
                    Sieve = item.SieveId,
                    Pcs = item.Pcs,
                    IssueCarats = item.IssueCarats,
                    Rate = purRate,
                    Amount = item.Amount,
                    Cert = item.Cert
                };

                var jewExcel = existingGrid ?? new List<JewDiamondDetails>();

                bool isEdit = item.editIndex >= 0 && item.editIndex < jewExcel.Count;
                if (isEdit)
                {
                    jewExcel[item.editIndex] = jewDiamond;
                }
                else
                {
                    jewExcel.Add(jewDiamond);
                }

                foreach (var gridItem in jewExcel)
                {
                    totPcs += gridItem.Pcs;
                    totalCarats += gridItem.IssueCarats;
                    totalAmount += gridItem.Amount;
                }

                var gridData = new JewGridData
                {
                    TotalCarats = Math.Round(totalCarats, 3),
                    TotalAmount = Math.Round(totalAmount, 2),
                    TotalPcs = totPcs,
                    ExcelData = jewExcel,
                    IsEdit = isEdit
                };

                return (true, "Item added successfully.", gridData);
            }
            catch (Exception ex)
            {
                return (false, "Error: " + ex.Message, null);
            }
        }

        public async Task<(bool success, string message, JewGridData? data)> DeleteMountingItemFromGridAsync(int index, List<JewDiamondDetails> existingGrid)
        {
            if (existingGrid == null)
            {
                return (false, "Data not found or session expired. Please reload the page.", null);
            }

            if (index < 0 || index >= existingGrid.Count)
            {
                return (false, "Invalid index provided.", null);
            }

            existingGrid.RemoveAt(index);

            double totalCarats = 0;
            double totalAmount = 0;
            int totPcs = 0;

            foreach (var item in existingGrid)
            {
                totPcs += item.Pcs;
                totalCarats += item.IssueCarats;
                totalAmount += item.Amount;
            }

            var gridData = new JewGridData
            {
                TotalCarats = Math.Round(totalCarats, 3),
                TotalAmount = Math.Round(totalAmount, 2),
                TotalPcs = totPcs,
                ExcelData = existingGrid
            };

            return (true, "Item removed successfully.", gridData);
        }

        public async Task<string> GetNextMountingStockIdAsync(string designId, string companyId)
        {
            return await _repository.GetNextMountingStockIdAsync(designId, companyId);
        }

        public async Task<IEnumerable<BasicDataDto>> GetMountingStockDropdownAsync(string category, string actionType, string companyId, string? currentMounting = null)
        {
            return await _repository.GetMountingStockDropdownAsync(category, actionType, companyId, currentMounting);
        }

        public async Task<IEnumerable<BasicDataDto>> GetAllLotNoListAllAsync(string searchby, string stoneType, string companyId)
        {
            return await _repository.GetAllLotNoListAllAsync(searchby, stoneType, companyId);
        }

        public async Task<(JewStockMasterDto? data, List<DiamondDetails> diamondList)> GetAllMountingDetailsAsync(int id, string companyId)
        {
            var result = await _repository.GetAllMountingDetailsAsync(id, companyId);
            if (result.data != null)
                await ApplyDriveShareLinksAsync(result.data, companyId);
            return result;
        }

        /// <summary>
        /// Fills ImageDriveLinks / VideoDriveLinks for API response.
        /// Does not change ImagePath / VideoPath (DB file names stay as stored).
        /// </summary>
        public async Task ApplyDriveShareLinksAsync(JewStockMasterDto dto, string companyId)
        {
            if (dto == null) return;
            // Fast path: skip SettingMaster query & Drive lookups when no media paths are stored
            if (string.IsNullOrWhiteSpace(dto.ImagePath) && string.IsNullOrWhiteSpace(dto.VideoPath))
            {
                dto.ImageDriveLinks = new List<string>();
                dto.VideoDriveLinks = new List<string>();
                return;
            }
            try
            {
                var settings = await GetJewSettingValueAsync(companyId);
                var pairs = (settings ?? new List<SettingMasterDto>())
                    .Select(s => new KeyValuePair<string, string?>(s.Name ?? "", s.Value));

                string imgSetting;
                string? imgFolder = GoogleDriveHelper.ResolveFolderIdFromSettings(pairs, false, out imgSetting);
                dto.ImageDriveLinks = GoogleDriveHelper.ResolvePathsToShareLinks(imgFolder, dto.ImagePath, imgSetting, useImageCdn: true)
                    ?? new List<string>();

                string vidSetting;
                string? vidFolder = GoogleDriveHelper.ResolveFolderIdFromSettings(pairs, true, out vidSetting);
                // Option B: full HTTP API stream URL (never Drive /preview, never lh3 image CDN)
                string? apiBase = GoogleDriveHelper.ResolvePublicApiBaseUrl(
                    _httpContextAccessor.HttpContext?.Request, _configuration);
                var videoLinks = GoogleDriveHelper.ResolvePathsToShareLinks(
                    vidFolder, dto.VideoPath, vidSetting,
                    useImageCdn: false, useVideoPreview: true, apiBaseUrl: apiBase);
                // Video fallback: resolve from image folder if video folder miss
                if ((videoLinks == null || videoLinks.Count == 0)
                    && !string.IsNullOrWhiteSpace(dto.VideoPath)
                    && !string.IsNullOrWhiteSpace(imgFolder))
                {
                    videoLinks = GoogleDriveHelper.ResolvePathsToShareLinks(
                        imgFolder, dto.VideoPath, imgSetting,
                        useImageCdn: false, useVideoPreview: true, apiBaseUrl: apiBase);
                }
                dto.VideoDriveLinks = videoLinks ?? new List<string>();
            }
            catch
            {
                // Leave drive link fields empty if Setting Master / Drive unavailable
            }
        }

        public async Task<List<LotNoDataJew>> GetJewLotNoDataAsync(string lotNo, string companyId)
        {
            return await _repository.GetJewLotNoDataAsync(lotNo, companyId);
        }

        /// <summary>
        /// Same as MVC SaveMountingStock: read file bytes from ImagePath on server disk.
        /// Skip Google Drive / http(s) paths — store path only (ImageBinary empty).
        /// </summary>
        private byte[] ResolveImageBinary(string? imagePath, byte[]? existingBinary)
        {
            if (string.IsNullOrWhiteSpace(imagePath))
            {
                return existingBinary ?? Array.Empty<byte>();
            }

            try
            {
                // Primary path only when pipe/semicolon-separated (MVC GetPrimaryImagePath)
                string trimmed = imagePath.Trim().Replace('\\', '/');
                var primary = trimmed.Split(new[] { '|', ';' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(p => p.Trim())
                    .FirstOrDefault(p => !string.IsNullOrWhiteSpace(p)) ?? trimmed;

                if (primary.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                    || primary.Contains("drive.google.com", StringComparison.OrdinalIgnoreCase)
                    || primary.Contains("googleusercontent.com", StringComparison.OrdinalIgnoreCase)
                    || LooksLikeDriveFileName(primary))
                {
                    return Array.Empty<byte>();
                }

                if (trimmed.StartsWith("~/", StringComparison.Ordinal))
                {
                    trimmed = trimmed[2..];
                }
                else
                {
                    trimmed = primary;
                }

                var candidates = new List<string>();

                if (Path.IsPathRooted(trimmed))
                {
                    candidates.Add(trimmed);
                }
                else
                {
                    if (!string.IsNullOrEmpty(_env.WebRootPath))
                    {
                        candidates.Add(Path.Combine(_env.WebRootPath, trimmed.TrimStart('/')));
                    }

                    if (!string.IsNullOrEmpty(_env.ContentRootPath))
                    {
                        candidates.Add(Path.Combine(_env.ContentRootPath, trimmed.TrimStart('/')));
                    }
                }

                foreach (var fullPath in candidates.Distinct())
                {
                    if (File.Exists(fullPath))
                    {
                        return File.ReadAllBytes(fullPath);
                    }
                }

                // MVC Server.MapPath("/JewelleryPhotos/...") resolves under application root.
                if (trimmed.StartsWith("/JewelleryPhotos/", StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrEmpty(_env.ContentRootPath))
                {
                    var mvcStylePath = Path.Combine(
                        _env.ContentRootPath,
                        "JewelleryPhotos",
                        trimmed["/JewelleryPhotos/".Length..].Replace('/', Path.DirectorySeparatorChar));
                    if (File.Exists(mvcStylePath))
                    {
                        return File.ReadAllBytes(mvcStylePath);
                    }
                }
            }
            catch
            {
                // Fall through to existing/empty binary.
            }

            return existingBinary ?? Array.Empty<byte>();
        }

        private static bool LooksLikeDriveFileName(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return false;
            var val = value.Trim();
            if (val.StartsWith("http", StringComparison.OrdinalIgnoreCase) || val.Contains('/') || val.Contains('\\'))
                return false;
            return System.Text.RegularExpressions.Regex.IsMatch(
                val,
                @"\.(png|jpe?g|gif|bmp|webp|mp4|mov|avi|mkv|webm|pdf)$",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        }
    }
}

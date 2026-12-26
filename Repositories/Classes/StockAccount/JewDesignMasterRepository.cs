using Dia_CoreAPI.DataAccess;
using Dia_CoreAPI.DTOs.Masters;
using Dia_CoreAPI.DTOs.StockAccount;
using Dia_CoreAPI.Repositories.Interfaces.StockAccount;
using Dia_CoreAPI.Utilities;

namespace Dia_CoreAPI.Repositories.Classes.StockAccount
{
    public class JewDesignMasterRepository : IJewDesignMasterRepository
    {
        private readonly ISqlDataAccess _sqlDataAccess;

        public JewDesignMasterRepository(ISqlDataAccess sqlDataAccess)
        {
            _sqlDataAccess = sqlDataAccess;
        }

        public async Task<int> CheckUserPermissionAsync(
            string userTypeId,
            string formName,
            string actionType,
            string companyId)
        {
            string where = actionType switch
            {
                "insert" => " InsertData = 1 ",
                "edit" => " EditData = 1 ",
                "delete" => " DeleteData = 1 ",
                "navigate" => " NavigateData = 1 ",
                "select" => " SelectData = 1 ",
                _ => string.Empty
            };

            var parameters = new Dictionary<string, object>
            {
                { "@UserTypeId", "'" + userTypeId + "'" },
                { "@FormName", "'" + formName + "'" },
                { "@Where", where }
            };

            var result = await _sqlDataAccess.SelectDataFromSP<PermissionCheck>("GetUserPermission", parameters, companyId);
            return result.Count();
        }

        public async Task<IEnumerable<JewDesignMasterDto>> GetJewDesignListAsync(string companyId, string whereClause = "")
        {
            var param = new Dictionary<string, object>
            {
                { "@Type", "JewDesign" },
                { "@Where", whereClause }
            };

            return await _sqlDataAccess.SelectDataFromSP<JewDesignMasterDto>("GetALLMasterList", param, companyId);
        }

        public async Task<JewDesignMasterDto?> GetJewDesignByIdAsync(long id, string companyId)
        {
            var param = new Dictionary<string, object>
            {
                { "@Type", "JewDesign" },
                { "@Where", $" AND ID = {id} " }
            };

            return await _sqlDataAccess.SelectDataFromSPSingle<JewDesignMasterDto>("GetALLMasterList", param, companyId);
        }

        public async Task<(JewDesignMasterDto? data, List<DiamondDetails> diamondList, List<SettingDetails> settingList)> GetJewDesignDetailsAsync(long id, string companyId)
        {
            var masterParam = new Dictionary<string, object>
            {
                { "@Type", "JewDesign" },
                { "@Where", $" AND ID = {id} " }
            };

            var diamondParam = new Dictionary<string, object>
            {
                { "@Type", "GetJewDiamondDetails" },
                { "@Where", $" AND JewCode = {id} " }
            };

            var settingParam = new Dictionary<string, object>
            {
                { "@Type", "GetJewSettingDetails" },
                { "@Where", $" AND JewCode = {id} " }
            };

            var masterTask = _sqlDataAccess.SelectDataFromSPSingle<JewDesignMasterDto>("GetALLMasterList", masterParam, companyId);
            var diamondTask = _sqlDataAccess.SelectDataFromSP<GetJewDiamond>("GetALLMasterList", diamondParam, companyId);
            var settingTask = _sqlDataAccess.SelectDataFromSP<GetJewSetting>("GetALLMasterList", settingParam, companyId);

            await Task.WhenAll(masterTask, diamondTask, settingTask);

            var data = masterTask.Result;
            if (data != null && data.SettingCharges == 0 && data.TotalSettingCharges != 0)
            {
                data.SettingCharges = data.TotalSettingCharges;
            }

            var diamondList = diamondTask.Result.Select(row => new DiamondDetails
            {
                StockID = row.DiamondLotNo ?? string.Empty,
                Type = row.DiamondType ?? string.Empty,
                Shape = row.DiamondShape ?? string.Empty,
                Size = row.DiamondSize ?? string.Empty,
                Sieve = row.DiamondSieve ?? string.Empty,
                Color = row.DiamondColor ?? string.Empty,
                Clarity = row.DiamondClarity ?? string.Empty,
                Pcs = row.DiamondPcs,
                Carat = row.DiamondCarat,
                Price = row.DiamondPrice,
                Amount = row.DiamondAmount,
                Lab = row.DiamondLab ?? string.Empty
            }).ToList();

            var settingList = settingTask.Result.Select(row => new SettingDetails
            {
                Type = row.Type ?? string.Empty,
                Shape = row.Shape ?? string.Empty,
                Size = row.Size ?? string.Empty,
                Pcs = row.Pcs,
                SettingType = row.SettingType ?? string.Empty,
                Price = row.Price,
                Amount = row.Amount
            }).ToList();

            return (data, diamondList, settingList);
        }

        public async Task<bool> CheckDesignIdExistsAsync(string designId, string companyId, long? excludeId = null)
        {
            if (string.IsNullOrWhiteSpace(designId))
                return false;

            var safeDesignId = designId.Trim().Replace("'", "''");
            string where = $" AND DesignID = '{safeDesignId}' AND CompanyID = {int.Parse(companyId)} ";
            if (excludeId.HasValue && excludeId.Value > 0)
            {
                where += $" AND ID != {excludeId.Value} ";
            }

            var param = new Dictionary<string, object>
            {
                { "@Type", "JewDesign" },
                { "@Where", where }
            };

            var existing = await _sqlDataAccess.SelectDataFromSPSingle<JewDesignMasterDto>("GetALLMasterList", param, companyId);
            return existing != null;
        }

        public async Task<bool> SaveJewDesignAsync(
            JewDesignMasterDto model,
            List<DiamondDetails> diamond,
            List<SettingDetails> setting,
            string actionType,
            string companyId)
        {
            int parsedJewSize = int.TryParse(model.JewSize?.Trim(), out int sz) ? sz : 0;
            int parsedCompanyId = int.Parse(companyId);

            var param = new Dictionary<string, object>
            {
                { "@id", (int)model.ID },
                { "@DesignId", model.DesignID?.Trim() ?? string.Empty },
                { "@DesignName", model.DesignName?.Trim() ?? string.Empty },
                { "@DesignPriority", model.DesignPriority },
                { "@CreatedBy", model.CreatedBy ?? string.Empty },
                { "@ModifyBy", model.ModifyBy ?? string.Empty },
                { "@CompanyID", parsedCompanyId },
                { "@Category", model.Category ?? string.Empty },
                { "@SubCategory", model.SubCategory ?? string.Empty },
                { "@JewSize", parsedJewSize },
                { "@MetalType", model.MetalType ?? string.Empty },
                { "@Color", model.Color ?? string.Empty },
                { "@Purity", model.Purity ?? string.Empty },
                { "@PureRatio", model.PureRatio },
                { "@GrossWeight", model.GrossWeight },
                { "@NetWeight", model.NetWeight },
                { "@MetalPriceGm", model.MetalPriceGm },
                { "@MakingType", model.MakingType ?? string.Empty },
                { "@MakingRate", model.MakingRate },
                { "@MakingCharges", model.MakingCharges },
                { "@TotalSettingCharges", model.SettingCharges != 0 ? model.SettingCharges : model.TotalSettingCharges },
                { "@HandlingChargesPerCarat", model.HandlingChargesPerCarat },
                { "@HandlingCarat", model.HandlingCarat },
                { "@TotalHandlingCharges", model.TotalHandlingCharges },
                { "@JewCertificate", model.JewelleryCertificate ?? string.Empty },
                { "@JewelleryCerNo", model.JewelleryCerNo ?? string.Empty },
                { "@CertificateCharges", model.TotalCertificateCharges },
                { "@OtherCharges", model.OtherCharges },
                { "@HallmarkCharges", model.HallmarkCharges },
                { "@Totmetalamount", Math.Round(model.TotalMetalAmount, 2) },
                { "@TotDiamondamt", Math.Round(model.TotalDiamondAmount, 2) },
                { "@TotDiamondCarat", model.TotalDiamondCarat },
                { "@TotStoneCarat", model.TotalStoneCarat },
                { "@TotStoneAmount", Math.Round(model.TotalStoneAmount, 2) },
                { "@TotMakingCharges", Math.Round(model.TotalMakingCharges, 2) },
                { "@ImagePath", model.ImagePath ?? string.Empty },
                { "@VideoPath", model.VideoPath ?? string.Empty },
                { "@CertPath", model.CertPath ?? string.Empty },
                { "@finalamount", Math.Round(model.FinalAmount, 2) },
                { "@DiamondQty", model.TotalDiamondQty },
                { "@StoneQty", model.TotalStoneQty },
                { "@Description", model.Description ?? string.Empty },
                { "@ActionType", actionType }
            };

            int result = await _sqlDataAccess.ExecuteSP("SP_JewDesignMaster", param, companyId);
            if (result <= 0)
                return false;

            long jewCode = actionType == "insert"
                ? await GetMaxJewCodeAsync(companyId)
                : model.ID;

            if (actionType == "update")
            {
                await DeleteChildDetailsAsync(jewCode, companyId);
            }

            if (diamond != null && diamond.Count > 0)
            {
                string caratFormat = await CaratFormatHelper.GetCaratFormatAsync(_sqlDataAccess, companyId);
                foreach (var dm in diamond)
                {
                    var safeLot = (dm.StockID ?? string.Empty).Replace("'", "''");
                    string itemCode = await GetMaxItemCodeAsync($" AND LotNo = '{safeLot}'", companyId);
                    int maxItemCode = int.TryParse(itemCode, out int code) ? code : 0;

                    var dmParam = new Dictionary<string, object>
                    {
                        { "@designid", model.DesignID?.Trim() ?? string.Empty },
                        { "@jewcode", jewCode },
                        { "@diamonditemcode", maxItemCode },
                        { "@stockid", dm.StockID ?? string.Empty },
                        { "@type", dm.Type ?? string.Empty },
                        { "@shape", dm.Shape ?? string.Empty },
                        { "@size", dm.Size ?? string.Empty },
                        { "@sieve", dm.Sieve ?? string.Empty },
                        { "@color", dm.Color ?? string.Empty },
                        { "@clarity", dm.Clarity ?? string.Empty },
                        { "@pcs", dm.Pcs },
                        { "@carat", CaratFormatHelper.TruncateDouble(dm.Carat, caratFormat) },
                        { "@price", dm.Price },
                        { "@amount", Math.Round(dm.Amount, 2) },
                        { "@lab", dm.Lab ?? string.Empty },
                        { "@CompanyID", parsedCompanyId },
                        { "@ActionType", "InsertDiamond" }
                    };

                    await _sqlDataAccess.ExecuteSP("SP_DiamondDetails", dmParam, companyId);
                }
            }

            if (setting != null && setting.Count > 0)
            {
                foreach (var st in setting)
                {
                    var stParam = new Dictionary<string, object>
                    {
                        { "@designid", model.DesignID?.Trim() ?? string.Empty },
                        { "@jewcode", jewCode },
                        { "@type", st.Type ?? string.Empty },
                        { "@shape", st.Shape ?? string.Empty },
                        { "@size", st.Size ?? string.Empty },
                        { "@pcs", st.Pcs },
                        { "@settingtype", st.SettingType ?? string.Empty },
                        { "@price", st.Price },
                        { "@amount", Math.Round(st.Amount, 2) },
                        { "@CompanyID", parsedCompanyId },
                        { "@ActionType", "InsertSetting" }
                    };

                    await _sqlDataAccess.ExecuteSP("SP_SettingDetails", stParam, companyId);
                }
            }

            return true;
        }

        public async Task<bool> DeleteJewDesignAsync(long id, string companyId)
        {
            var existing = await GetJewDesignByIdAsync(id, companyId);
            if (existing == null)
                return false;

            var param = new Dictionary<string, object>
            {
                { "@ID", id },
                { "@ActionType", "deleteall" }
            };

            int result = await _sqlDataAccess.ExecuteSP("SP_DeleteJewDesign", param, companyId);
            return result > 0;
        }

        public async Task<List<JewDesignReportRowDto>> GetJewDesignReportAsync(JewDesignReportFilterDto filter, string companyId)
        {
            var whereParts = new List<string>();

            static string EscapeSql(string value) => value.Trim().Replace("'", "''");

            if (!string.IsNullOrWhiteSpace(filter?.DesignName))
                whereParts.Add($" AND (DesignName = '{EscapeSql(filter.DesignName)}' OR DesignID = '{EscapeSql(filter.DesignName)}')");

            if (!string.IsNullOrWhiteSpace(filter?.Category))
                whereParts.Add($" AND Category = '{EscapeSql(filter.Category)}'");

            if (!string.IsNullOrWhiteSpace(filter?.SubCategory))
                whereParts.Add($" AND SubCategory = '{EscapeSql(filter.SubCategory)}'");

            if (!string.IsNullOrWhiteSpace(filter?.MetalType))
                whereParts.Add($" AND MetalType = '{EscapeSql(filter.MetalType)}'");

            if (!string.IsNullOrWhiteSpace(filter?.Purity))
                whereParts.Add($" AND Purity = '{EscapeSql(filter.Purity)}'");

            if (!string.IsNullOrWhiteSpace(filter?.Color))
                whereParts.Add($" AND Color = '{EscapeSql(filter.Color)}'");

            string whereClause = string.Concat(whereParts);
            var designs = (await GetJewDesignListAsync(companyId, whereClause)).ToList();
            var mergedList = new List<JewDesignReportRowDto>();

            foreach (var design in designs)
            {
                var diamondParam = new Dictionary<string, object>
                {
                    { "@Type", "GetJewDiamondDetails" },
                    { "@Where", $" AND JewCode = {design.ID} " }
                };

                var jewDiamondData = (await _sqlDataAccess.SelectDataFromSP<GetJewDiamond>("GetALLMasterList", diamondParam, companyId)).ToList();
                float settingCharges = design.TotalSettingCharges != 0 ? design.TotalSettingCharges : design.SettingCharges;
                string displayDesignName = !string.IsNullOrWhiteSpace(design.DesignName)
                    ? design.DesignName
                    : (design.DesignID ?? string.Empty);

                if (jewDiamondData.Count > 0)
                {
                    var diamonds = jewDiamondData
                        .Where(d => string.Equals(d.DiamondType, "Natural Diamond", StringComparison.OrdinalIgnoreCase)
                                 || string.Equals(d.DiamondType, "Lab Grown Diamond", StringComparison.OrdinalIgnoreCase))
                        .ToList();

                    var stones = jewDiamondData
                        .Where(d => string.Equals(d.DiamondType, "Gem Stone", StringComparison.OrdinalIgnoreCase)
                                 || string.Equals(d.DiamondType, "Pearl", StringComparison.OrdinalIgnoreCase)
                                 || (!string.Equals(d.DiamondType, "Natural Diamond", StringComparison.OrdinalIgnoreCase)
                                     && !string.Equals(d.DiamondType, "Lab Grown Diamond", StringComparison.OrdinalIgnoreCase)))
                        .ToList();

                    int maxCount = Math.Max(diamonds.Count, stones.Count);

                    for (int i = 0; i < maxCount; i++)
                    {
                        var diamond = i < diamonds.Count ? diamonds[i] : null;
                        var stone = i < stones.Count ? stones[i] : null;
                        bool isFirst = i == 0;

                        mergedList.Add(new JewDesignReportRowDto
                        {
                            ID = design.ID,
                            DesignID = isFirst ? design.DesignID : null,
                            ImagePath = isFirst ? design.ImagePath : null,
                            DesignName = isFirst ? displayDesignName : null,
                            Category = isFirst ? design.Category : null,
                            SubCategory = isFirst ? design.SubCategory : null,
                            MetalType = isFirst ? design.MetalType : null,
                            Color = isFirst ? design.Color : null,
                            Purity = isFirst ? design.Purity : null,
                            GrossWeight = isFirst ? design.GrossWeight : 0d,
                            NetWeight = isFirst ? design.NetWeight : 0d,
                            Rate = isFirst ? design.MetalPriceGm : 0d,
                            TotalMetalAmount = isFirst ? design.TotalMetalAmount : 0d,
                            TotalStoneCarat = isFirst ? design.TotalStoneCarat : (double?)null,
                            TotalStoneAmount = isFirst ? design.TotalStoneAmount : (double?)null,
                            MakingCharges = isFirst ? design.MakingCharges : (float?)null,
                            TotalSettingCharges = isFirst ? settingCharges : (float?)null,
                            TotalHandlingCharges = isFirst ? design.TotalHandlingCharges : (float?)null,
                            TotalCertificateCharges = isFirst ? design.TotalCertificateCharges : (float?)null,
                            OtherCharges = isFirst ? design.OtherCharges : (float?)null,
                            HallmarkCharges = isFirst ? design.HallmarkCharges : (float?)null,
                            FinalAmount = isFirst ? design.FinalAmount : 0d,

                            DiamondStockID = diamond?.DiamondLotNo,
                            DiamondShape = diamond?.DiamondShape,
                            DiamondPcs = diamond?.DiamondPcs ?? 0,
                            DiamondCarat = diamond?.DiamondCarat ?? 0d,
                            DiamondPrice = diamond?.DiamondPrice ?? 0d,
                            DiamondAmount = diamond?.DiamondAmount ?? 0d,

                            StoneStockID = stone?.DiamondLotNo,
                            StonePcs = stone?.DiamondPcs ?? 0,
                            StoneCarat = stone?.DiamondCarat ?? 0d,
                            StonePrice = stone?.DiamondPrice ?? 0d,
                            StoneAmount = stone?.DiamondAmount ?? 0d
                        });
                    }
                }
                else
                {
                    mergedList.Add(new JewDesignReportRowDto
                    {
                        ID = design.ID,
                        DesignID = design.DesignID,
                        ImagePath = design.ImagePath,
                        DesignName = displayDesignName,
                        Category = design.Category,
                        SubCategory = design.SubCategory,
                        MetalType = design.MetalType,
                        Color = design.Color,
                        Purity = design.Purity,
                        GrossWeight = design.GrossWeight,
                        NetWeight = design.NetWeight,
                        Rate = design.MetalPriceGm,
                        TotalMetalAmount = design.TotalMetalAmount,
                        TotalStoneCarat = design.TotalStoneCarat,
                        TotalStoneAmount = design.TotalStoneAmount,
                        MakingCharges = design.MakingCharges,
                        TotalSettingCharges = settingCharges,
                        TotalHandlingCharges = design.TotalHandlingCharges,
                        TotalCertificateCharges = design.TotalCertificateCharges,
                        OtherCharges = design.OtherCharges,
                        HallmarkCharges = design.HallmarkCharges,
                        FinalAmount = design.FinalAmount
                    });
                }
            }

            return mergedList;
        }

        private async Task<long> GetMaxJewCodeAsync(string companyId)
        {
            var param = new Dictionary<string, object>
            {
                { "@Type", "JewCode" },
                { "@Where", string.Empty }
            };

            var result = await _sqlDataAccess.SelectDataFromSPSingle<string>("GetAllCommonData", param, companyId);
            return long.TryParse(result, out long code) ? code : 0;
        }

        private async Task<string> GetMaxItemCodeAsync(string whereClause, string companyId)
        {
            var param = new Dictionary<string, object>
            {
                { "@Type", "ItemCode" },
                { "@Where", whereClause }
            };

            var result = await _sqlDataAccess.SelectDataFromSPSingle<string>("GetAllCommonData", param, companyId);
            return result ?? "0";
        }

        private async Task DeleteChildDetailsAsync(long jewCode, string companyId)
        {
            var param = new Dictionary<string, object>
            {
                { "@ID", jewCode },
                { "@ActionType", "deleteboth" }
            };

            await _sqlDataAccess.ExecuteSP("SP_DeleteJewDesign", param, companyId);
        }
    }
}


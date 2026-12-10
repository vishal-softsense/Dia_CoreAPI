using Dia_CoreAPI.DTOs.Parcel.Parcel_Reports;
using Dia_CoreAPI.DTOs.Solitaires.Solitaires_Reports;
using Dia_CoreAPI.DTOs.StockAccount;
using Dia_CoreAPI.Repositories.Interfaces.Parcel.Parcel_Reports;
using Dia_CoreAPI.Services.Interfaces.Parcel.Parcel_Reports;
using Dia_CoreAPI.Utilities;

namespace Dia_CoreAPI.Services.Classes.Parcel.Parcel_Reports
{
    public class ParcelStockSearchReportService : IParcelStockSearchReportService
    {
        private readonly IParcelStockSearchReportRepository _repository;

        public ParcelStockSearchReportService(IParcelStockSearchReportRepository repository)
        {
            _repository = repository;
        }

        #region Permission

        public async Task<int> CheckUserPermissionAsync(
            string userTypeId,
            string formName,
            string actionType,
            string companyId)
        {
            return await _repository.CheckUserPermissionAsync(
                userTypeId,
                formName,
                actionType,
                companyId);
        }

        #endregion

        #region Load Report

        public async Task<ParcelStockSearchReportFilterDto> LoadReportDataAsync(string companyId)
        {
            var data = await _repository.GetParcelStockSearchDropdownAsync(companyId);

            return new ParcelStockSearchReportFilterDto
            {
                Currency      = data.Where(x => x.Type == "Currency").Select(x => x.Name).ToList(),
                ShapeGroup    = data.Where(x => x.Type == "ShapeGroup").Select(x => x.Name).ToList(),
                Shape         = data.Where(x => x.Type == "Shape").Select(x => x.Name).ToList(),
                ColorGroup    = data.Where(x => x.Type == "ColorGroup").Select(x => x.Name).ToList(),
                Color         = data.Where(x => x.Type == "Color").Select(x => x.Name).ToList(),
                Size          = data.Where(x => x.Type == "Size").Select(x => x.Name).ToList(),
                Clarity       = data.Where(x => x.Type == "Clarity").Select(x => x.Name).ToList(),
                Proportion    = data.Where(x => x.Type == "Proportion").Select(x => x.Name).ToList(),
                Polish        = data.Where(x => x.Type == "Polish").Select(x => x.Name).ToList(),
                Symmetry      = data.Where(x => x.Type == "Symmetry").Select(x => x.Name).ToList(),
                LAB           = data.Where(x => x.Type == "LAB").Select(x => x.Name).ToList(),
                Rough         = data.Where(x => x.Type == "Rough").Select(x => x.Name).ToList(),
                HA            = data.Where(x => x.Type == "HA").Select(x => x.Name).ToList(),
                Location      = data.Where(x => x.Type == "Location").Select(x => x.Name).ToList(),
                Fluorescence  = data.Where(x => x.Type == "Fluorescence").Select(x => x.Name).ToList(),
                Milky         = data.Where(x => x.Type == "Milky").Select(x => x.Name).ToList(),
                Luster        = data.Where(x => x.Type == "Luster").Select(x => x.Name).ToList(),
                Natts         = data.Where(x => x.Type == "Natts").Select(x => x.Name).ToList(),
                Shade         = data.Where(x => x.Type == "Shade").Select(x => x.Name).ToList(),
                FlColor       = data.Where(x => x.Type == "FlColor").Select(x => x.Name).ToList(),
                ItemGroup     = data.Where(x => x.Type == "ItemGroup").Select(x => x.Name).ToList(),
                Pair          = data.Where(x => x.Type == "Pair").Select(x => x.Name).ToList(),
                City          = data.Where(x => x.Type == "City").Select(x => x.Name).ToList(),
                State         = data.Where(x => x.Type == "State").Select(x => x.Name).ToList(),
                Country       = data.Where(x => x.Type == "Country").Select(x => x.Name).ToList(),
                BoxName       = data.Where(x => x.Type == "BoxName").Select(x => x.Name).ToList(),
                Sieve         = data.Where(x => x.Type == "Sieve").Select(x => x.Name).ToList(),
                Category      = data.Where(x => string.Equals(x.Type, "Category", StringComparison.OrdinalIgnoreCase)).Select(x => string.IsNullOrWhiteSpace(x.ID) ? x.Name : x.ID).ToList(),
                Instruction   = new List<string> { "Polished", "Makeble", "Rough" },
                ProductType   = data.Where(x => string.Equals(x.Type, "ProductType", StringComparison.OrdinalIgnoreCase)).Select(x => string.IsNullOrWhiteSpace(x.ID) ? x.Name : x.ID).ToList()
            };
        }

        #endregion

        #region Dropdown (raw list for dropdowns endpoint)

        public async Task<List<BasicDataDto>> GetStockSearchDropdownAsync(string companyId)
        {
            return await _repository.GetParcelStockSearchDropdownAsync(companyId);
        }

        #endregion

        #region Report

        public async Task<List<ParcelStockrpt>> GetParcelStockSearchReportAsync(
            ParcelStockSearchReportFilterDto filter,
            string companyId)
        {
            // Validate date; fall back to today if missing or invalid
            string date = string.IsNullOrWhiteSpace(filter.Date) || !DateTime.TryParse(filter.Date, out _)
                ? DateTime.Now.ToString("yyyy-MM-dd")
                : filter.Date;

            string where     = BuildWhere(filter);
            string askingQry = BuildAskingQuery(filter);

            return await _repository.GetParcelStockSearchDataAsync(date, where, askingQry, companyId);
        }

        #endregion

        #region Private Helpers

        private string BuildWhere(ParcelStockSearchReportFilterDto filter)
            => ParcelStockFilterHelper.BuildWhere(filter);

        private string BuildAskingQuery(ParcelStockSearchReportFilterDto filter)
        {
            if (filter.BackPer != 0)
                return $" Rapa+(Rapa*({filter.BackPer})/100) AS AskingRate,(Rapa+(Rapa*({filter.BackPer})/100)) * Round((CONVERT(decimal(9,3),TotCarats + MemoIn)),3,1) AS AskingAmount,{filter.BackPer} As AskingBack ";

            if (filter.BackPlusMinus != 0)
                return $" Rapa+(Rapa*(ViewStockReport.Back+{filter.BackPlusMinus})/100) AS AskingRate,(Rapa+(Rapa*(ViewStockReport.Back+{filter.BackPlusMinus})/100)) * Round((CONVERT(decimal(9,3),TotCarats + MemoIn)),3,1) AS AskingAmount,ViewStockReport.Back+{filter.BackPlusMinus} As AskingBack ";

            if (filter.RatePer != 0)
                return $" (ROUND(((Rate+(Rate*({filter.RatePer})/100))/10)+.49,0))*10 AS AskingRate,(ROUND(((Rate+(Rate*({filter.RatePer})/100))/10)+.49,0))*10 * Round((CONVERT(decimal(9,3),TotCarats + MemoIn)),3,1) AS AskingAmount,CASE WHEN Rapa = 0 OR Rapa IS NULL THEN 0 ELSE (ROUND(((Rate+(Rate*({filter.RatePer})/100))/10)+.49,0))*10 * 100 / Rapa - 100 END AS AskingBack ";

            if (filter.RatePlusMinus != 0)
                return $" Rate+{filter.RatePlusMinus} AS AskingRate,((Rate+{filter.RatePlusMinus}) * Round((CONVERT(decimal(9,3),TotCarats + MemoIn)),3,1)) AS AskingAmount,CASE WHEN Rapa = 0 OR Rapa IS NULL THEN 0 ELSE ((((Rate+{filter.RatePlusMinus})*100)/Rapa)-100) END As AskingBack ";

            return " Rate AS AskingRate,Back As AskingBack,Round((CONVERT(decimal(18,2),Round((CONVERT(decimal(18,3),TotCarats + MemoIn)),3,1) * ISNULL(Rate,0))),2,1) AS AskingAmount ";
        }

        #endregion

        public async Task<IEnumerable<BasicDataDto>> GetParcelLotNoListAsync(string searchby, string companyId)
        {
            return await _repository.GetParcelLotNoListAsync(searchby, companyId);
        }

        public async Task<bool> UpdateLocationAsync(ParcelStockLocationUpdateDTO dto, string companyId)
        {
            return await _repository.UpdateLocationAsync(dto, companyId);
        }

        public async Task<bool> UpdateBoxAndGroupAsync(ParcelStockBoxGroupUpdateDTO dto, string companyId)
        {
            return await _repository.UpdateBoxAndGroupAsync(dto, companyId);
        }

        public async Task<ParcelStockEmailSettingsDTO> GetEmailSettingsAsync(string companyId)
        {
            return await _repository.GetEmailSettingsAsync(companyId);
        }

        public async Task<bool> SendStockListEmailAsync(SendParcelStockEmailDTO dto, string companyId)
        {
            return await _repository.SendStockListEmailAsync(dto, companyId);
        }
    }
}
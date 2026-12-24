using System.Collections.Generic;
using System.Threading.Tasks;
using Dia_CoreAPI.DTOs.Jewellery.JewelleryReports;
using Dia_CoreAPI.DTOs.StockAccount;

namespace Dia_CoreAPI.Services.Interfaces.Jewellery.JewelleryReports
{
    public interface IJewelleryQuotationReportService
    {
        Task<int> CheckUserPermissionAsync(string userTypeId, string formName, string actionType, string companyId);
        Task<IEnumerable<JewelleryStockSearchResponseDto>> GetJewelleryQuotationReportAsync(JewelleryStockSearchFilterDto filter, string companyId);
        Task<JewelleryStockDropdownsDto> GetJewelleryQuotationDropdownsAsync(string companyId);
        Task<IEnumerable<BasicDataDto>> GetStockIdsAsync(string searchText, string companyId);
    }
}

using System.Collections.Generic;
using System.Threading.Tasks;
using Dia_CoreAPI.DTOs.Jewellery.JewelleryTransaction;

namespace Dia_CoreAPI.Repositories.Interfaces.Jewellery.JewelleryTransaction
{
    public interface IJewelleryQuotationRepository
    {
        Task<int> CheckUserPermissionAsync(string userTypeId, string formName, string actionType, string companyId);
        Task<List<JewelleryQuotationInvListDto>> GetListAsync(int pageNo, string companyId);
        Task<JewelleryQuotationPageDataDto> GetPageDataAsync(string companyId);
        Task<JewelleryQuotationDetailDto?> GetDetailAsync(int id, string companyId);
        Task<List<JewelleryQuotationStockOptionDto>> SearchStockAsync(string searchBy, string companyId);
        Task<List<JewelleryQuotationLotDetailDto>> GetLotDetailAsync(string lotNo, float sBaseRate, int curCode, string companyId);
        Task<List<JewelleryQuotationItemRateDto>> GetItemRatesAsync(string stockId, string companyId);
        Task<JewelleryQuotationGridViewDto> GetItemFromListAsync(JewelleryQuotationGetItemFromListRequest request, string companyId);
        Task<(bool Success, string Message)> AddAsync(JewelleryQuotationSaveRequest request, string userId, string companyId);
        Task<(bool Success, string Message)> EditAsync(JewelleryQuotationSaveRequest request, string userId, string companyId);
        Task<(bool Success, string Message)> DeleteAsync(int id, string userId, string companyId);
        Task<JewelleryPurchasePrintViewDto?> GetPrintViewAsync(string invNo, string companyId);
    }
}

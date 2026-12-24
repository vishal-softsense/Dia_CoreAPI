using System.Collections.Generic;
using System.Threading.Tasks;
using Dia_CoreAPI.DTOs.Jewellery.JewelleryTransaction;
using Dia_CoreAPI.Repositories.Interfaces.Jewellery.JewelleryTransaction;
using Dia_CoreAPI.Services.Interfaces.Jewellery.JewelleryTransaction;

namespace Dia_CoreAPI.Services.Classes.Jewellery.JewelleryTransaction
{
    public class JewelleryQuotationService : IJewelleryQuotationService
    {
        private readonly IJewelleryQuotationRepository _repository;

        public JewelleryQuotationService(IJewelleryQuotationRepository repository)
        {
            _repository = repository;
        }

        public Task<int> CheckUserPermissionAsync(string userTypeId, string formName, string actionType, string companyId)
            => _repository.CheckUserPermissionAsync(userTypeId, formName, actionType, companyId);

        public Task<List<JewelleryQuotationInvListDto>> GetListAsync(string companyId)
            => _repository.GetListAsync(1, companyId);

        public Task<JewelleryQuotationPageDataDto> GetPageDataAsync(string companyId)
            => _repository.GetPageDataAsync(companyId);

        public Task<JewelleryQuotationDetailDto?> GetDetailAsync(int id, string companyId)
            => _repository.GetDetailAsync(id, companyId);

        public Task<List<JewelleryQuotationStockOptionDto>> SearchStockAsync(string searchBy, string companyId)
            => _repository.SearchStockAsync(searchBy, companyId);

        public Task<List<JewelleryQuotationLotDetailDto>> GetLotDetailAsync(string lotNo, float sBaseRate, int curCode, string companyId)
            => _repository.GetLotDetailAsync(lotNo, sBaseRate, curCode, companyId);

        public Task<List<JewelleryQuotationItemRateDto>> GetItemRatesAsync(string stockId, string companyId)
            => _repository.GetItemRatesAsync(stockId, companyId);

        public Task<JewelleryQuotationGridViewDto> GetItemFromListAsync(JewelleryQuotationGetItemFromListRequest request, string companyId)
            => _repository.GetItemFromListAsync(request, companyId);

        public Task<(bool Success, string Message)> AddAsync(JewelleryQuotationSaveRequest request, string userId, string companyId)
            => _repository.AddAsync(request, userId, companyId);

        public Task<(bool Success, string Message)> EditAsync(JewelleryQuotationSaveRequest request, string userId, string companyId)
            => _repository.EditAsync(request, userId, companyId);

        public Task<(bool Success, string Message)> DeleteAsync(int id, string userId, string companyId)
            => _repository.DeleteAsync(id, userId, companyId);

        public Task<JewelleryPurchasePrintViewDto?> GetPrintViewAsync(string invNo, string companyId)
            => _repository.GetPrintViewAsync(invNo, companyId);
    }
}

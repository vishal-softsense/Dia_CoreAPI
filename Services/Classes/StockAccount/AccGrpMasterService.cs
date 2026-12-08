using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Dia_CoreAPI.DTOs.StockAccount;
using Dia_CoreAPI.Repositories.Interfaces.StockAccount;
using Dia_CoreAPI.Services.Interfaces.StockAccount;

namespace Dia_CoreAPI.Services.Classes.StockAccount
{
    public class AccGrpMasterService : IAccGrpMasterService
    {
        private readonly IAccGrpMasterRepository _repository;

        public AccGrpMasterService(IAccGrpMasterRepository repository)
        {
            _repository = repository;
        }

        public async Task<IEnumerable<AccGrpMasterListDto>> GetAccGrpMasterListAsync(string companyId, string whereClause = "")
        {
            return await _repository.GetAccGrpMasterListAsync(companyId, whereClause);
        }

        public async Task<IEnumerable<BasicDataDto>> GetAccGrpMasterDropdownAsync(string companyId)
        {
            return await _repository.GetAccGrpMasterDropdownAsync(companyId);
        }

        public async Task<AccGrpMasterDto?> GetAccGrpMasterByIdAsync(int id, string companyId)
        {
            return await _repository.GetAccGrpMasterByIdAsync(id, companyId);
        }

        public async Task<bool> CheckAccGrpNameExistsAsync(string name, string companyId, int? excludeId = null)
        {
            return await _repository.CheckAccGrpNameExistsAsync(name, companyId, excludeId);
        }

        public async Task<float> GetMcurBaseRateAsync(string code, string companyId)
        {
            return await _repository.GetMcurBaseRateAsync(code, companyId);
        }

        public async Task<float> GetScurBaseRateAsync(string code, string companyId)
        {
            return await _repository.GetScurBaseRateAsync(code, companyId);
        }

        public async Task<string> GetMasterSymbolAsync(string companyId)
        {
            return await _repository.GetMasterSymbolAsync(companyId);
        }

        public async Task<string> GetStockSymbolAsync(string companyId)
        {
            return await _repository.GetStockSymbolAsync(companyId);
        }

        public async Task<string> GetDefaultCurrencyCodeAsync(string companyId)
        {
            return await _repository.GetDefaultCurrencyCodeAsync(companyId);
        }

        public async Task<string> GetMCurOperatorAsync(int currencyId, string companyId)
        {
            return await _repository.GetMCurOperatorAsync(currencyId, companyId);
        }

        public async Task<string> GetSCurOperatorAsync(int currencyId, string companyId)
        {
            return await _repository.GetSCurOperatorAsync(currencyId, companyId);
        }

        private async Task<(bool Valid, string Message)> ValidateAndNormalizeAccountAsync(
            AccGrpMasterDto model,
            string companyId,
            int? excludeId = null)
        {
            if (string.IsNullOrWhiteSpace(model.AccGrpName))
                return (false, "Account Group Name is required.");

            bool isLeafAccount = string.IsNullOrWhiteSpace(model.AG)
                || string.Equals(model.AG.Trim(), "A", StringComparison.OrdinalIgnoreCase);

            if (isLeafAccount && string.IsNullOrWhiteSpace(model.AccEffCode) && model.AccType > 0)
            {
                model.AccEffCode = (await _repository.GetAccEffCodeAsync(model.AccType, companyId))?.Trim() ?? string.Empty;
                if (string.IsNullOrWhiteSpace(model.AccEffSide))
                {
                    model.AccEffSide = (await _repository.GetAccEffSideAsync(model.AccType, companyId))?.Trim() ?? string.Empty;
                }
            }

            if (isLeafAccount && string.IsNullOrWhiteSpace(model.AccEffCode))
                return (false, "Effect Code (AccEffCode) is required for an Account.");

            bool exists = await _repository.CheckAccGrpNameExistsAsync(model.AccGrpName, companyId, excludeId);
            if (exists)
                return (false, "Account/Group Already Created.");

            return (true, string.Empty);
        }

        public async Task<(bool Success, string Message)> AddAccGrpMasterAsync(AccGrpMasterDto model, string companyId)
        {
            var (valid, validationMsg) = await ValidateAndNormalizeAccountAsync(model, companyId);
            if (!valid)
                return (false, validationMsg);

            bool success = await _repository.SaveAccGrpMasterAsync(model, "insert", companyId);
            return success
                ? (true, "Account Group saved successfully.")
                : (false, "Failed to save Account Group.");
        }

        public async Task<(bool Success, string Message)> UpdateAccGrpMasterAsync(AccGrpMasterDto model, string companyId)
        {
            var (valid, validationMsg) = await ValidateAndNormalizeAccountAsync(model, companyId, model.AccGrpCode);
            if (!valid)
                return (false, validationMsg);

            bool success = await _repository.SaveAccGrpMasterAsync(model, "update", companyId);
            return success
                ? (true, "Account Group updated successfully.")
                : (false, "Failed to update Account Group.");
        }

        public async Task<(bool Success, string Message)> DeleteAccGrpMasterAsync(int id, string companyId)
        {
            string countStr = await _repository.GetAccCountAsync(id, companyId);
            if (countStr != "0")
            {
                return (false, "Record is in use, You can not delete record.");
            }

            bool success = await _repository.DeleteAccGrpMasterAsync(id, companyId);
            if (success)
            {
                return (true, "Account Group deleted successfully.");
            }
            return (false, "Failed to delete Account Group.");
        }

        public async Task<string> GetAccEffCodeAsync(int accType, string companyId)
        {
            return await _repository.GetAccEffCodeAsync(accType, companyId);
        }

        public async Task<string> GetAccEffSideAsync(int accType, string companyId)
        {
            return await _repository.GetAccEffSideAsync(accType, companyId);
        }
    }
}

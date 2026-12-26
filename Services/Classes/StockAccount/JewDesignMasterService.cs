using Dia_CoreAPI.DTOs.StockAccount;
using Dia_CoreAPI.Repositories.Interfaces.StockAccount;
using Dia_CoreAPI.Services.Interfaces.StockAccount;

namespace Dia_CoreAPI.Services.Classes.StockAccount
{
    public class JewDesignMasterService : IJewDesignMasterService
    {
        private readonly IJewDesignMasterRepository _repository;

        public JewDesignMasterService(IJewDesignMasterRepository repository)
        {
            _repository = repository;
        }

        public Task<int> CheckUserPermissionAsync(string userTypeId, string formName, string actionType, string companyId)
            => _repository.CheckUserPermissionAsync(userTypeId, formName, actionType, companyId);

        public Task<IEnumerable<JewDesignMasterDto>> GetJewDesignListAsync(string companyId, string whereClause = "")
            => _repository.GetJewDesignListAsync(companyId, whereClause);

        public Task<JewDesignMasterDto?> GetJewDesignByIdAsync(long id, string companyId)
            => _repository.GetJewDesignByIdAsync(id, companyId);

        public Task<(JewDesignMasterDto? data, List<DiamondDetails> diamondList, List<SettingDetails> settingList)> GetJewDesignDetailsAsync(long id, string companyId)
            => _repository.GetJewDesignDetailsAsync(id, companyId);

        public Task<bool> CheckDesignIdExistsAsync(string designId, string companyId, long? excludeId = null)
            => _repository.CheckDesignIdExistsAsync(designId, companyId, excludeId);

        public Task<bool> SaveJewDesignAsync(JewDesignMasterDto model, List<DiamondDetails> diamond, List<SettingDetails> setting, string actionType, string companyId)
            => _repository.SaveJewDesignAsync(model, diamond, setting, actionType, companyId);

        public Task<bool> DeleteJewDesignAsync(long id, string companyId)
            => _repository.DeleteJewDesignAsync(id, companyId);

        public Task<List<JewDesignReportRowDto>> GetJewDesignReportAsync(JewDesignReportFilterDto filter, string companyId)
            => _repository.GetJewDesignReportAsync(filter, companyId);
    }
}


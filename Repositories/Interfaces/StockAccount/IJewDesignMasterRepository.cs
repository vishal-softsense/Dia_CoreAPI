using Dia_CoreAPI.DTOs.StockAccount;

namespace Dia_CoreAPI.Repositories.Interfaces.StockAccount
{
    public interface IJewDesignMasterRepository
    {
        Task<int> CheckUserPermissionAsync(string userTypeId, string formName, string actionType, string companyId);
        Task<IEnumerable<JewDesignMasterDto>> GetJewDesignListAsync(string companyId, string whereClause = "");
        Task<JewDesignMasterDto?> GetJewDesignByIdAsync(long id, string companyId);
        Task<(JewDesignMasterDto? data, List<DiamondDetails> diamondList, List<SettingDetails> settingList)> GetJewDesignDetailsAsync(long id, string companyId);
        Task<bool> CheckDesignIdExistsAsync(string designId, string companyId, long? excludeId = null);
        Task<bool> SaveJewDesignAsync(JewDesignMasterDto model, List<DiamondDetails> diamond, List<SettingDetails> setting, string actionType, string companyId);
        Task<bool> DeleteJewDesignAsync(long id, string companyId);
        Task<List<JewDesignReportRowDto>> GetJewDesignReportAsync(JewDesignReportFilterDto filter, string companyId);
    }
}


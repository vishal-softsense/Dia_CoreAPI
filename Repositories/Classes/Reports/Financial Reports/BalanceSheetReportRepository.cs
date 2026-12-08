using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Dia_CoreAPI.DataAccess;
using Dia_CoreAPI.DTOs;
using Dia_CoreAPI.DTOs.Reports.Financial_Reports;
using Dia_CoreAPI.Repositories.Interfaces.Reports.Financial_Reports;

namespace Dia_CoreAPI.Repositories.Classes.Reports.Financial_Reports
{
    public class BalanceSheetReportRepository : IBalanceSheetReportRepository
    {
        private readonly ISqlDataAccess _db;

        public BalanceSheetReportRepository(ISqlDataAccess db)
        {
            _db = db;
        }

        public async Task<int> CheckUserPermissionAsync(
            string userTypeId,
            string formName,
            string actionType,
            string companyId)
        {
            string where = string.Empty;

            if (actionType == "insert")
                where = " InsertData = 1 ";
            else if (actionType == "edit")
                where = " EditData = 1 ";
            else if (actionType == "delete")
                where = " DeleteData = 1 ";
            else if (actionType == "navigate")
                where = " NavigateData = 1 ";
            else if (actionType == "select")
                where = " SelectData = 1 ";

            var parameters = new Dictionary<string, object>
            {
                { "@UserTypeId", "'" + userTypeId + "'" },
                { "@FormName", "'" + formName + "'" },
                { "@Where", where }
            };

            var result = await _db.SelectDataFromSP<PermissionCheck>(
                "GetUserPermission",
                parameters,
                companyId);

            return result.Count();
        }

        /// <summary>
        /// Matches MVC TrialBalSheetProcessor.GetBlSheetDataList1 → EXEC [SPReportBL]
        /// </summary>
        public async Task<IEnumerable<BalanceSheetReportDTO>> GetBalanceSheetReportAsync(
            DateTime toDate,
            string type,
            string calType,
            string companyId)
        {
            var parameters = new Dictionary<string, object>
            {
                { "@TDate", toDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) },
                { "@Type", type ?? string.Empty },
                { "@CalType", calType ?? string.Empty }
            };

            return await _db.SelectDataFromSP<BalanceSheetReportDTO>(
                "SPReportBL",
                parameters,
                companyId);
        }
    }
}

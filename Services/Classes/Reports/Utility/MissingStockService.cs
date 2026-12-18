using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Dia_CoreAPI.DTOs.Reports.Utility;
using Dia_CoreAPI.Repositories.Interfaces.Reports.Utility;
using Dia_CoreAPI.Services.Interfaces.Reports.Utility;

namespace Dia_CoreAPI.Services.Classes.Reports.Utility
{
    public class MissingStockService : IMissingStockService
    {
        private readonly IMissingStockRepository _repository;

        public MissingStockService(IMissingStockRepository repository)
        {
            _repository = repository;
        }

        public Task<int> CheckUserPermissionAsync(string userTypeId, string formName, string actionType, string companyId)
            => _repository.CheckUserPermissionAsync(userTypeId, formName, actionType, companyId);

        /// <summary>Matches MVC MissingStockController.MissingStockSearch WHERE + Sp_MissingStock.</summary>
        public async Task<List<MissingStockReportDto>> GetReportAsync(
            MissingStockFilterDto filter,
            string companyId)
        {
            if (string.Equals(filter?.Filters, "LotNo", StringComparison.OrdinalIgnoreCase) &&
                string.IsNullOrWhiteSpace(filter?.LotNo))
            {
                return new List<MissingStockReportDto>();
            }

            string where = BuildWhere(filter);
            string stockType = filter?.StoneTypes ?? "All";
            return await _repository.GetMissingStockDataAsync(stockType, where, companyId);
        }

        private static List<string> ParseLotTerms(string lotNo)
        {
            if (string.IsNullOrWhiteSpace(lotNo))
                return new List<string>();

            return lotNo
                .Split(new[] { '\r', '\n', ',' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x.Trim())
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static string EscapeSqlLiteral(string value) =>
            value.Replace("'", "''");

        private static string BuildWhere(MissingStockFilterDto? filter)
        {
            var conditions = new List<string>();
            string stoneTypes = filter?.StoneTypes ?? "All";
            string status = filter?.Status ?? "";
            string filters = filter?.Filters ?? "";
            string lotNo = filter?.LotNo ?? "";

            if (stoneTypes != "All")
            {
                if (stoneTypes == "Single")
                    conditions.Add("singlepcs = 1");
                else if (stoneTypes == "Parcel")
                    conditions.Add("singlepcs = 0");
            }

            if (!string.IsNullOrEmpty(status) && status != "All")
            {
                if (status == "OnHand")
                    conditions.Add("onhand>0.01 And CurStatus in ('S')");
                else if (status == "OnMemo")
                    conditions.Add("CurStatus in ('M','I','L','PS')");
                else if (status == "OnHand&Int.Memo")
                    conditions.Add("CurStatus in ('S','I')");
                else if (status == "OnHand + Memo In")
                    conditions.Add("CurStatus in ('S','MI')");
                else if (status == "OnHand + Party Hold")
                    conditions.Add("onhand>0.01 And CurStatus in ('S','PH')");
                else if (status == "Memo In")
                    conditions.Add("CurStatus in ('MI')");
                else if (status == "Party Hold")
                    conditions.Add("CurStatus in ('PH')");
                else if (status == "All - Party Hold")
                    conditions.Add("CurStatus not in ('PH')");
            }

            var lotTerms = ParseLotTerms(lotNo);

            if (filters == "LotNo" && lotTerms.Count > 0)
            {
                string inList = string.Join("','", lotTerms.Select(EscapeSqlLiteral));
                conditions.Add($"(LotNo IN ('{inList}'))");
            }
            else if (filters == "LotNo Not" && lotTerms.Count > 0)
            {
                string notInList = string.Join("','", lotTerms.Select(EscapeSqlLiteral));
                conditions.Add($"(LotNo NOT IN ('{notInList}'))");
            }
            else if (filters == "LotNo Like" && lotTerms.Count > 0)
            {
                // Match searched sequence anywhere (initials, middle, or closings) unless explicit '%' wildcard is provided.
                var likeClauses = lotTerms.Select(term =>
                {
                    string escaped = EscapeSqlLiteral(term);
                    string pattern = term.Contains('%') ? escaped : $"%{escaped}%";
                    return $"LotNo LIKE '{pattern}'";
                });
                conditions.Add("(" + string.Join(" OR ", likeClauses) + ")");
            }
            else if (filters == "LotNo" || filters == "LotNo Like")
            {
                conditions.Add("(1=0)");
            }

            if (filters == "LotNo")
            {
                // No extra where — JS categorises by CurStatus
            }
            else if (stoneTypes == "Single" || stoneTypes == "Parcel")
            {
                conditions.Add("(totcarats + memoIn > 0.05 OR OnHandCarats > 0.05) And NotShow = 0 And CurStatus in ('S','MI')");
            }
            else
            {
                // ViewJewelleryStockReportDateWise (used by Jewellery and All) does not expose a NotShow column.
                conditions.Add("(totcarats + memoIn > 0.05 OR OnHandCarats > 0.05) And CurStatus in ('S','MI')");
            }

            return string.Join(" And ", conditions);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Dia_CoreAPI.DTOs.ParcelDashboard;
using Dia_CoreAPI.Repositories.Interfaces.ParcelDashboard;
using Dia_CoreAPI.Services.Interfaces.ParcelDashboard;

namespace Dia_CoreAPI.Services.Classes.ParcelDashboard
{
    public class ParcelDashboardService : IParcelDashboardService
    {
        private readonly IParcelDashboardRepository _repository;

        public ParcelDashboardService(IParcelDashboardRepository repository)
        {
            _repository = repository;
        }

        private string BuildWhereClause(string month, string year, string tdate, string dateColumn = "tspt.SPDate")
        {
            string where = "";
            if (!string.IsNullOrEmpty(tdate) && tdate.Contains("start") && tdate.Contains("end"))
            {
                try
                {
                    var dateRange = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(tdate);
                    if (dateRange != null &&
                        dateRange.TryGetValue("start", out var startRaw) &&
                        dateRange.TryGetValue("end", out var endRaw) &&
                        DateTime.TryParseExact(startRaw, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var startDt) &&
                        DateTime.TryParseExact(endRaw, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var endDt))
                    {
                        where = $" AND CAST({dateColumn} AS DATE) >= ''{startDt:yyyy-MM-dd}'' AND CAST({dateColumn} AS DATE) <= ''{endDt:yyyy-MM-dd}'' ";
                    }
                }
                catch
                {
                }
            }

            if (string.IsNullOrEmpty(where))
            {
                bool hasMonth = int.TryParse(month, out int m) && m >= 1 && m <= 12;
                bool hasYear = int.TryParse(year, out int y) && y >= 1900 && y <= 2100;
                bool hasDay = int.TryParse(tdate, out int d) && d >= 1 && d <= 31;

                if (hasMonth && hasYear && hasDay)
                {
                    where = $" and Month({dateColumn})={m} and Year({dateColumn})={y} and Day({dateColumn})={d} ";
                }
                else if (hasMonth && hasYear)
                {
                    where = $" and Month({dateColumn})={m} and Year({dateColumn})={y} ";
                }
                else if (hasMonth && hasDay)
                {
                    where = $" and Month({dateColumn})={m} and Day({dateColumn})={d} ";
                }
                else if (hasYear && hasDay)
                {
                    where = $" and Year({dateColumn})={y} and Day({dateColumn})={d} ";
                }
                else if (hasYear)
                {
                    where = $" and Year({dateColumn})={y} ";
                }
            }
            return where;
        }

        public async Task<List<ParcelBestSellerDto>> GetBestSellerAsync(string month, string year, string tdate, string companyId)
        {
            string where = BuildWhereClause(month, year, tdate);
            return await _repository.GetBestSellerAsync(where, companyId);
        }

        public async Task<List<ParcelTopBrokerDto>> GetTopBrokersAsync(string month, string year, string tdate, string companyId)
        {
            string where = BuildWhereClause(month, year, tdate);
            return await _repository.GetTopBrokersAsync(where, companyId);
        }

        public async Task<List<ParcelTopBrokerDto>> GetAllBrokersAsync(string month, string year, string tdate, string companyId)
        {
            string where = BuildWhereClause(month, year, tdate);
            return await _repository.GetAllBrokersAsync(where, companyId);
        }

        public async Task<List<ParcelTopCustomerDto>> GetTopCustomersAsync(string month, string year, string tdate, string companyId)
        {
            string where = BuildWhereClause(month, year, tdate);
            return await _repository.GetTopCustomersAsync(where, companyId);
        }

        public async Task<List<ParcelTopCustomerDto>> GetAllCustomersAsync(string month, string year, string tdate, string companyId)
        {
            string where = BuildWhereClause(month, year, tdate);
            return await _repository.GetAllCustomersAsync(where, companyId);
        }

        public async Task<List<ParcelOverDueInvoiceCountDto>> GetOverDueSaleCountAsync(string companyId)
        {
            return await _repository.GetOverDueSaleCountAsync(companyId);
        }

        public async Task<List<ParcelOverDueInvoiceCountDto>> GetOverDuePurCountAsync(string companyId)
        {
            return await _repository.GetOverDuePurCountAsync(companyId);
        }

        public async Task<List<ParcelSalesByCountryDto>> GetSalesByCountryAsync(string month, string year, string tdate, string companyId)
        {
            string where = BuildWhereClause(month, year, tdate);
            return await _repository.GetSalesByCountryAsync(where, companyId);
        }

        public async Task<List<ParcelTopPayableDto>> GetTopPayableAsync(string month, string year, string tdate, string companyId)
        {
            string where = BuildWhereClause(month, year, tdate, "tsp.TrnDate");
            return await _repository.GetTopPayableAsync(where, companyId);
        }

        public async Task<List<ParcelTopPayableDto>> GetAllPayablesAsync(string month, string year, string tdate, string companyId)
        {
            string where = BuildWhereClause(month, year, tdate, "tsp.TrnDate");
            return await _repository.GetAllPayablesAsync(where, companyId);
        }

        public async Task<List<ParcelTopCustomerDto>> GetTopOutstandingAsync(string month, string year, string tdate, string companyId)
        {
            string where = BuildWhereClause(month, year, tdate, "tsp.TrnDate");
            return await _repository.GetTopOutstandingAsync(where, companyId);
        }

        public async Task<List<ParcelTopCustomerDto>> GetAllOutstandingsAsync(string month, string year, string tdate, string companyId)
        {
            string where = BuildWhereClause(month, year, tdate, "tsp.TrnDate");
            return await _repository.GetAllOutstandingsAsync(where, companyId);
        }

        public async Task<List<ParcelTopCustomerDto>> GetTopOpenMemoAsync(string month, string year, string tdate, string companyId)
        {
            string where = BuildWhereClause(month, year, tdate);
            return await _repository.GetTopOpenMemoAsync(where, companyId);
        }

        public async Task<List<ParcelTopCustomerDto>> GetAllOpenMemosAsync(string month, string year, string tdate, string companyId)
        {
            string where = BuildWhereClause(month, year, tdate);
            return await _repository.GetAllOpenMemosAsync(where, companyId);
        }

        public async Task<List<ParcelOverDueSaleDetailDto>> GetTopOverdueSalesAsync(string month, string year, string tdate, string companyId)
        {
            string where = BuildWhereClause(month, year, tdate, "tsp.TrnDate");
            return await _repository.GetTopOverdueSalesAsync(where, companyId);
        }

        public async Task<List<ParcelOverDueSaleDetailDto>> GetAllOverdueSalesAsync(string month, string year, string tdate, string companyId)
        {
            string where = BuildWhereClause(month, year, tdate, "tsp.TrnDate");
            return await _repository.GetAllOverdueSalesAsync(where, companyId);
        }

        public async Task<List<ParcelOverDueSaleDetailDto>> GetTopOverduePurchasesAsync(string month, string year, string tdate, string companyId)
        {
            string where = BuildWhereClause(month, year, tdate, "tsp.TrnDate");
            return await _repository.GetTopOverduePurchasesAsync(where, companyId);
        }

        public async Task<List<ParcelOverDueSaleDetailDto>> GetAllOverduePurchasesAsync(string month, string year, string tdate, string companyId)
        {
            string where = BuildWhereClause(month, year, tdate, "tsp.TrnDate");
            return await _repository.GetAllOverduePurchasesAsync(where, companyId);
        }

        public async Task<List<ParcelMemoOutLotDto>> GetTopMemoOutLotsAsync(string month, string year, string tdate, string companyId)
        {
            string where = BuildWhereClause(month, year, tdate);
            return await _repository.GetTopMemoOutLotsAsync(where, companyId);
        }

        public async Task<List<ParcelMemoOutLotDto>> GetAllMemoOutLotsAsync(string month, string year, string tdate, string companyId)
        {
            string where = BuildWhereClause(month, year, tdate);
            return await _repository.GetAllMemoOutLotsAsync(where, companyId);
        }
    }
}

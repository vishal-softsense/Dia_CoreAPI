using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Dia_CoreAPI.DTOs.Reports.Financial_Reports;
using Dia_CoreAPI.Repositories.Interfaces.Reports.Financial_Reports;
using Dia_CoreAPI.Services.Interfaces.Reports.Financial_Reports;

namespace Dia_CoreAPI.Services.Classes.Reports.Financial_Reports
{
    public class LedgerReportService : ILedgerReportService
    {
        private static readonly string[] JvDateFormats =
        {
            "dd-MM-yyyy", "dd/MM/yyyy", "dd-MMM-yyyy", "yyyy-MM-dd",
            "dd MMM yyyy", "dd-MMM-yy", "MM/dd/yyyy", "yyyy-MM-ddTHH:mm:ss"
        };

        private readonly ILedgerReportRepository _repository;

        public LedgerReportService(ILedgerReportRepository repository)
        {
            _repository = repository;
        }

        public async Task<int> CheckUserPermissionAsync(string userTypeId, string formName, string actionType, string companyId)
        {
            return await _repository.CheckUserPermissionAsync(userTypeId, formName, actionType, companyId);
        }

        public async Task<LedgerReportDropdownsDTO> GetDropdownDataAsync(string companyId)
        {
            var dropTask = _repository.GetTransactionDropDownAsync(companyId);
            var curTask = _repository.GetCompanyCurrenciesAsync(companyId);
            await Task.WhenAll(dropTask, curTask);

            var dataList = (await dropTask).ToList();
            var companyCurrencies = await curTask;
            var extraCurrencies = FilterExtraCurrencies(companyCurrencies);

            return new LedgerReportDropdownsDTO
            {
                Currency = dataList.Where(x => string.Equals(x.Type, "Currency", StringComparison.OrdinalIgnoreCase)).ToList(),
                CompanyCurrencies = companyCurrencies,
                ExtraCurrencies = extraCurrencies
            };
        }

        public async Task<List<LedgerCurrencyInfoDTO>> GetExtraCurrenciesAsync(string companyId)
        {
            var companyCurrencies = await _repository.GetCompanyCurrenciesAsync(companyId);
            return FilterExtraCurrencies(companyCurrencies);
        }

        public async Task<IEnumerable<DualLedgerRowDTO>> GetLedgerReportViewsAsync(
            LedgerReportFilterDTO filter,
            string companyId)
        {
            var rowsTask = _repository.GetLedgerDataDatewiseAsync(
                filter.Party,
                filter.FromDate,
                filter.ToDate,
                companyId);
            var curTask = _repository.GetCompanyCurrenciesAsync(companyId);
            await Task.WhenAll(rowsTask, curTask);

            var rows = (await rowsTask).ToList();
            var extraCurrencies = FilterExtraCurrencies(await curTask);
            if (extraCurrencies.Count == 0)
                return rows;

            foreach (var row in rows)
            {
                decimal sDebit = ToDecimal(row.SDebitAmount);
                decimal sCredit = ToDecimal(row.SCreditAmount);
                bool hasLeft = row.Date != null || row.DueDate != null || !string.IsNullOrEmpty(row.VType)
                    || !string.IsNullOrEmpty(row.Account) || sDebit != 0m || ToDecimal(row.MDebitAmount) != 0m;
                bool hasRight = row.Date1 != null || row.DueDate1 != null || !string.IsNullOrEmpty(row.VType1)
                    || !string.IsNullOrEmpty(row.Account1) || sCredit != 0m || ToDecimal(row.MCreditAmount) != 0m;

                foreach (var cur in extraCurrencies)
                {
                    string key = cur.Symbol;
                    if (hasLeft)
                    {
                        decimal leftExtra = row.CurCode == cur.ID && row.DebitAmount != 0m
                            ? Math.Round(row.DebitAmount, 2, MidpointRounding.AwayFromZero)
                            : ConvertStockToCurrency(sDebit, cur);
                        row.ExtraDebitAmounts[key] = leftExtra;
                    }

                    if (hasRight)
                    {
                        decimal rightExtra = row.CurCode1 == cur.ID && row.CreditAmount1 != 0m
                            ? Math.Round(row.CreditAmount1, 2, MidpointRounding.AwayFromZero)
                            : ConvertStockToCurrency(sCredit, cur);
                        row.ExtraCreditAmounts[key] = rightExtra;
                    }
                }
            }

            return rows;
        }

        public async Task<IEnumerable<LedgerListDetailDTO>> GetLedgerReporList1Async(
            LedgerReportFilterDTO filter,
            string companyId)
        {
            if (!string.IsNullOrWhiteSpace(filter.AccountName))
            {
                // Match MVC AccReportController GetLedgerReporList1 account lookup
                string whereClause = $" And AccGrpName IN(''{filter.AccountName}'')";
                int accountCode = await _repository.GetAccountCodeAsync(whereClause, companyId);
                filter.Party = accountCode;
            }

            // Match MVC date format for GetLedgerSSRS
            string fromDate = filter.FromDate.ToString("yyyy-MM-dd hh:mm:ss tt", CultureInfo.InvariantCulture);
            string toDate = filter.ToDate.ToString("yyyy-MM-dd hh:mm:ss tt", CultureInfo.InvariantCulture);

            var rowsTask = _repository.GetLedgerDataList1Async(fromDate, toDate, filter.Party, companyId);
            var curTask = _repository.GetCompanyCurrenciesAsync(companyId);
            await Task.WhenAll(rowsTask, curTask);

            var rows = (await rowsTask).ToList();
            var extraCurrencies = FilterExtraCurrencies(await curTask);
            if (extraCurrencies.Count > 0)
            {
                foreach (var row in rows)
                {
                    foreach (var cur in extraCurrencies)
                    {
                        string key = cur.Symbol;
                        row.ExtraDebitAmounts[key] = ConvertStockToCurrency(row.StockDebit, cur);
                        row.ExtraCreditAmounts[key] = ConvertStockToCurrency(row.StockCredit, cur);
                        row.ExtraFinalAmounts[key] = ConvertStockToCurrency(row.StockFinalAmount, cur);
                    }
                }
            }

            return rows;
        }

        private static List<LedgerCurrencyInfoDTO> FilterExtraCurrencies(IEnumerable<LedgerCurrencyInfoDTO> currencies)
        {
            return (currencies ?? Enumerable.Empty<LedgerCurrencyInfoDTO>())
                .Where(c => c.MasterCurrencyRate != 1m
                         && c.StockCurrencyRate != 1m
                         && !string.IsNullOrWhiteSpace(c.Symbol))
                .ToList();
        }

        private static decimal ConvertStockToCurrency(decimal stockAmt, LedgerCurrencyInfoDTO currency)
        {
            if (stockAmt == 0m || currency.StockCurrencyRate <= 0m) return 0m;
            decimal converted = string.Equals(currency.StockCurrencyOperator, "/", StringComparison.Ordinal)
                ? stockAmt * currency.StockCurrencyRate
                : stockAmt / currency.StockCurrencyRate;
            return Math.Round(converted, 2, MidpointRounding.AwayFromZero);
        }

        private static decimal ToDecimal(object? value)
        {
            if (value == null || value == DBNull.Value) return 0m;
            return decimal.TryParse(
                Convert.ToString(value, CultureInfo.InvariantCulture),
                NumberStyles.Any,
                CultureInfo.InvariantCulture,
                out decimal n)
                ? n
                : 0m;
        }

        /// <summary>
        /// Matches MVC AccReportController.LedgerReportPrintJS model build.
        /// </summary>
        public async Task<LedgerPrintDTO> GetLedgerReportPrintAsync(LedgerReportFilterDTO filter, string companyId)
        {
            string fromDate = filter.FromDate.ToString("yyyy-MM-dd hh:mm:ss tt", CultureInfo.InvariantCulture);
            string toDate = filter.ToDate.ToString("yyyy-MM-dd hh:mm:ss tt", CultureInfo.InvariantCulture);
            string balanceToDate = filter.ToDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            // Logical where (repository escapes quotes when embedding in EXEC string — same as MVC ''123'')
            string addressWhere = "and AccGrpCode='" + filter.Party + "'";

            var itemsTask = _repository.GetLedgerDataList1Async(fromDate, toDate, filter.Party, companyId);
            var balanceTask = _repository.GetFinalAmountAsync(balanceToDate, addressWhere, companyId);
            var addressTask = _repository.GetAccountAddressAsync(addressWhere, companyId);

            await Task.WhenAll(itemsTask, balanceTask, addressTask);

            var rows = (await itemsTask).ToList();
            decimal balance = await balanceTask;
            var address = await addressTask;

            string dateRange =
                $"{filter.FromDate:dd/MM/yyyy} to {filter.ToDate:dd/MM/yyyy}";

            var model = new LedgerPrintDTO
            {
                PartyName = filter.PartyName,
                DateRange = dateRange,
                GenerateDate = filter.ToDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                ThrouhDate = dateRange,
                ToDate = filter.ToDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                OpeningBalance = balance,
                BalanceAmt = balance,
                AddressLine1 = address?.AddressLine1,
                AddressLine2 = address?.AddressLine2,
                AddressLine3 = address?.AddressLine3,
                Items = rows.Select(MapPrintItem).ToList()
            };

            return model;
        }

        private static LedgerPrintItemDTO MapPrintItem(LedgerListDetailDTO row)
        {
            return new LedgerPrintItemDTO
            {
                JVDate = FormatPrintJvDate(row.JVDate ?? row.FormattedJvDate),
                VType = row.VType,
                Account = row.Account,
                InvNo = row.InvNo,
                StockDebit = row.StockDebit,
                StockCredit = row.StockCredit,
                StockFinalAmount = row.StockFinalAmount
            };
        }

        private static string? FormatPrintJvDate(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;

            if (DateTime.TryParseExact(
                    raw.Trim(),
                    JvDateFormats,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out DateTime exact))
            {
                return exact.ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture);
            }

            if (DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime parsed))
            {
                return parsed.ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture);
            }

            return raw.Trim();
        }
    }
}

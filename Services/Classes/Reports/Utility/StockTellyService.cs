using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Dia_CoreAPI.DTOs.Reports.Utility;
using BasicDataDto = Dia_CoreAPI.DTOs.StockAccount.BasicDataDto;
using Dia_CoreAPI.Repositories.Interfaces.Reports.Utility;
using Dia_CoreAPI.Services.Interfaces.Reports.Utility;
using ExcelDataReader;
using Microsoft.AspNetCore.Http;

namespace Dia_CoreAPI.Services.Classes.Reports.Utility
{
    public class StockTellyService : IStockTellyService
    {
        private const string FormName = "StockTelly";
        private static readonly string[] ValidExtensions = { ".xls", ".xlsx" };

        private readonly IStockTellyRepository _repository;

        public StockTellyService(IStockTellyRepository repository)
        {
            _repository = repository;
        }

        public Task<int> CheckUserPermissionAsync(string userTypeId, string formName, string actionType, string companyId)
            => _repository.CheckUserPermissionAsync(userTypeId, formName, actionType, companyId);

        public async Task<StockTellyPageDto> LoadPageDataAsync(string companyId)
        {
            var data = await _repository.GetStockSearchDropdownAsync(companyId);

            return new StockTellyPageDto
            {
                Shape = MapDropdown(data, "Shape"),
                Color = MapDropdown(data, "Color"),
                Size = MapDropdown(data, "Size"),
                Clarity = MapDropdown(data, "Clarity")
            };
        }

        public async Task<List<StockTellyListDto>> GetStockTellyReportAsync(StockTellyFilterDto filter, string companyId)
        {
            string filterType = filter?.Filters ?? string.Empty;
            var lotTerms = ParseLotTerms(filter?.LotNo);
            if ((string.Equals(filterType, "LotNo", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(filterType, "LotNo Like", StringComparison.OrdinalIgnoreCase))
                && lotTerms.Count == 0)
            {
                return new List<StockTellyListDto>();
            }

            string date = string.IsNullOrWhiteSpace(filter?.Date) || !DateTime.TryParse(filter.Date, out _)
                ? DateTime.Now.ToString("yyyy-MM-dd")
                : filter.Date!;

            string where = BuildWhere(filter);
            string askingQry = BuildAskingQuery(filter);

            var rows = await _repository.GetParcelStockSearchDataAsync(date, where, askingQry, companyId);
            return rows.Select(MapReportRow).ToList();
        }

        public async Task<(bool Success, object? Data)> ImportStockTellyAsync(
            IFormFile? file,
            string? filters,
            string? lotNoFilter,
            string userTypeId,
            string companyId)
        {
            int permission = await CheckUserPermissionAsync(userTypeId, FormName, "insert", companyId);
            if (permission != 1)
                return (false, "You are not authorized to perform this task.");

            if (file == null || file.Length == 0)
                return (false, "Please select an Excel file to import.");

            var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (!ValidExtensions.Contains(extension))
                return (false, "Invalid file type. Please upload .xls or .xlsx file.");

            var readResult = ReadExcel(file);
            if (!readResult.Success || readResult.Table == null)
                return (false, readResult.ErrorMessage ?? "Failed to read Excel file.");

            var lotTerms = ParseLotTerms(lotNoFilter);
            var importRows = new List<StockTellyListDto>();
            var dt = readResult.Table;
            var colMap = ResolveImportColumns(dt);

            for (int i = 0; i < dt.Rows.Count; i++)
            {
                string lotNo = colMap.LotNo >= 0 ? (dt.Rows[i][colMap.LotNo]?.ToString() ?? string.Empty).Trim() : string.Empty;
                if (string.IsNullOrWhiteSpace(lotNo))
                    break;

                if (!MatchesLotFilter(lotNo, filters, lotTerms))
                    continue;

                string itemCode = await _repository.GetLotNoAsync(" AND LotNo = '" + lotNo.Replace("'", "''") + "'", companyId) ?? "0";
                int.TryParse(itemCode, out int parsedItemCode);

                double pcs = ParseExcelNumber(dt.Rows[i], colMap.Pcs);
                double carats = ParseExcelNumber(dt.Rows[i], colMap.Carats);
                double onHand = ParseExcelNumber(dt.Rows[i], colMap.OnHand);
                double memoOut = ParseExcelNumber(dt.Rows[i], colMap.MemoOut);
                double rate = ParseExcelNumber(dt.Rows[i], colMap.Rate);
                double amount = ParseExcelNumber(dt.Rows[i], colMap.Amount);
                if (amount == 0 && onHand > 0 && rate > 0)
                    amount = Math.Round(onHand * rate, 2);

                importRows.Add(new StockTellyListDto
                {
                    ItemCode = parsedItemCode,
                    LotNo = lotNo,
                    Pcs = (int)pcs,
                    carats = carats,
                    OnHand = onHand,
                    MemoOut = memoOut,
                    Rate = rate,
                    Amount = amount
                });
            }

            return (true, importRows);
        }

        public async Task<(bool Success, string Message)> SaveStockTellyAsync(
            StockTellySaveRequestDto request,
            int userId,
            string userName,
            int companyId,
            string companyIdStr)
        {
            if (request == null || request.spList == null || request.spList1 == null)
                return (false, "Invalid data received.");

            var filteredRequest = request;
            if (!string.IsNullOrWhiteSpace(request.Filters))
            {
                var lotTerms = ParseLotTerms(request.LotNo);
                filteredRequest = new StockTellySaveRequestDto
                {
                    Filters = request.Filters,
                    LotNo = request.LotNo,
                    spList = request.spList
                        .Where(x => !string.IsNullOrWhiteSpace(x.Fromlotno)
                            && MatchesLotFilter(x.Fromlotno.Trim(), request.Filters, lotTerms))
                        .ToList(),
                    spList1 = request.spList1
                        .Where(x => !string.IsNullOrWhiteSpace(x.Tolotno)
                            && MatchesLotFilter(x.Tolotno.Trim(), request.Filters, lotTerms))
                        .ToList()
                };

                if (filteredRequest.spList.Count == 0 || filteredRequest.spList1.Count == 0)
                    return (false, "No matching LotNo found for the selected lot filter.");
            }

            return await _repository.SaveStockTellyAsync(filteredRequest, userId, userName, companyId, companyIdStr);
        }

        private static List<StockTellyDropdownOptionDto> MapDropdown(IEnumerable<BasicDataDto> data, string type)
        {
            return data
                .Where(x => string.Equals(x.Type, type, StringComparison.OrdinalIgnoreCase))
                .Select(x => new StockTellyDropdownOptionDto
                {
                    ID = x.ID,
                    Name = string.IsNullOrWhiteSpace(x.Name) ? x.ID : x.Name
                })
                .ToList();
        }

        private static StockTellyListDto MapReportRow(Dia_CoreAPI.DTOs.Parcel.Parcel_Reports.ParcelStockrpt row)
        {
            return new StockTellyListDto
            {
                ItemCode = row.ItemCode,
                LotNo = row.LotNo ?? string.Empty,
                Pcs = row.Pcs,
                carats = ParseDouble(row.carats),
                OnHand = ParseDouble(row.OnHand),
                MemoOut = ParseDouble(row.MemoOut),
                Rate = ParseDouble(row.Rate),
                Amount = ParseDouble(row.Amount)
            };
        }

        private static double ParseDouble(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return 0;

            return double.TryParse(value, NumberStyles.Any, CultureInfo.InvariantCulture, out var result)
                ? result
                : 0;
        }

        private static List<string> ParseLotTerms(string? lotNo)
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

        private static bool MatchesLikeTerm(string lotNo, string term)
        {
            if (string.IsNullOrEmpty(term))
                return false;

            if (!term.Contains('%'))
                return lotNo.Contains(term, StringComparison.OrdinalIgnoreCase);

            string regexPattern = "^" + Regex.Escape(term).Replace("%", ".*") + "$";
            return Regex.IsMatch(lotNo, regexPattern, RegexOptions.IgnoreCase);
        }

        private static bool MatchesLotFilter(string lotNo, string? filters, List<string> lotTerms)
        {
            if (string.IsNullOrWhiteSpace(filters))
                return true;

            if (string.Equals(filters, "LotNo", StringComparison.OrdinalIgnoreCase))
                return lotTerms.Count > 0 && lotTerms.Any(t => string.Equals(t, lotNo, StringComparison.OrdinalIgnoreCase));

            if (string.Equals(filters, "LotNo Not", StringComparison.OrdinalIgnoreCase))
                return lotTerms.Count == 0 || !lotTerms.Any(t => string.Equals(t, lotNo, StringComparison.OrdinalIgnoreCase));

            if (string.Equals(filters, "LotNo Like", StringComparison.OrdinalIgnoreCase))
                return lotTerms.Count > 0 && lotTerms.Any(t => MatchesLikeTerm(lotNo, t));

            if (string.Equals(filters, "LotNo Not Like", StringComparison.OrdinalIgnoreCase))
                return lotTerms.Count == 0 || !lotTerms.Any(t => MatchesLikeTerm(lotNo, t));

            return true;
        }

        /// <summary>WHERE clause for ParcelGetStockReportData @Where parameter (single quotes — repository handles escaping).</summary>
        private static string BuildWhere(StockTellyFilterDto? filter)
        {
            string where = " and singlepcs = 0 and  Lotno NOT IN ('TempMixingLot')";

            where += BuildInClause("Shp", filter?.Shape);
            where += BuildInClause("Col", filter?.Color);
            where += BuildInClause("Size", filter?.Size);
            where += BuildInClause("Cla", filter?.Clarity);

            string filterType = filter?.Filters ?? string.Empty;
            var lotTerms = ParseLotTerms(filter?.LotNo);

            if (string.Equals(filterType, "LotNo", StringComparison.OrdinalIgnoreCase))
            {
                if (lotTerms.Count > 0)
                {
                    string inList = string.Join("','", lotTerms.Select(t => t.Replace("'", "''")));
                    where += $" And (LotNo IN ('{inList}'))";
                }
                else
                {
                    where += " And (1=0)";
                }
            }
            else if (string.Equals(filterType, "LotNo Not", StringComparison.OrdinalIgnoreCase) && lotTerms.Count > 0)
            {
                string notInList = string.Join("','", lotTerms.Select(t => t.Replace("'", "''")));
                where += $" And (LotNo NOT IN ('{notInList}'))";
            }
            else if (string.Equals(filterType, "LotNo Like", StringComparison.OrdinalIgnoreCase))
            {
                if (lotTerms.Count > 0)
                {
                    var likeClauses = lotTerms.Select(term =>
                    {
                        string escaped = term.Replace("'", "''");
                        string pattern = term.Contains('%') ? escaped : $"%{escaped}%";
                        return $"LotNo LIKE '{pattern}'";
                    });
                    where += " And (" + string.Join(" OR ", likeClauses) + ")";
                }
                else
                {
                    where += " And (1=0)";
                }
            }
            else if (string.Equals(filterType, "LotNo Not Like", StringComparison.OrdinalIgnoreCase) && lotTerms.Count > 0)
            {
                var notLikeClauses = lotTerms.Select(term =>
                {
                    string escaped = term.Replace("'", "''");
                    string pattern = term.Contains('%') ? escaped : $"%{escaped}%";
                    return $"LotNo NOT LIKE '{pattern}'";
                });
                where += " And (" + string.Join(" AND ", notLikeClauses) + ")";
            }

            return where;
        }

        private static string BuildInClause(string column, IList<string>? values)
        {
            if (values == null || values.Count == 0)
                return string.Empty;

            var items = values
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .Select(v => "'" + v.Replace("'", "''") + "'")
                .ToList();

            if (items.Count == 0)
                return string.Empty;

            return $" And {column} In ({string.Join(",", items)})";
        }

        /// <summary>Matches MVC StockTellyController.StockTellyReport AskingQry logic.</summary>
        private static string BuildAskingQuery(StockTellyFilterDto filter)
        {
            float backPer = filter?.BackPer ?? 0;
            float backPlusMinus = filter?.BackPlusMinus ?? 0;
            float ratePer = filter?.RatePer ?? 0;
            float ratePlusMinus = filter?.RatePlusMinus ?? 0;

            if (backPer != 0)
            {
                return $" Rapa+(Rapa*({backPer})/100) AS AskingRate,(Rapa+(Rapa*({backPer})/100)) * Round((CONVERT(decimal(9,3),OnHandCarats )),3,1) AS AskingAmount,{backPer} As AskingBack ";
            }

            if (backPlusMinus != 0)
            {
                return $" Rapa+(Rapa*(ViewStockReport.back+{backPlusMinus})/100) AS AskingRate,(Rapa+(Rapa*(ViewStockReport.back+{backPlusMinus})/100)) * Round((CONVERT(decimal(9,3),OnHandCarats )),3,1) AS AskingAmount,ViewStockReport.Back+{backPlusMinus} As AskingBack ";
            }

            if (ratePer != 0)
            {
                return $" (ROUND(((Rate+(Rate*({ratePer})/100))/10)+.49,0))*10 AS AskingRate,(ROUND(((Rate+(Rate*({ratePer})/100))/10)+.49,0))*10 * Round((CONVERT(decimal(9,3),OnHandCarats )),3,1) AS AskingAmount,CASE WHEN Rapa = 0 OR Rapa IS NULL THEN 0 ELSE (ROUND(((Rate+(Rate*({ratePer})/100))/10)+.49,0))*10 * 100 / Rapa - 100 END AS AskingBack ";
            }

            if (ratePlusMinus != 0)
            {
                return $" Rate+{ratePlusMinus} AS AskingRate, ((rate+{ratePlusMinus}) * Round((CONVERT(decimal(9,3),OnHandCarats )),3,1)) AS AskingAmount,CASE WHEN Rapa = 0 OR Rapa IS NULL THEN 0 ELSE ((((Rate+{ratePlusMinus} )*100) / Rapa) - 100) END As AskingBack ";
            }

            return " Rate AS AskingRate,Back As AskingBack,Round((CONVERT(decimal(18, 2), Round((CONVERT(decimal(18, 3), OnHandCarats)), 3, 1) * ISNULL(Rate, 0))), 2, 1) AS AskingAmount ";
        }

        /// <summary>Resolve Excel columns by normalized header name, with positional fallback for legacy 6-column files.</summary>
        private static (int LotNo, int Pcs, int Carats, int OnHand, int MemoOut, int Rate, int Amount) ResolveImportColumns(DataTable table)
        {
            var byName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int c = 0; c < table.Columns.Count; c++)
            {
                var key = NormalizeHeader(table.Columns[c].ColumnName);
                if (!string.IsNullOrEmpty(key) && !byName.ContainsKey(key))
                    byName[key] = c;
            }

            int Find(int fallback, params string[] aliases)
            {
                foreach (var alias in aliases)
                {
                    if (byName.TryGetValue(alias, out int idx))
                        return idx;
                }
                return fallback >= 0 && fallback < table.Columns.Count ? fallback : -1;
            }

            int memoOutIdx = Find(-1, "memoout");
            bool hasMemoOut = memoOutIdx >= 0;

            return (
                LotNo: Find(0, "lotno", "lotnumber"),
                Pcs: Find(1, "pcs"),
                Carats: Find(2, "carats", "carat"),
                OnHand: Find(3, "onhand", "onhandcarats"),
                MemoOut: memoOutIdx,
                Rate: Find(hasMemoOut ? 5 : 4, "rate", "askingprice", "askingrate"),
                Amount: Find(hasMemoOut ? 6 : 5, "amount")
            );
        }

        private static string NormalizeHeader(string? header)
        {
            if (string.IsNullOrWhiteSpace(header))
                return string.Empty;

            var sb = new StringBuilder(header.Length);
            foreach (char ch in header)
            {
                if (char.IsLetterOrDigit(ch))
                    sb.Append(char.ToLowerInvariant(ch));
            }
            return sb.ToString();
        }

        private static double ParseExcelNumber(DataRow row, int columnIndex)
        {
            if (row == null || columnIndex < 0 || columnIndex >= row.Table.Columns.Count || row[columnIndex] == null || row[columnIndex] == DBNull.Value)
                return 0;

            var text = row[columnIndex].ToString();
            if (string.IsNullOrWhiteSpace(text))
                return 0;

            if (float.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var invariant))
                return Convert.ToDouble(invariant);

            if (float.TryParse(text, NumberStyles.Any, CultureInfo.CurrentCulture, out var current))
                return Convert.ToDouble(current);

            return 0;
        }

        private static (bool Success, DataTable? Table, string? ErrorMessage) ReadExcel(IFormFile file)
        {
            try
            {
                Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
                using var stream = file.OpenReadStream();
                using var excelReader = ExcelReaderFactory.CreateReader(stream);
                var conf = new ExcelDataSetConfiguration
                {
                    ConfigureDataTable = _ => new ExcelDataTableConfiguration
                    {
                        UseHeaderRow = true
                    }
                };

                var dataSet = excelReader.AsDataSet(conf);
                var table = dataSet.Tables.Count > 0 ? dataSet.Tables[0] : null;
                if (table == null)
                    return (false, null, "Excel is empty.");

                return (true, table, null);
            }
            catch (Exception ex)
            {
                return (false, null, ex.Message);
            }
        }
    }
}

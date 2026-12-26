using Dia_CoreAPI.DataAccess;
using Dia_CoreAPI.DTOs;
using Dia_CoreAPI.DTOs.Jewellery.JewelleryTransaction;
using Dia_CoreAPI.Repositories.Interfaces.Jewellery.JewelleryTransaction;
using Microsoft.Data.SqlClient;
using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using BasicDataDto = Dia_CoreAPI.DTOs.BasicDataDto;
using StockBasic = Dia_CoreAPI.DTOs.StockAccount.BasicDataDto;

namespace Dia_CoreAPI.Repositories.Classes.Jewellery.JewelleryTransaction
{
    public class JewelleryQuotationRepository : IJewelleryQuotationRepository
    {
        private readonly ISqlDataAccess _sqlDataAccess;

        public JewelleryQuotationRepository(ISqlDataAccess sqlDataAccess)
        {
            _sqlDataAccess = sqlDataAccess;
        }

        public async Task<int> CheckUserPermissionAsync(string userTypeId, string formName, string actionType, string companyId)
        {
            string where = actionType switch
            {
                "insert" => " InsertData = 1 ",
                "edit" => " EditData = 1 ",
                "delete" => " DeleteData = 1 ",
                "navigate" => " NavigateData = 1 ",
                "select" => " SelectData = 1 ",
                _ => string.Empty
            };

            var parameters = new Dictionary<string, object>
            {
                { "@UserTypeId", "'" + userTypeId + "'" },
                { "@FormName", "'" + formName + "'" },
                { "@Where", where }
            };

            var result = await _sqlDataAccess.SelectDataFromSP<PermissionCheck>(
                "GetUserPermission",
                parameters,
                companyId);

            return result.Count();
        }

        public async Task<List<JewelleryQuotationInvListDto>> GetListAsync(int pageNo, string companyId)
        {
            var parameters = new Dictionary<string, object>
            {
                { "@PageNo", pageNo }
            };

            var result = (await _sqlDataAccess.SelectDataFromSP<JewelleryQuotationInvListDto>(
                "GetJewelleryQuatInvDataUsingPageNo",
                parameters,
                companyId)).ToList();

            foreach (var row in result)
            {
                row.InvNo = StripHtmlToText(row.InvNo);
                if (string.IsNullOrWhiteSpace(row.Inv) && !string.IsNullOrWhiteSpace(row.InvNo))
                    row.Inv = row.InvNo;
                else
                    row.Inv = StripHtmlToText(row.Inv);
            }

            return result;
        }

        private static string? StripHtmlToText(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return value;

            var text = value.Trim();
            if (!text.Contains("<", StringComparison.Ordinal))
                return text;

            var open = text.IndexOf('>');
            var close = text.LastIndexOf('<');
            if (open >= 0 && close > open)
                text = text.Substring(open + 1, close - open - 1);

            text = System.Text.RegularExpressions.Regex.Replace(text, "<[^>]+>", string.Empty);
            return System.Net.WebUtility.HtmlDecode(text).Trim();
        }

        public async Task<JewelleryQuotationPageDataDto> GetPageDataAsync(string companyId)
        {
            var transactionData = await _sqlDataAccess.SelectDataFromSP<StockBasic>(
                "AllMasterDataForPurchase",
                new Dictionary<string, object>(),
                companyId);

            var list = transactionData.ToList();

            var settings = (await _sqlDataAccess.SelectRawSql<SettingRow>(
                "SELECT Name, Value FROM TabSettingMaster WHERE Name IN ('DefaultCurrency','DecimalinInvoiceAmount','VatApplicable','GSTApplicable')",
                companyId)).ToList();

            string? GetSetting(string name) =>
                settings.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase))?.Value;

            return new JewelleryQuotationPageDataDto
            {
                Type = MapBasic(list.Where(x => x.Type == "Type")),
                SubType = MapBasic(list.Where(x => x.Type == "SubType")),
                Category = MapBasic(list.Where(x => x.Type == "Category")),
                CurrencyList = MapBasic(list.Where(x => x.Type == "Currency")),
                BankAddressList = MapBasic(list.Where(x => x.Type == "Bank")),
                DefaultCurrencyCode = GetSetting("DefaultCurrency"),
                DecimalinInvoiceAmount = GetSetting("DecimalinInvoiceAmount") ?? "2",
                VatApplicable = string.Equals(GetSetting("VatApplicable"), "yes", StringComparison.OrdinalIgnoreCase),
                GstApplicable = string.Equals(GetSetting("GSTApplicable"), "yes", StringComparison.OrdinalIgnoreCase)
            };
        }

        private static List<BasicDataDto> MapBasic(IEnumerable<StockBasic> source)
        {
            return source.Select(x => new BasicDataDto
            {
                ID = x.ID,
                Type = x.Type,
                Priority = x.Priority,
                Name = x.Name,
                TextName = x.TextName
            }).ToList();
        }

        public async Task<JewelleryQuotationDetailDto?> GetDetailAsync(int id, string companyId)
        {
            var headerParams = new Dictionary<string, object>
            {
                { "@Where", $" tsp.TrnType = 'QJEW' AND Code = {id}" }
            };

            var header = await _sqlDataAccess.SelectDataFromSPSingle<JewelleryQuotationHeaderDto>(
                "GetSalepurRecord",
                headerParams,
                companyId);

            if (header == null)
                return null;

            // Ensure QJEW-specific columns are always populated from TabSalePur
            var extra = (await _sqlDataAccess.SelectRawSql<QuotationExtraHeaderRow>(
                $"SELECT ISNULL(GoldRate, 0) AS GoldRate, ISNULL(DiamondCostType, '') AS DiamondCostType, ISNULL(LabourCost, 0) AS LabourCost, ISNULL(BankDetailsCode, 0) AS BankDetailsCode, RoundDate, ISNULL(SalesPerson, '') AS SalesPerson FROM TabSalePur WHERE Code = {id}",
                companyId)).FirstOrDefault();

            if (extra != null)
            {
                header.GoldRate = extra.GoldRate;
                if (!string.IsNullOrWhiteSpace(extra.DiamondCostType))
                    header.DiamondCostType = extra.DiamondCostType;
                header.LabourCost = extra.LabourCost;
                if (header.BankID == 0) header.BankID = extra.BankDetailsCode;
                if (header.Address == 0) header.Address = extra.BankDetailsCode;
                if (header.RoundDate == null) header.RoundDate = extra.RoundDate;
                if (string.IsNullOrWhiteSpace(header.SalesPerson)) header.SalesPerson = extra.SalesPerson;
            }

            var itemParams = new Dictionary<string, object>
            {
                { "@Where", $" AND InvCode = {id}" }
            };

            var rawItems = (await _sqlDataAccess.SelectDataFromSP<JewQuatTranRow>(
                "GetSalepurTran_Sale",
                itemParams,
                companyId)).ToList();

            var items = rawItems.Select((row, idx) =>
            {
                float pcs = row.Pcs;
                if (pcs == 0 && row.Carats != 0)
                    pcs = row.Carats;

                return new JewelleryQuotationItemDto
                {
                    SrNo = idx + 1,
                    LotNo = !string.IsNullOrWhiteSpace(row.Stock_ID) ? row.Stock_ID : row.LotNo,
                    ItemName = row.ItemName,
                    Pcs = pcs,
                    Rate = row.Rate,
                    Less1 = (float)Math.Round(row.Less1, 2),
                    Less2 = (float)Math.Round(row.Less2, 2),
                    Less3 = (float)Math.Round(row.Less3, 2),
                    Amount = row.Amount,
                    ImagePath = row.ImagePath
                };
            }).ToList();

            return new JewelleryQuotationDetailDto
            {
                Header = header,
                Items = items
            };
        }

        public async Task<List<JewelleryQuotationStockOptionDto>> SearchStockAsync(string searchBy, string companyId)
        {
            var safe = (searchBy ?? string.Empty).Replace("'", "''");
            string sql = $"EXEC [GetJewStockDataForDropdown] @strWhere = ' AND (Stock_ID LIKE ''%{safe}%'')'";

            var rows = (await _sqlDataAccess.SelectRawSql<BasicDataDto>(sql, companyId)).ToList();

            return rows
                .Where(x => !string.IsNullOrWhiteSpace(x.Name))
                .Select(x => new JewelleryQuotationStockOptionDto
                {
                    id = x.Name,
                    text = x.Name
                })
                .ToList();
        }

        public async Task<List<JewelleryQuotationLotDetailDto>> GetLotDetailAsync(
            string lotNo,
            float sBaseRate,
            int curCode,
            string companyId)
        {
            var safeLot = (lotNo ?? string.Empty).Replace("'", "''");
            List<JewelleryQuotationLotDetailDto> rows;

            if (sBaseRate == 0 || Math.Abs(sBaseRate - 1f) < 0.0001f)
            {
                string sql = $"EXEC [GetLotNoDataForAll] @Type = 'JewSale', @Where = ' AND Stock_Id = ''{safeLot}'' '";
                rows = (await _sqlDataAccess.SelectRawSql<JewelleryQuotationLotDetailDto>(sql, companyId)).ToList();
            }
            else
            {
                string sCurOperator = await GetCurrencyDetailScalarNoTxAsync("SCurOperator", $" and ID={curCode}", companyId);
                string convOp = sCurOperator == "*" ? "/" : "*";
                string rateLiteral = sBaseRate.ToString(CultureInfo.InvariantCulture);

                string sql =
                    $"SELECT ItemName, Stock_ID, BalanceCarats3Dec, Rate {convOp} {rateLiteral} AS Rate, OnHandCarats3Dec AS Weight, " +
                    $"CAST(ROUND(Rate * BalanceCarats3Dec {convOp} {rateLiteral}, 2) AS float) AS Amount, ImagePath " +
                    $"FROM ViewJewelleryClosingStockDateWise(GETDATE()) WHERE 1=1 AND Stock_Id = '{safeLot}'";
                rows = (await _sqlDataAccess.SelectRawSql<JewelleryQuotationLotDetailDto>(sql, companyId)).ToList();
            }

            // Fallback to JewStockData if item has no closing stock row yet
            if (rows.Count == 0)
            {
                string fallbackSql = $"EXEC [GetLotNoDataForAll] @Type = 'JewStockData', @Where = ' AND Stock_ID = ''{safeLot}'' '";
                rows = (await _sqlDataAccess.SelectRawSql<JewelleryQuotationLotDetailDto>(fallbackSql, companyId)).ToList();
            }

            foreach (var r in rows)
            {
                if (string.IsNullOrWhiteSpace(r.LotNo) && !string.IsNullOrWhiteSpace(r.Stock_ID))
                    r.LotNo = r.Stock_ID;
                if (r.Pcs == 0 && r.Weight > 0)
                    r.Pcs = r.Weight;
            }

            return rows;
        }

        public async Task<List<JewelleryQuotationItemRateDto>> GetItemRatesAsync(string stockId, string companyId)
        {
            if (string.IsNullOrWhiteSpace(stockId))
                return new List<JewelleryQuotationItemRateDto>();

            var parameters = new Dictionary<string, object>
            {
                { "@Where", stockId.Trim() }
            };

            var rows = await _sqlDataAccess.SelectDataFromSP<JewelleryQuotationItemRateDto>(
                "SP_H_GetItemRatesPivot",
                parameters,
                companyId);

            return rows.ToList();
        }

        public async Task<JewelleryQuotationGridViewDto> GetItemFromListAsync(
            JewelleryQuotationGetItemFromListRequest request,
            string companyId)
        {
            var list = request.Items ?? new List<JewelleryQuotationItemDto>();
            string alert = string.Empty;

            if (string.IsNullOrWhiteSpace(request.LotNo))
                return BuildGridView(list, alert);

            var rawLots = request.LotNo
                .Replace("\r\n", ",")
                .Replace("\n", ",")
                .Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x.Trim())
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (rawLots.Count == 0)
                return BuildGridView(list, alert);

            string joined = string.Join("'',''", rawLots.Select(x => x.Replace("'", "''")));
            string strWhere = $" AND Stock_Id IN (''{joined}'')";

            List<JewelleryQuotationLotDetailDto> report;
            if (request.SBaseRate == 0 || Math.Abs(request.SBaseRate - 1f) < 0.0001f)
            {
                string sql = $"EXEC [GetLotNoDataForAll] @Type = 'JewSale', @Where = '{strWhere}'";
                report = (await _sqlDataAccess.SelectRawSql<JewelleryQuotationLotDetailDto>(sql, companyId)).ToList();
            }
            else
            {
                string sCurOperator = await GetCurrencyDetailScalarNoTxAsync("SCurOperator", $" and ID={request.CurCode}", companyId);
                string convOp = sCurOperator == "*" ? "/" : "*";
                string rateLiteral = request.SBaseRate.ToString(CultureInfo.InvariantCulture);
                string plainIn = string.Join("','", rawLots.Select(x => x.Replace("'", "''")));
                string sql =
                    $"SELECT ItemName, Stock_ID, BalanceCarats3Dec, Rate {convOp} {rateLiteral} AS Rate, OnHandCarats3Dec AS Weight, " +
                    $"CAST(ROUND(Rate * BalanceCarats3Dec {convOp} {rateLiteral}, 2) AS float) AS Amount, ImagePath " +
                    $"FROM ViewJewelleryClosingStockDateWise(GETDATE()) WHERE 1=1 AND Stock_Id IN ('{plainIn}')";
                report = (await _sqlDataAccess.SelectRawSql<JewelleryQuotationLotDetailDto>(sql, companyId)).ToList();
            }

            foreach (var row in report)
            {
                string stockId = row.Stock_ID ?? row.LotNo ?? string.Empty;
                float weight = row.Weight > 0 ? row.Weight : row.Pcs;

                if (weight < 0.05f)
                {
                    alert += $" StockID On Memo or Sold: {stockId}";
                    continue;
                }

                if (list.Any(x => string.Equals(x.LotNo, stockId, StringComparison.OrdinalIgnoreCase)))
                {
                    alert += $" StockID Already: {stockId}";
                    continue;
                }

                float amount = row.Amount > 0 ? row.Amount : weight * row.Rate;
                float l1 = request.Less1 != 0 ? amount * (100 + request.Less1) / 100f : amount;
                float l2 = request.Less2 != 0 ? l1 * (100 + request.Less2) / 100f : l1;
                float l3 = request.Less3 != 0 ? l2 * (100 + request.Less3) / 100f : l2;

                list.Add(new JewelleryQuotationItemDto
                {
                    LotNo = stockId,
                    ItemName = row.ItemName,
                    Pcs = weight,
                    Rate = row.Rate,
                    Less1 = request.Less1,
                    Less2 = request.Less2,
                    Less3 = request.Less3,
                    Amount = (float)Math.Round(l3, 2),
                    ImagePath = row.ImagePath
                });
            }

            return BuildGridView(list, alert);
        }

        private static JewelleryQuotationGridViewDto BuildGridView(List<JewelleryQuotationItemDto> list, string alert)
        {
            float totalPcs = 0;
            double totalRate = 0;
            double totalAmount = 0;

            for (int i = 0; i < list.Count; i++)
            {
                list[i].SrNo = i + 1;
                totalPcs += list[i].Pcs;
                totalRate += list[i].Rate;
                totalAmount += list[i].Amount;
            }

            return new JewelleryQuotationGridViewDto
            {
                TotalPcs = totalPcs,
                TotalRate = Math.Round(totalRate, 3),
                TotalAmount = Math.Round(totalAmount, 2),
                Alert = alert,
                ExcelData = list
            };
        }

        public async Task<(bool Success, string Message)> AddAsync(JewelleryQuotationSaveRequest request, string userId, string companyId)
        {
            var salePur = request.SalePur;
            var items = request.Items ?? new List<JewelleryQuotationItemDto>();

            if (items.Count == 0)
                return (false, "Please add at least one item.");

            string connectionString = await _sqlDataAccess.GetClientConnectionString(companyId);
            using var conn = new SqlConnection(connectionString);
            await conn.OpenAsync();
            using var trans = conn.BeginTransaction();

            try
            {
                int curCode = salePur.CurCode;
                float mCurBaseRate = salePur.BaseRate;
                float sCurBaseRate = salePur.SBaseRate;

                string mCurOperator = await ExecuteCurrencyDetailScalarAsync(conn, trans, "MCurOperator", " and ID=" + curCode);
                string sCurOperator = await ExecuteCurrencyDetailScalarAsync(conn, trans, "SCurOperator", " and ID=" + curCode);

                string mCurCodeStr = await ExecuteCurrencyDetailScalarAsync(conn, trans, "MCurID");
                string sCurCodeStr = await ExecuteCurrencyDetailScalarAsync(conn, trans, "SCurID");
                double.TryParse(mCurCodeStr, out double mCurCode);
                double.TryParse(sCurCodeStr, out double sCurCode);

                var netAmtRes = GetConvertAmount(curCode, salePur.NetAmount, mCurBaseRate, mCurOperator, sCurBaseRate, sCurOperator, mCurCode, sCurCode);
                float mToSCurRate = netAmtRes.SCurAmt != 0 ? Convert.ToSingle(netAmtRes.MCurAmt / netAmtRes.SCurAmt) : 1f;

                int.TryParse(userId, out int usercode);

                float finalMAmount = salePur.FinalMAmount;
                string mCurOperatorM = await ExecuteCurrencyDetailScalarAsync(conn, trans, "MCurOperator", " and ID=" + mCurCode);
                string sCurOperatorM = await ExecuteCurrencyDetailScalarAsync(conn, trans, "SCurOperator", " and ID=" + mCurCode);

                var finalAmtRes = GetConvertAmount(mCurCode, finalMAmount, 1, mCurOperatorM, mToSCurRate, sCurOperatorM, mCurCode, sCurCode);

                string invNoStr = await ExecuteCommonDataScalarAsync(conn, trans, "Inv", " And TrnType=''QJEW'' ");
                int.TryParse(invNoStr, out int maxInvNo);
                maxInvNo += 1;

                string billNo = string.IsNullOrWhiteSpace(salePur.BillNo) ? maxInvNo.ToString() : salePur.BillNo.Trim();
                bool outstanding = salePur.chkoldsale;
                bool stockEffected = !salePur.chkoldsale;

                await InsertSalePurQuatAsync(
                    conn, trans, maxInvNo, billNo, salePur, curCode, outstanding, stockEffected,
                    usercode, mCurBaseRate, finalAmtRes.MCurAmt, sCurBaseRate, finalAmtRes.SCurAmt,
                    finalMAmount, userId, companyId);

                string maxSpCodeStr = await ExecuteCommonDataScalarAsync(conn, trans, "SPCode");
                int.TryParse(maxSpCodeStr, out int maxSpCode);

                await InsertItemsAsync(
                    conn, trans, salePur, items, maxSpCode, curCode,
                    mCurBaseRate, sCurBaseRate, mCurOperator, sCurOperator,
                    mCurCode, sCurCode, stockEffected, usercode, userId, companyId);

                // Quotation (QJEW) does NOT post JV entries
                trans.Commit();
                return (true, "Jewellery Quotation Record Saved.");
            }
            catch (Exception ex)
            {
                trans.Rollback();
                return (false, ex.Message);
            }
        }

        public async Task<(bool Success, string Message)> EditAsync(JewelleryQuotationSaveRequest request, string userId, string companyId)
        {
            var salePur = request.SalePur;
            var items = request.Items ?? new List<JewelleryQuotationItemDto>();

            if (items.Count == 0)
                return (false, "Please add at least one item.");

            string connectionString = await _sqlDataAccess.GetClientConnectionString(companyId);
            using var conn = new SqlConnection(connectionString);
            await conn.OpenAsync();
            using var trans = conn.BeginTransaction();

            try
            {
                int code = salePur.Code;
                int curCode = salePur.CurCode;
                float mCurBaseRate = salePur.BaseRate;
                float sCurBaseRate = salePur.SBaseRate;

                string mCurOperator = await ExecuteCurrencyDetailScalarAsync(conn, trans, "MCurOperator", " and ID=" + curCode);
                string sCurOperator = await ExecuteCurrencyDetailScalarAsync(conn, trans, "SCurOperator", " and ID=" + curCode);

                string mCurCodeStr = await ExecuteCurrencyDetailScalarAsync(conn, trans, "MCurID");
                string sCurCodeStr = await ExecuteCurrencyDetailScalarAsync(conn, trans, "SCurID");
                double.TryParse(mCurCodeStr, out double mCurCode);
                double.TryParse(sCurCodeStr, out double sCurCode);

                var netAmtRes = GetConvertAmount(curCode, salePur.NetAmount, mCurBaseRate, mCurOperator, sCurBaseRate, sCurOperator, mCurCode, sCurCode);
                float mToSCurRate = netAmtRes.SCurAmt != 0 ? Convert.ToSingle(netAmtRes.MCurAmt / netAmtRes.SCurAmt) : 1f;

                int.TryParse(userId, out int usercode);

                float finalMAmount = salePur.FinalMAmount;
                string mCurOperatorM = await ExecuteCurrencyDetailScalarAsync(conn, trans, "MCurOperator", " and ID=" + mCurCode);
                string sCurOperatorM = await ExecuteCurrencyDetailScalarAsync(conn, trans, "SCurOperator", " and ID=" + mCurCode);

                var finalAmtRes = GetConvertAmount(mCurCode, finalMAmount, 1, mCurOperatorM, mToSCurRate, sCurOperatorM, mCurCode, sCurCode);

                bool outstanding = salePur.chkoldsale;
                bool stockEffected = !salePur.chkoldsale;

                int.TryParse(salePur.InvNo, out int invNo);

                await UpdateSalePurQuatAsync(
                    conn, trans, code, invNo, salePur, curCode, outstanding, stockEffected,
                    usercode, mCurBaseRate, finalAmtRes.MCurAmt, sCurBaseRate, finalAmtRes.SCurAmt,
                    finalMAmount, userId, companyId);

                using (var delCmd = new SqlCommand("SP_DeleteSalePurTran", conn, trans))
                {
                    delCmd.CommandType = CommandType.StoredProcedure;
                    delCmd.Parameters.Add(new SqlParameter("@InvCode", code));
                    await delCmd.ExecuteNonQueryAsync();
                }

                await InsertItemsAsync(
                    conn, trans, salePur, items, code, curCode,
                    mCurBaseRate, sCurBaseRate, mCurOperator, sCurOperator,
                    mCurCode, sCurCode, stockEffected, usercode, userId, companyId);

                trans.Commit();
                return (true, "Jewellery Quotation Record Updated.");
            }
            catch (Exception ex)
            {
                trans.Rollback();
                return (false, ex.Message);
            }
        }

        public async Task<(bool Success, string Message)> DeleteAsync(int id, string userId, string companyId)
        {
            string connectionString = await _sqlDataAccess.GetClientConnectionString(companyId);
            using var conn = new SqlConnection(connectionString);
            await conn.OpenAsync();
            using var trans = conn.BeginTransaction();

            try
            {
                int payRecCount = 0;
                try
                {
                    using var payCmd = new SqlCommand("GetPayRecCount", conn, trans);
                    payCmd.CommandType = CommandType.StoredProcedure;
                    payCmd.Parameters.Add(new SqlParameter("@Where", " And InvCode = " + id));
                    var res = await payCmd.ExecuteScalarAsync();
                    int.TryParse(res?.ToString(), out payRecCount);
                }
                catch
                {
                    payRecCount = 0;
                }

                if (payRecCount > 0)
                    return (false, "Here are Payments entries against This Invoice. So Invoice cannot be Deleted.");

                using (var checkCmd = new SqlCommand("GetSalepurCode", conn, trans))
                {
                    checkCmd.CommandType = CommandType.StoredProcedure;
                    checkCmd.Parameters.Add(new SqlParameter("@Where", " AND Code = " + id));
                    using var reader = await checkCmd.ExecuteReaderAsync();
                    if (!await reader.ReadAsync())
                        return (false, "Record not found.");
                }

                using (var delSp = new SqlCommand("SP_DeleteSalePur", conn, trans))
                {
                    delSp.CommandType = CommandType.StoredProcedure;
                    delSp.Parameters.Add(new SqlParameter("@code", id));
                    await delSp.ExecuteNonQueryAsync();
                }

                using (var delTran = new SqlCommand("SP_DeleteSalePurTran", conn, trans))
                {
                    delTran.CommandType = CommandType.StoredProcedure;
                    delTran.Parameters.Add(new SqlParameter("@InvCode", id));
                    await delTran.ExecuteNonQueryAsync();
                }

                trans.Commit();
                return (true, "Record Deleted.");
            }
            catch (Exception ex)
            {
                trans.Rollback();
                return (false, ex.Message);
            }
        }

        public async Task<JewelleryPurchasePrintViewDto?> GetPrintViewAsync(string invNo, string companyId)
        {
            string where = $"tsp.TrnType = ''QJEW'' AND tsp.InvNo = ''{invNo}''";
            string sql = $"EXEC GetSalepurRecordWithDetailsForINV @Where = '{where}'";

            var rows = (await _sqlDataAccess.SelectDataAdoDynamic(sql, companyId)).ToList();
            if (rows.Count == 0 || rows[0] is not IDictionary<string, object> header)
                return null;

            var stockSymbol = await _sqlDataAccess.ExecuteQuerySingle<string>(
                "SELECT Value FROM TabSettingMaster WHERE Name = 'SSymbol'",
                new { },
                companyId) ?? "USD";
            var masterSymbol = await _sqlDataAccess.ExecuteQuerySingle<string>(
                "SELECT Value FROM TabSettingMaster WHERE Name = 'MSymbol'",
                new { },
                companyId) ?? "INR";

            var sCurParam = new Dictionary<string, object> { { "@Type", "SCurID" }, { "@Where", "" } };
            var sCurIdText = await _sqlDataAccess.SelectDataFromSPSingle<string>("GetCurrencyDetail", sCurParam, companyId);
            float.TryParse(sCurIdText, out var sCurId);

            string? entrySymbol = GetPrintDictString(header, "Symbol");
            if (string.IsNullOrWhiteSpace(entrySymbol))
            {
                var curCodeText = GetPrintDictString(header, "CurCode");
                if (float.TryParse(curCodeText, NumberStyles.Any, CultureInfo.InvariantCulture, out var curCode))
                    entrySymbol = Math.Abs(curCode - sCurId) < 0.0001f ? stockSymbol : masterSymbol;
            }

            string currency =
                string.Equals(entrySymbol, stockSymbol, StringComparison.OrdinalIgnoreCase)
                || string.Equals(entrySymbol, "USD", StringComparison.OrdinalIgnoreCase)
                    ? stockSymbol
                    : masterSymbol;

            bool useStockAmount =
                string.Equals(currency, stockSymbol, StringComparison.OrdinalIgnoreCase)
                || string.Equals(currency, "USD", StringComparison.OrdinalIgnoreCase);

            DateTime? trnDate = GetPrintDictDate(header, "TrnDate");
            DateTime? roundDate = GetPrintDictDate(header, "RoundDate");
            DateTime? dueDate = GetPrintDictDate(header, "DueDate");

            var result = new JewelleryPurchasePrintViewDto
            {
                InvNo = GetPrintDictString(header, "InvNo"),
                BillNo = GetPrintDictString(header, "BillNo"),
                TrnDate = trnDate?.ToString("MM/dd/yyyy"),
                RoundDate = roundDate?.ToString("MM/dd/yyyy"),
                DueDays = short.TryParse(GetPrintDictString(header, "DueDays"), out var dd) ? dd : (short)0,
                DueDate = dueDate?.ToString("MM/dd/yyyy"),
                Currency = currency,
                StockSymbol = stockSymbol,
                MasterSymbol = masterSymbol,
                PartyName = GetPrintDictString(header, "PartyName"),
                AddressLine1 = GetPrintDictString(header, "AddressLine1"),
                AddressLine2 = GetPrintDictString(header, "AddressLine2"),
                AddressLine3 = await Dia_CoreAPI.Utilities.PartyAddressHelper.EnrichAddressLine3Async(
                    _sqlDataAccess, companyId, GetPrintDictString(header, "PartyName"), GetPrintDictString(header, "PartyCode"),
                    GetPrintDictString(header, "AddressLine1"), GetPrintDictString(header, "AddressLine2"), GetPrintDictString(header, "AddressLine3")),
                SalesPerson = GetPrintDictString(header, "SalesPersons", "SalesPerson"),
                ContactPerson = GetPrintDictString(header, "ContactPerson"),
                ShipVia = GetPrintDictString(header, "ShipVia"),
                Tracking = GetPrintDictString(header, "Tracking"),
                bnm = GetPrintDictString(header, "bnm"),
                BankAccNo = GetPrintDictString(header, "BankAccNo"),
                ABARoutingNumber = GetPrintDictString(header, "ABARoutingNumber"),
                SwiftCode = GetPrintDictString(header, "SwiftCode"),
                ZelleID = GetPrintDictString(header, "ZelleID"),
                IbanNo = GetPrintDictString(header, "IbanNo"),
                Items = new List<JewelleryPurchasePrintItemDto>()
            };

            foreach (var rowObj in rows)
            {
                if (rowObj is not IDictionary<string, object> row)
                    continue;

                double jewelleryFAmount = GetPrintDictDouble(row, "JewelleryFAmount");
                double masterAmt = GetPrintDictDouble(row, "MasterCurrencyAmount");
                double displayAmount = useStockAmount ? jewelleryFAmount : masterAmt;

                byte[]? imgBytes = null;
                foreach (var kvp in row)
                {
                    if ((string.Equals(kvp.Key, "ImageFullPath", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(kvp.Key, "ImagePath", StringComparison.OrdinalIgnoreCase))
                        && kvp.Value is byte[] b && b.Length > 0)
                    {
                        imgBytes = b;
                        break;
                    }
                }

                string? imagePath = imgBytes != null
                    ? $"data:image/png;base64,{Convert.ToBase64String(imgBytes)}"
                    : GetPrintDictString(row, "ImagePath");

                double gross = GetPrintDictDouble(row, "GrossWeight");
                double net = GetPrintDictDouble(row, "NetWeight");
                double carats = GetPrintDictDouble(row, "Carats");
                double finalJew = GetPrintDictDouble(row, "FinalJewAmount");

                result.Items.Add(new JewelleryPurchasePrintItemDto
                {
                    StockNo = GetPrintDictString(row, "lotno", "LotNo", "Lotno"),
                    Description = GetPrintDictString(row, "ItemName"),
                    Qty = (int)GetPrintDictDouble(row, "Pcs"),
                    Weight = carats,
                    GrossWeight = gross != 0 ? gross : null,
                    NetWeight = net != 0 ? net : null,
                    PricePerCarat = finalJew,
                    FinalJewAmount = finalJew,
                    Amount = displayAmount,
                    ImagePath = imagePath
                });
            }

            return result;
        }

        #region Private SP Helpers

        private async Task InsertSalePurQuatAsync(
            SqlConnection conn,
            SqlTransaction trans,
            int maxInvNo,
            string billNo,
            JewelleryQuotationHeaderDto sp,
            int curCode,
            bool outstanding,
            bool stockEffected,
            int usercode,
            float mCurBaseRate,
            double mCurFinalAmt,
            float sCurBaseRate,
            double sCurFinalAmt,
            float finalMAmount,
            string userId,
            string companyId)
        {
            using var cmd = new SqlCommand("SP_InsertSalePurQuat", conn, trans);
            cmd.CommandType = CommandType.StoredProcedure;
            cmd.Parameters.Add(new SqlParameter("@InvNo", maxInvNo));
            cmd.Parameters.Add(new SqlParameter("@BillNo", billNo));
            cmd.Parameters.Add(new SqlParameter("@TrnType", "QJEW"));
            cmd.Parameters.Add(new SqlParameter("@InvType", sp.InvType ?? ""));
            cmd.Parameters.Add(new SqlParameter("@Category", sp.Category ?? ""));
            cmd.Parameters.Add(new SqlParameter("@TrnDate", sp.TrnDate));
            cmd.Parameters.Add(new SqlParameter("@DueDays", sp.DueDays));
            cmd.Parameters.Add(new SqlParameter("@DueDate", sp.DueDate));
            cmd.Parameters.Add(new SqlParameter("@PartyCode", sp.PartyCode));
            cmd.Parameters.Add(new SqlParameter("@SellerCode", (long)0));
            cmd.Parameters.Add(new SqlParameter("@Term", sp.Term ?? ""));
            cmd.Parameters.Add(new SqlParameter("@CountryCode", "0"));
            cmd.Parameters.Add(new SqlParameter("@BrokerCode", sp.BrokerCode ?? 0L));
            cmd.Parameters.Add(new SqlParameter("@BrokerPer", sp.BrokerPer));
            cmd.Parameters.Add(new SqlParameter("@BrokerAmount", sp.BrokerAmount));
            cmd.Parameters.Add(new SqlParameter("@AdatCode", (double)(sp.AdatCode ?? 0L)));
            cmd.Parameters.Add(new SqlParameter("@AdatPer", sp.AdatPer));
            cmd.Parameters.Add(new SqlParameter("@AdatAmount", sp.AdatAmount));
            cmd.Parameters.Add(new SqlParameter("@TotCts", sp.TotCts));
            cmd.Parameters.Add(new SqlParameter("@TotAmount", Math.Round(sp.TotAmount, 4)));
            cmd.Parameters.Add(new SqlParameter("@NetAmount", Math.Round(sp.NetAmount, 4)));
            cmd.Parameters.Add(new SqlParameter("@NetMAmount", sp.NetMAmount));
            cmd.Parameters.Add(new SqlParameter("@PlusMinAmount", Math.Round(sp.PlusMinusAmount, 4)));
            cmd.Parameters.Add(new SqlParameter("@RoundAmount", Math.Round(sp.RoundAmount, 4)));
            cmd.Parameters.Add(new SqlParameter("@FinalAmount", Math.Round(finalMAmount, 4)));
            cmd.Parameters.Add(new SqlParameter("@FinalPayRecAmount", sp.FinalMPayRecAmount));
            cmd.Parameters.Add(new SqlParameter("@BaseRate", Math.Round(sp.BaseRate, 4)));
            cmd.Parameters.Add(new SqlParameter("@Disc", sp.InvDisc ?? ""));
            cmd.Parameters.Add(new SqlParameter("@CurCode", curCode.ToString()));
            cmd.Parameters.Add(new SqlParameter("@OutStanding", outstanding));
            cmd.Parameters.Add(new SqlParameter("@StockEffected", stockEffected));
            cmd.Parameters.Add(new SqlParameter("@Brokerage", false));
            cmd.Parameters.Add(new SqlParameter("@Commission", false));
            cmd.Parameters.Add(new SqlParameter("@Cheque", false));
            cmd.Parameters.Add(new SqlParameter("@UserCode", usercode));
            cmd.Parameters.Add(new SqlParameter("@MasterCurrencyRate", Math.Round(mCurBaseRate, 4)));
            cmd.Parameters.Add(new SqlParameter("@MasterCurrencyFinalAmount", Math.Round(mCurFinalAmt, 4)));
            cmd.Parameters.Add(new SqlParameter("@StockCurrencyRate", Math.Round(sCurBaseRate, 4)));
            cmd.Parameters.Add(new SqlParameter("@StockCurrencyFinalAmount", Math.Round(sCurFinalAmt, 4)));
            cmd.Parameters.Add(new SqlParameter("@ExpPartyCode", (int)sp.ExpPartyCode));
            cmd.Parameters.Add(new SqlParameter("@RoundDate", sp.RoundDate ?? sp.TrnDate));
            cmd.Parameters.Add(new SqlParameter("@DivideDays", sp.DivideDays));
            cmd.Parameters.Add(new SqlParameter("@InterestPer", sp.InterestPer));
            cmd.Parameters.Add(new SqlParameter("@VatPer", sp.VatPer));
            cmd.Parameters.Add(new SqlParameter("@VatAmount", sp.VatAmount));
            cmd.Parameters.Add(new SqlParameter("@InvDescription", sp.InvDisc ?? ""));
            cmd.Parameters.Add(new SqlParameter("@BankName", (long)0));
            cmd.Parameters.Add(new SqlParameter("@SubType", sp.SubType ?? ""));
            cmd.Parameters.Add(new SqlParameter("@Address", sp.Address != 0 ? sp.Address : sp.BankID));
            cmd.Parameters.Add(new SqlParameter("@ShipVia", sp.ShipVia ?? ""));
            cmd.Parameters.Add(new SqlParameter("@DeliverTo", sp.DeliverTo ?? ""));
            cmd.Parameters.Add(new SqlParameter("@Tracking", sp.Tracking ?? ""));
            cmd.Parameters.Add(new SqlParameter("@SalesPerson", sp.SalesPerson ?? ""));
            cmd.Parameters.Add(new SqlParameter("@LabCharges", sp.LabCharges));
            cmd.Parameters.Add(new SqlParameter("@FreightCharges", sp.FreightCharges));
            cmd.Parameters.Add(new SqlParameter("@Duedays1", (short)0));
            cmd.Parameters.Add(new SqlParameter("@Duedays2", (short)0));
            cmd.Parameters.Add(new SqlParameter("@CGSTPer", sp.CGSTPer));
            cmd.Parameters.Add(new SqlParameter("@CGSTAmount", sp.CGSTAmt));
            cmd.Parameters.Add(new SqlParameter("@SGSTPer", sp.SGSTPer));
            cmd.Parameters.Add(new SqlParameter("@SGSTAmount", sp.SGSTAmt));
            cmd.Parameters.Add(new SqlParameter("@IGSTPer", sp.IGSTPer));
            cmd.Parameters.Add(new SqlParameter("@IGSTAmount", sp.IGSTAmt));
            cmd.Parameters.Add(new SqlParameter("@CreatedBy", userId ?? ""));
            cmd.Parameters.Add(new SqlParameter("@CompanyID", companyId));
            cmd.Parameters.Add(new SqlParameter("@GoldRate", sp.GoldRate));
            cmd.Parameters.Add(new SqlParameter("@DiamondCostType", sp.DiamondCostType ?? "AskingRate"));
            cmd.Parameters.Add(new SqlParameter("@LabourCost", sp.LabourCost));
            cmd.Parameters.Add(new SqlParameter("@ActionType", "insert"));

            await cmd.ExecuteNonQueryAsync();
        }

        private async Task UpdateSalePurQuatAsync(
            SqlConnection conn,
            SqlTransaction trans,
            int code,
            int invNo,
            JewelleryQuotationHeaderDto sp,
            int curCode,
            bool outstanding,
            bool stockEffected,
            int usercode,
            float mCurBaseRate,
            double mCurFinalAmt,
            float sCurBaseRate,
            double sCurFinalAmt,
            float finalMAmount,
            string userId,
            string companyId)
        {
            using var cmd = new SqlCommand("SP_UpdateSalePurQuat", conn, trans);
            cmd.CommandType = CommandType.StoredProcedure;
            cmd.Parameters.Add(new SqlParameter("@code", (long)code));
            cmd.Parameters.Add(new SqlParameter("@invno", (long)invNo));
            cmd.Parameters.Add(new SqlParameter("@BillNo", sp.BillNo ?? invNo.ToString()));
            cmd.Parameters.Add(new SqlParameter("@TrnType", "QJEW"));
            cmd.Parameters.Add(new SqlParameter("@invtype", sp.InvType ?? ""));
            cmd.Parameters.Add(new SqlParameter("@Category", sp.Category ?? ""));
            cmd.Parameters.Add(new SqlParameter("@Trndate", sp.TrnDate));
            cmd.Parameters.Add(new SqlParameter("@duedays", sp.DueDays));
            cmd.Parameters.Add(new SqlParameter("@duedate", sp.DueDate));
            cmd.Parameters.Add(new SqlParameter("@partycode", sp.PartyCode));
            cmd.Parameters.Add(new SqlParameter("@SellerCode", (long)0));
            cmd.Parameters.Add(new SqlParameter("@term", sp.Term ?? ""));
            cmd.Parameters.Add(new SqlParameter("@countrycode", "0"));
            cmd.Parameters.Add(new SqlParameter("@brokercode", sp.BrokerCode ?? 0L));
            cmd.Parameters.Add(new SqlParameter("@brokerper", sp.BrokerPer));
            cmd.Parameters.Add(new SqlParameter("@BrokerAmount", sp.BrokerAmount));
            cmd.Parameters.Add(new SqlParameter("@Adatcode", sp.AdatCode ?? 0L));
            cmd.Parameters.Add(new SqlParameter("@Adatper", sp.AdatPer));
            cmd.Parameters.Add(new SqlParameter("@AdatAmount", sp.AdatAmount));
            cmd.Parameters.Add(new SqlParameter("@totcts", sp.TotCts));
            cmd.Parameters.Add(new SqlParameter("@totamount", Math.Round(sp.TotAmount, 4)));
            cmd.Parameters.Add(new SqlParameter("@netamount", Math.Round(sp.NetAmount, 4)));
            cmd.Parameters.Add(new SqlParameter("@NetMAmount", sp.NetMAmount));
            cmd.Parameters.Add(new SqlParameter("@plusminamount", Math.Round(sp.PlusMinusAmount, 4)));
            cmd.Parameters.Add(new SqlParameter("@RoundAmount", Math.Round(sp.RoundAmount, 4)));
            cmd.Parameters.Add(new SqlParameter("@finalamount", Math.Round(finalMAmount, 4)));
            cmd.Parameters.Add(new SqlParameter("@FinalPayRecAmount", sp.FinalMPayRecAmount));
            cmd.Parameters.Add(new SqlParameter("@baserate", Math.Round(sp.BaseRate, 4)));
            cmd.Parameters.Add(new SqlParameter("@disc", sp.InvDisc ?? ""));
            cmd.Parameters.Add(new SqlParameter("@CurCode", curCode.ToString()));
            cmd.Parameters.Add(new SqlParameter("@OutStanding", outstanding));
            cmd.Parameters.Add(new SqlParameter("@StockEffected", stockEffected));
            cmd.Parameters.Add(new SqlParameter("@Brokerage", false));
            cmd.Parameters.Add(new SqlParameter("@Commission", false));
            cmd.Parameters.Add(new SqlParameter("@Cheque", false));
            cmd.Parameters.Add(new SqlParameter("@UserCode", usercode));
            cmd.Parameters.Add(new SqlParameter("@ModifyBy", userId ?? ""));
            cmd.Parameters.Add(new SqlParameter("@ModifyOn", ""));
            cmd.Parameters.Add(new SqlParameter("@MasterCurrencyRate", Math.Round(mCurBaseRate, 4)));
            cmd.Parameters.Add(new SqlParameter("@MasterCurrencyFinalAmount", Math.Round(mCurFinalAmt, 4)));
            cmd.Parameters.Add(new SqlParameter("@StockCurrencyRate", Math.Round(sCurBaseRate, 4)));
            cmd.Parameters.Add(new SqlParameter("@StockCurrencyFinalAmount", Math.Round(sCurFinalAmt, 4)));
            cmd.Parameters.Add(new SqlParameter("@ExpPartyCode", (int)sp.ExpPartyCode));
            cmd.Parameters.Add(new SqlParameter("@RoundDate", sp.RoundDate ?? sp.TrnDate));
            cmd.Parameters.Add(new SqlParameter("@DivideDays", sp.DivideDays));
            cmd.Parameters.Add(new SqlParameter("@InterestPer", sp.InterestPer));
            cmd.Parameters.Add(new SqlParameter("@VatPer", sp.VatPer));
            cmd.Parameters.Add(new SqlParameter("@VatAmount", sp.VatAmount));
            cmd.Parameters.Add(new SqlParameter("@InvDescription", sp.InvDisc ?? ""));
            cmd.Parameters.Add(new SqlParameter("@BankName", (long)0));
            cmd.Parameters.Add(new SqlParameter("@SubType", sp.SubType ?? ""));
            cmd.Parameters.Add(new SqlParameter("@ShipVia", sp.ShipVia ?? ""));
            cmd.Parameters.Add(new SqlParameter("@DeliverTo", sp.DeliverTo ?? ""));
            cmd.Parameters.Add(new SqlParameter("@Tracking", sp.Tracking ?? ""));
            cmd.Parameters.Add(new SqlParameter("@SalesPerson", sp.SalesPerson ?? ""));
            cmd.Parameters.Add(new SqlParameter("@LabCharges", sp.LabCharges));
            cmd.Parameters.Add(new SqlParameter("@FreightCharges", sp.FreightCharges));
            cmd.Parameters.Add(new SqlParameter("@Duedays1", (short)0));
            cmd.Parameters.Add(new SqlParameter("@Duedays2", (short)0));
            cmd.Parameters.Add(new SqlParameter("@CGSTPer", sp.CGSTPer));
            cmd.Parameters.Add(new SqlParameter("@CGSTAmount", sp.CGSTAmt));
            cmd.Parameters.Add(new SqlParameter("@SGSTPer", sp.SGSTPer));
            cmd.Parameters.Add(new SqlParameter("@SGSTAmount", sp.SGSTAmt));
            cmd.Parameters.Add(new SqlParameter("@IGSTPer", sp.IGSTPer));
            cmd.Parameters.Add(new SqlParameter("@IGSTAmount", sp.IGSTAmt));
            cmd.Parameters.Add(new SqlParameter("@CompanyID", companyId));
            cmd.Parameters.Add(new SqlParameter("@BankID", sp.BankID != 0 ? sp.BankID : sp.Address));
            cmd.Parameters.Add(new SqlParameter("@GoldRate", sp.GoldRate));
            cmd.Parameters.Add(new SqlParameter("@DiamondCostType", sp.DiamondCostType ?? "AskingRate"));
            cmd.Parameters.Add(new SqlParameter("@LabourCost", sp.LabourCost));

            await cmd.ExecuteNonQueryAsync();
        }

        private async Task InsertItemsAsync(
            SqlConnection conn,
            SqlTransaction trans,
            JewelleryQuotationHeaderDto salePur,
            List<JewelleryQuotationItemDto> items,
            int maxSpCode,
            int curCode,
            float mCurBaseRate,
            float sCurBaseRate,
            string mCurOperator,
            string sCurOperator,
            double mCurCode,
            double sCurCode,
            bool stockEffected,
            int usercode,
            string userId,
            string companyId)
        {
            foreach (var im in items)
            {
                var amtRes = GetConvertAmount(curCode, im.Amount, mCurBaseRate, mCurOperator, sCurBaseRate, sCurOperator, mCurCode, sCurCode);

                string lotNo = im.LotNo ?? string.Empty;
                string itemCodeStr = await ExecuteCommonDataScalarAsync(
                    conn, trans, "StockCode", " AND Stock_ID = ''" + lotNo.Replace("'", "''") + "''");
                int.TryParse(itemCodeStr, out int maxItemCode);

                using var cmd = new SqlCommand("SP_InsertSalePurTran", conn, trans);
                cmd.CommandType = CommandType.StoredProcedure;
                cmd.Parameters.Add(new SqlParameter("@SPdate", salePur.TrnDate));
                cmd.Parameters.Add(new SqlParameter("@TrnType", "QJEW"));
                cmd.Parameters.Add(new SqlParameter("@InvType", salePur.InvType ?? ""));
                cmd.Parameters.Add(new SqlParameter("@InvCode", maxSpCode));
                cmd.Parameters.Add(new SqlParameter("@ItemCode", maxItemCode));
                cmd.Parameters.Add(new SqlParameter("@ItemName", im.ItemName ?? ""));
                cmd.Parameters.Add(new SqlParameter("@Carats", (float)Math.Round(im.Pcs, 3)));
                cmd.Parameters.Add(new SqlParameter("@Pcs", (float)Math.Round(im.Pcs, 3)));
                cmd.Parameters.Add(new SqlParameter("@Rate", Math.Round(im.Rate, 2)));
                cmd.Parameters.Add(new SqlParameter("@MRP", 0f));
                cmd.Parameters.Add(new SqlParameter("@PMRPDown", 0d));
                cmd.Parameters.Add(new SqlParameter("@ReturnCarats", 0d));
                cmd.Parameters.Add(new SqlParameter("@IssueCarats", 0d));
                cmd.Parameters.Add(new SqlParameter("@amount", Math.Round(im.Amount, 2)));
                cmd.Parameters.Add(new SqlParameter("@ExportNo", ""));
                cmd.Parameters.Add(new SqlParameter("@Less1", im.Less1));
                cmd.Parameters.Add(new SqlParameter("@Less2", im.Less2));
                cmd.Parameters.Add(new SqlParameter("@Less3", im.Less3));
                cmd.Parameters.Add(new SqlParameter("@CurCode", salePur.CurCode.ToString()));
                cmd.Parameters.Add(new SqlParameter("@memotrancode", 0f));
                cmd.Parameters.Add(new SqlParameter("@StockEffected", stockEffected));
                cmd.Parameters.Add(new SqlParameter("@ExportDone", false));
                cmd.Parameters.Add(new SqlParameter("@spcarats", 0f));
                cmd.Parameters.Add(new SqlParameter("@FItemCode", 0));
                cmd.Parameters.Add(new SqlParameter("@TItemCode", 0));
                cmd.Parameters.Add(new SqlParameter("@FItemRate", 0.0));
                cmd.Parameters.Add(new SqlParameter("@TItemRate", 0.0));
                cmd.Parameters.Add(new SqlParameter("@FromSuratCode", 0));
                cmd.Parameters.Add(new SqlParameter("@AssorterCode", 0));
                cmd.Parameters.Add(new SqlParameter("@RoughCode", 0));
                cmd.Parameters.Add(new SqlParameter("@MemoRemark", ""));
                cmd.Parameters.Add(new SqlParameter("@UserCode", usercode));
                cmd.Parameters.Add(new SqlParameter("@MasterCurrencyRate", Math.Round(mCurBaseRate, 4)));
                cmd.Parameters.Add(new SqlParameter("@MasterCurrencyAmount", Math.Round(amtRes.MCurAmt, 2)));
                cmd.Parameters.Add(new SqlParameter("@StockCurrencyRate", Math.Round(sCurBaseRate, 4)));
                cmd.Parameters.Add(new SqlParameter("@StockCurrencyAmount", Math.Round(amtRes.SCurAmt, 2)));
                cmd.Parameters.Add(new SqlParameter("@CreatedBy", userId ?? ""));
                cmd.Parameters.Add(new SqlParameter("@CompanyID", int.Parse(companyId)));
                cmd.Parameters.Add(new SqlParameter("@PShape", ""));
                cmd.Parameters.Add(new SqlParameter("@PSize", ""));
                cmd.Parameters.Add(new SqlParameter("@PSieve", ""));
                cmd.Parameters.Add(new SqlParameter("@PColor", ""));
                cmd.Parameters.Add(new SqlParameter("@PClarity", ""));
                cmd.Parameters.Add(new SqlParameter("@COGS", 0.0f));
                cmd.Parameters.Add(new SqlParameter("@StockType", "Jewellery"));
                cmd.Parameters.Add(new SqlParameter("@InvDescription", ""));
                cmd.Parameters.Add(new SqlParameter("@ActionType", "insert"));

                await cmd.ExecuteNonQueryAsync();
            }
        }

        private async Task<string> ExecuteCommonDataScalarAsync(SqlConnection conn, SqlTransaction trans, string type, string where = "")
        {
            using var cmd = new SqlCommand("GetAllCommonData", conn, trans);
            cmd.CommandType = CommandType.StoredProcedure;
            cmd.Parameters.Add(new SqlParameter("@Type", type));
            cmd.Parameters.Add(new SqlParameter("@Where", where?.Replace("''", "'") ?? ""));
            var result = await cmd.ExecuteScalarAsync();
            return result?.ToString() ?? string.Empty;
        }

        private async Task<string> ExecuteCurrencyDetailScalarAsync(SqlConnection conn, SqlTransaction trans, string type, string where = "")
        {
            using var cmd = new SqlCommand("GetCurrencyDetail", conn, trans);
            cmd.CommandType = CommandType.StoredProcedure;
            cmd.Parameters.Add(new SqlParameter("@Type", type));
            cmd.Parameters.Add(new SqlParameter("@Where", where?.Replace("''", "'") ?? ""));
            var result = await cmd.ExecuteScalarAsync();
            return result?.ToString() ?? string.Empty;
        }

        private async Task<string> GetCurrencyDetailScalarNoTxAsync(string type, string where, string companyId)
        {
            var param = new Dictionary<string, object>
            {
                { "@Type", type },
                { "@Where", where }
            };
            return await _sqlDataAccess.SelectDataFromSPSingle<string>("GetCurrencyDetail", param, companyId) ?? "*";
        }

        private static (double MCurAmt, double SCurAmt) GetConvertAmount(
            double curCode,
            double amount,
            double mCurBaseRate,
            string mCurOperator,
            double sCurBaseRate,
            string sCurOperator,
            double mCurCode,
            double sCurCode)
        {
            double mCurAmt;
            double sCurAmt;

            if (Math.Abs(curCode - mCurCode) < 0.0001)
            {
                mCurAmt = amount;
                sCurAmt = sCurOperator == "*" ? amount * sCurBaseRate : (sCurBaseRate != 0 ? amount / sCurBaseRate : 0);
            }
            else if (Math.Abs(curCode - sCurCode) < 0.0001)
            {
                sCurAmt = amount;
                mCurAmt = mCurOperator == "*" ? amount * mCurBaseRate : (mCurBaseRate != 0 ? amount / mCurBaseRate : 0);
            }
            else
            {
                mCurAmt = mCurOperator == "*" ? amount * mCurBaseRate : (mCurBaseRate != 0 ? amount / mCurBaseRate : 0);
                sCurAmt = sCurOperator == "*" ? amount * sCurBaseRate : (sCurBaseRate != 0 ? amount / sCurBaseRate : 0);
            }

            if (double.IsNaN(mCurAmt) || double.IsInfinity(mCurAmt)) mCurAmt = 0;
            if (double.IsNaN(sCurAmt) || double.IsInfinity(sCurAmt)) sCurAmt = 0;
            return (mCurAmt, sCurAmt);
        }

        private static string? GetPrintDictString(IDictionary<string, object> row, params string[] keys)
        {
            foreach (var key in keys)
            {
                foreach (var kvp in row)
                {
                    if (!string.Equals(kvp.Key, key, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (kvp.Value == null || kvp.Value == DBNull.Value)
                        continue;
                    var text = Convert.ToString(kvp.Value)?.Trim();
                    if (!string.IsNullOrEmpty(text))
                        return text;
                }
            }
            return null;
        }

        private static double GetPrintDictDouble(IDictionary<string, object> row, params string[] keys)
        {
            var text = GetPrintDictString(row, keys);
            if (string.IsNullOrWhiteSpace(text))
                return 0;
            return double.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var n) ? n : 0;
        }

        private static DateTime? GetPrintDictDate(IDictionary<string, object> row, params string[] keys)
        {
            foreach (var key in keys)
            {
                foreach (var kvp in row)
                {
                    if (!string.Equals(kvp.Key, key, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (kvp.Value is DateTime dt)
                        return dt;
                    if (kvp.Value != null && kvp.Value != DBNull.Value
                        && DateTime.TryParse(Convert.ToString(kvp.Value), out var parsed))
                        return parsed;
                }
            }
            return null;
        }

        #endregion

        #region Internal Row DTOs

        private class SettingRow
        {
            public string? Name { get; set; }
            public string? Value { get; set; }
        }

        private class QuotationExtraHeaderRow
        {
            public double GoldRate { get; set; }
            public string? DiamondCostType { get; set; }
            public double LabourCost { get; set; }
            public int BankDetailsCode { get; set; }
            public DateTime? RoundDate { get; set; }
            public string? SalesPerson { get; set; }
        }

        private class JewQuatTranRow
        {
            public string? Stock_ID { get; set; }
            public string? LotNo { get; set; }
            public string? ItemName { get; set; }
            public float Pcs { get; set; }
            public float Carats { get; set; }
            public float Rate { get; set; }
            public float Less1 { get; set; }
            public float Less2 { get; set; }
            public float Less3 { get; set; }
            public float Amount { get; set; }
            public string? ImagePath { get; set; }
        }

        #endregion
    }
}

using Dia_CoreAPI.DataAccess;
using Dia_CoreAPI.DTOs;
using Dia_CoreAPI.DTOs.Solitaires.Solitaires_Transaction;
using Dia_CoreAPI.Repositories.Interfaces.Solitaires.Solitaires_Transaction;
using Dia_CoreAPI.Utilities;
using Microsoft.Data.SqlClient;
using System.Data;
using BasicDataDto = Dia_CoreAPI.DTOs.BasicDataDto;
using StockBasic = Dia_CoreAPI.DTOs.StockAccount.BasicDataDto;

namespace Dia_CoreAPI.Repositories.Classes.Solitaires.Solitaires_Transaction
{
    public class SolitairePurchaseReturnRepository : ISolitairePurchaseReturnRepository
    {
        private readonly ISqlDataAccess _sqlDataAccess;

        public SolitairePurchaseReturnRepository(ISqlDataAccess sqlDataAccess)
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
                _ => " SelectData = 1 "
            };

            var parameters = new Dictionary<string, object>
            {
                { "@UserTypeId", "'" + userTypeId + "'" },
                { "@FormName", "'" + formName + "'" },
                { "@Where", where }
            };

            var result = await _sqlDataAccess.SelectDataFromSP<PermissionCheck>(
                "GetUserPermission", parameters, companyId);

            return result.Count();
        }

        public async Task<List<SolitairePurchaseReturnInvListDto>> GetListAsync(int pageNo, string companyId)
        {
            var parameters = new Dictionary<string, object> { { "@PageNo", pageNo } };

            var result = (await _sqlDataAccess.SelectDataFromSP<SolitairePurchaseReturnInvListDto>(
                "GetPurchaseReturnInvDataUsingPageNo", parameters, companyId)).ToList();

            foreach (var row in result)
            {
                row.InvNo = StripHtmlToText(row.InvNo);
                if (string.IsNullOrWhiteSpace(row.Inv) && !string.IsNullOrWhiteSpace(row.InvNo))
                    row.Inv = row.InvNo;
                else
                    row.Inv = StripHtmlToText(row.Inv);
            }

            InvoiceReturnSummaryHelper.NormalizeSmallBalancePaidStatus(
                result,
                r => r.Status,
                r => r.MasterCurrencyAmount,
                r => r.StockCurrencyAmount,
                r => r.InvoicePaidAmount,
                r => r.ReturnedAmount,
                (r, st, paySt, per) => { r.Status = st; r.PaymentStatus = paySt; r.per = per; });

            return result;
        }

        public async Task<SolitairePurchaseReturnPageDataDto> GetPageDataAsync(string companyId)
        {
            var transactionData = await _sqlDataAccess.SelectDataFromSP<StockBasic>(
                "AllMasterDataForPurchase", new Dictionary<string, object>(), companyId);

            var list = transactionData.ToList();
            var defaultCurrencyCode = await _sqlDataAccess.ExecuteQuerySingle<string>(
                "SELECT Value FROM TabSettingMaster WHERE Name = 'DefaultCurrency'",
                new { }, companyId);

            return new SolitairePurchaseReturnPageDataDto
            {
                Type = MapBasic(list.Where(x => x.Type == "Type")),
                SubType = MapBasic(list.Where(x => x.Type == "SubType")),
                Category = MapBasic(list.Where(x => x.Type == "Category")),
                CurrencyList = MapBasic(list.Where(x => x.Type == "Currency")),
                DefaultCurrencyCode = defaultCurrencyCode
            };
        }

        public async Task<SolitairePurchaseReturnDetailDto?> GetDetailAsync(int id, string companyId)
        {
            var header = await _sqlDataAccess.SelectDataFromSPSingle<SolitairePurchaseReturnHeaderDto>(
                "GetSalepurRecord",
                new Dictionary<string, object> { { "@Where", $" tsp.TrnType = 'PurRtn' AND Code = {id}" } },
                companyId);

            if (header == null) return null;

            // GetSalepurRecord returns CGSTAmount/SGSTAmount/IGSTAmount; save DTO uses *Amt
            if (header.CGSTAmt == 0 && header.CGSTAmount != 0)
                header.CGSTAmt = header.CGSTAmount;
            if (header.SGSTAmt == 0 && header.SGSTAmount != 0)
                header.SGSTAmt = header.SGSTAmount;
            if (header.IGSTAmt == 0 && header.IGSTAmount != 0)
                header.IGSTAmt = header.IGSTAmount;

            if (string.IsNullOrWhiteSpace(header.Description) && !string.IsNullOrWhiteSpace(header.InvDisc))
                header.Description = header.InvDisc;
            else if (string.IsNullOrWhiteSpace(header.InvDisc) && !string.IsNullOrWhiteSpace(header.Description))
                header.InvDisc = header.Description;

            var items = (await _sqlDataAccess.SelectDataFromSP<SolitairePurchaseReturnItemDto>(
                "GetSalepurTran_Sale",
                new Dictionary<string, object> { { "@Where", $" AND InvCode = {id} AND TrnType = 'PurRtn'" } },
                companyId)).ToList();

            return new SolitairePurchaseReturnDetailDto { Header = header, Items = items };
        }

        public async Task<List<SolitairePurchaseReturnLotDetailDto>> GetLotDetailAsync(string lotNo, string companyId)
        {
            // Use inline SQL exactly like MVC: EXEC [GetLotNoDataForAll] @Type = 'PurchaseRtn',@Where = ' AND LotNo = ''lotNo'' '
            var escapedLotNo = lotNo.Replace("'", "''");
            string sql = $" EXEC [GetLotNoDataForAll] @Type = 'PurchaseRtn',@Where = ' AND LotNo = ''{escapedLotNo}'' '";
            var result = (await _sqlDataAccess.SelectRawSql<SolitairePurchaseReturnLotDetailDto>(sql, companyId)).ToList();

            foreach (var lot in result)
            {
                if (lot.Weight == 0 && float.TryParse(lot.Carats, System.Globalization.NumberStyles.Any,
                        System.Globalization.CultureInfo.InvariantCulture, out var carats) && carats != 0)
                    lot.Weight = carats;
            }

            return result;
        }

        public async Task<SolitairePurchaseReturnGridViewDto> AddItemInGridAsync(
            SolitairePurchaseReturnAddLotRequest item, string companyId)
        {
            string caratFormat = await CaratFormatHelper.GetSolitaireCaratFormatAsync(_sqlDataAccess, companyId);
            var list = item.Items ?? new List<SolitairePurchaseReturnItemDto>();
            string alert = "";

            float carat = CaratFormatHelper.TruncateFloat(item.Carat, caratFormat);
            if (carat <= 0) throw new Exception("Carat is invalid.");

            float purRate = item.Rate;
            float back = item.Back;
            float mrp = item.MRP;

            if (purRate == 0 && back == 0)
                throw new Exception("Rate and Discount both can not be 0.");

            if (purRate != 0 && mrp != 0)
                back = ((purRate * 100) / mrp) - 100;

            float amount = carat * purRate;
            float l1 = item.Less1 != 0 ? amount * (100 + item.Less1) / 100 : amount;
            float l2 = item.Less2 != 0 ? l1 * (100 + item.Less2) / 100 : l1;
            float l3 = item.Less3 != 0 ? l2 * (100 + item.Less3) / 100 : l2;

            var row = new SolitairePurchaseReturnItemDto
            {
                LotNo = item.LotNo,
                ItemName = item.ItemName,
                ExportNo = item.ExportNo,
                Weight = carat,
                Pcs = item.Pcs,
                MRP = mrp,
                Rate = purRate,
                Back = back,
                Less1 = item.Less1,
                Less2 = item.Less2,
                Less3 = item.Less3,
                Amount = l3
            };

            bool isEdit = item.editIndex >= 0 && item.editIndex < list.Count;
            if (isEdit)
                list[item.editIndex] = row;
            else
            {
                if (!string.IsNullOrWhiteSpace(item.LotNo) &&
                    list.Any(x => string.Equals(x.LotNo, item.LotNo, StringComparison.OrdinalIgnoreCase)))
                    throw new Exception($"Lot number {item.LotNo} already exists.");
                list.Add(row);
            }

            return BuildGridView(list, alert, isEdit, caratFormat);
        }

        public async Task<SolitairePurchaseReturnGridViewDto> GetItemFromListAsync(
            SolitairePurchaseReturnGetItemFromListRequest request, string companyId)
        {
            string caratFormat = await CaratFormatHelper.GetSolitaireCaratFormatAsync(_sqlDataAccess, companyId);
            var list = request.Items ?? new List<SolitairePurchaseReturnItemDto>();
            string alert = "";

            // Build strWhere exactly as MVC does (double single-quotes for SQL string literals in EXEC)
            string strWhere = " AND LotNo IN ('''')";  // default: empty IN clause
            if (!string.IsNullOrWhiteSpace(request.LotNo))
            {
                var tmp = request.LotNo.Replace("\r\n", ",").Replace("\n", ",");
                tmp = tmp.Replace(",", "'',''");
                strWhere = $" AND LotNo IN (''{tmp}'')";
            }

            // Use inline SQL exactly like MVC: EXEC [GetLotNoDataForAll] @Type = 'PurchaseRtn',@Where = 'strWhere'
            string sql = $" EXEC [GetLotNoDataForAll] @Type = 'PurchaseRtn',@Where = '{strWhere}'";
            var lots = (await _sqlDataAccess.SelectRawSql<SolitairePurchaseReturnLotDetailDto>(sql, companyId)).ToList();

            foreach (var lotRow in lots)
            {
                if (lotRow.Weight == 0 && float.TryParse(lotRow.Carats, System.Globalization.NumberStyles.Any,
                        System.Globalization.CultureInfo.InvariantCulture, out var carats) && carats != 0)
                    lotRow.Weight = carats;

                float amount = lotRow.Amount;
                float l1 = request.Less1 != 0 ? amount * (100 + request.Less1) / 100 : amount;
                float l2 = request.Less2 != 0 ? l1 * (100 + request.Less2) / 100 : l1;
                float l3 = request.Less3 != 0 ? l2 * (100 + request.Less3) / 100 : l2;

                if (list.Any(x => string.Equals(x.LotNo, lotRow.LotNo, StringComparison.OrdinalIgnoreCase)))
                {
                    alert += " LotNo Already :" + lotRow.LotNo;
                    continue;
                }

                list.Add(new SolitairePurchaseReturnItemDto
                {
                    LotNo = lotRow.LotNo,
                    ItemName = lotRow.ItemName,
                    Weight = lotRow.Weight,
                    Pcs = lotRow.Pcs,
                    MRP = lotRow.MRP,
                    Back = lotRow.Back,
                    Rate = lotRow.Rate,
                    Less1 = request.Less1,
                    Less2 = request.Less2,
                    Less3 = request.Less3,
                    Amount = l3
                });
            }

            return BuildGridView(list, alert, false, caratFormat);
        }

        public async Task<(bool Success, string Message)> AddAsync(
            SolitairePurchaseReturnHeaderDto salePur,
            List<SolitairePurchaseReturnItemDto> items,
            string userId,
            string companyId)
        {
            string connectionString = await _sqlDataAccess.GetClientConnectionString(companyId);
            using var conn = new SqlConnection(connectionString);
            await conn.OpenAsync();
            using var trans = conn.BeginTransaction();
            try
            {
                var ctx = await BuildCurrencyContextAsync(conn, trans, salePur);
                int usercode = int.TryParse(userId, out var u) ? u : 0;

                int maxInvNo = int.Parse(await ExecuteCommonDataScalarAsync(conn, trans, "Inv", " And TrnType=''PurRtn'' ")) + 1;

                await InsertSalePurAsync(conn, trans, maxInvNo, salePur, ctx, usercode, userId, companyId);
                int maxSPCode = int.Parse(await ExecuteCommonDataScalarAsync(conn, trans, "SPCode"));

                await ProcessReturnItemsAsync(conn, trans, salePur, items, maxSPCode, ctx, usercode, userId, companyId);
                await InsertPurRtnJvEntriesAsync(conn, trans, salePur, maxSPCode, ctx, usercode, userId, companyId);

                trans.Commit();
                return (true, "PurRtn Record Saved.");
            }
            catch (Exception ex)
            {
                trans.Rollback();
                return (false, ex.Message);
            }
        }

        public async Task<(bool Success, string Message)> EditAsync(
            SolitairePurchaseReturnHeaderDto salePur,
            List<SolitairePurchaseReturnItemDto> items,
            string userId,
            string companyId)
        {
            string connectionString = await _sqlDataAccess.GetClientConnectionString(companyId);
            using var conn = new SqlConnection(connectionString);
            await conn.OpenAsync();
            using var trans = conn.BeginTransaction();
            try
            {
                var ctx = await BuildCurrencyContextAsync(conn, trans, salePur);
                int usercode = int.TryParse(userId, out var u) ? u : 0;
                int code = salePur.Code;
                int invNo = int.TryParse(salePur.InvNo, out var inv) ? inv : 0;

                await UpdateSalePurAsync(conn, trans, code, invNo, salePur, ctx, usercode, userId, companyId);

                using (var cmd = new SqlCommand("SP_DeleteSalePurTran", conn, trans))
                {
                    cmd.CommandType = CommandType.StoredProcedure;
                    cmd.Parameters.Add(new SqlParameter("@InvCode", code));
                    await cmd.ExecuteNonQueryAsync();
                }

                await ProcessReturnItemsAsync(conn, trans, salePur, items, code, ctx, usercode, userId, companyId);

                using (var cmd = new SqlCommand("SP_DeleteJV", conn, trans))
                {
                    cmd.CommandType = CommandType.StoredProcedure;
                    cmd.Parameters.Add(new SqlParameter("@vcode", code));
                    cmd.Parameters.Add(new SqlParameter("@vtype", "PurRtn"));
                    await cmd.ExecuteNonQueryAsync();
                }

                await InsertPurRtnJvEntriesAsync(conn, trans, salePur, code, ctx, usercode, userId, companyId);

                trans.Commit();
                return (true, "PurRtn Record updated.");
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
                string payRecCountStr;
                using (var cmd = new SqlCommand("GetPayRecCount", conn, trans))
                {
                    cmd.CommandType = CommandType.StoredProcedure;
                    cmd.Parameters.Add(new SqlParameter("@Where", " And InvCode = " + id));
                    payRecCountStr = (await cmd.ExecuteScalarAsync())?.ToString() ?? "0";
                }

                if (int.TryParse(payRecCountStr, out var payRecCount) && payRecCount > 0)
                    return (false, "Here are Payments entries against This Invoice. So Invoice cannot be Deleted.");

                using (var cmd = new SqlCommand("SP_DeleteSalePur", conn, trans))
                {
                    cmd.CommandType = CommandType.StoredProcedure;
                    cmd.Parameters.Add(new SqlParameter("@code", id));
                    await cmd.ExecuteNonQueryAsync();
                }

                using (var cmd = new SqlCommand("SP_DeleteSalePurTran", conn, trans))
                {
                    cmd.CommandType = CommandType.StoredProcedure;
                    cmd.Parameters.Add(new SqlParameter("@InvCode", id));
                    await cmd.ExecuteNonQueryAsync();
                }

                using (var cmd = new SqlCommand("SP_DeleteJV", conn, trans))
                {
                    cmd.CommandType = CommandType.StoredProcedure;
                    cmd.Parameters.Add(new SqlParameter("@vcode", id));
                    cmd.Parameters.Add(new SqlParameter("@vtype", "PurRtn"));
                    await cmd.ExecuteNonQueryAsync();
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

        #region Grid helpers

        private static SolitairePurchaseReturnGridViewDto BuildGridView(
            List<SolitairePurchaseReturnItemDto> list, string alert, bool isEdit, string? caratFormat = null)
        {
            double totalCarats = 0, totalAmount = 0, totalMRPAmount = 0, totalAmountWithoutless = 0;
            foreach (var item in list)
            {
                double weight = CaratFormatHelper.TruncateFloat(item.Weight, caratFormat);
                totalCarats += weight;
                totalAmount += item.Amount;
                totalMRPAmount += weight * item.MRP;
                totalAmountWithoutless += weight * item.Rate;
            }

            return new SolitairePurchaseReturnGridViewDto
            {
                TotalCarats = CaratFormatHelper.TruncateDouble(totalCarats, caratFormat),
                TotalAmount = Math.Round(totalAmount, 2),
                TotalMRPAmount = Math.Round(totalMRPAmount, 3),
                TotalAmountWithoutless = Math.Round(totalAmountWithoutless, 3),
                Alert = alert,
                IsEdit = isEdit,
                ExcelData = list
            };
        }

        private static float RoundCarat(float carat, string companyId) =>
            CaratFormatHelper.TruncateFloat(carat, 3);

        private static List<BasicDataDto> MapBasic(IEnumerable<StockBasic> source) =>
            source.Select(x => new BasicDataDto
            {
                ID = x.ID,
                Type = x.Type,
                Priority = x.Priority,
                Name = x.Name,
                TextName = x.TextName
            }).ToList();

        private static string? StripHtmlToText(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return value;
            var text = value.Trim();
            if (!text.Contains('<')) return text;
            var open = text.IndexOf('>');
            var close = text.LastIndexOf('<');
            if (open >= 0 && close > open)
                text = text.Substring(open + 1, close - open - 1);
            text = System.Text.RegularExpressions.Regex.Replace(text, "<[^>]+>", string.Empty);
            return System.Net.WebUtility.HtmlDecode(text).Trim();
        }

        #endregion

        #region Currency / transaction helpers

        private class CurrencyContext
        {
            public int CurCode { get; set; }
            public float MCurBaseRate { get; set; }
            public float SCurBaseRate { get; set; }
            public string MCurOperator { get; set; } = "*";
            public string SCurOperator { get; set; } = "*";
            public double MCurCode { get; set; }
            public double SCurCode { get; set; }
            public string MCurOperatorM { get; set; } = "*";
            public string SCurOperatorM { get; set; } = "*";
            public float MToSCurRate { get; set; }
            public double MCurFinalAmt { get; set; }
            public double SCurFinalAmt { get; set; }
        }

        private async Task<CurrencyContext> BuildCurrencyContextAsync(
            SqlConnection conn, SqlTransaction trans, SolitairePurchaseReturnHeaderDto salePur)
        {
            int curCode = salePur.CurCode;
            float mCurBaseRate = salePur.BaseRate;
            float sCurBaseRate = salePur.SBaseRate;

            string mCurOperator = await ExecuteCurrencyDetailScalarAsync(conn, trans, "MCurOperator", " and ID=" + curCode);
            string sCurOperator = await ExecuteCurrencyDetailScalarAsync(conn, trans, "SCurOperator", " and ID=" + curCode);

            var netRes = GetConvertAmount(curCode, salePur.NetAmount, mCurBaseRate, mCurOperator, sCurBaseRate, sCurOperator,
                double.Parse(await ExecuteCurrencyDetailScalarAsync(conn, trans, "MCurID")),
                double.Parse(await ExecuteCurrencyDetailScalarAsync(conn, trans, "SCurID")));

            float mToSCurRate = netRes.SCurAmt != 0 ? Convert.ToSingle(netRes.MCurAmt / netRes.SCurAmt) : 0f;

            double mCurCode = double.Parse(await ExecuteCurrencyDetailScalarAsync(conn, trans, "MCurID"));
            double sCurCode = double.Parse(await ExecuteCurrencyDetailScalarAsync(conn, trans, "SCurID"));
            string mCurOperatorM = await ExecuteCurrencyDetailScalarAsync(conn, trans, "MCurOperator", " and ID=" + mCurCode);
            string sCurOperatorM = await ExecuteCurrencyDetailScalarAsync(conn, trans, "SCurOperator", " and ID=" + mCurCode);

            var finalRes = GetConvertAmount(mCurCode, salePur.FinalMAmount, 1, mCurOperatorM, mToSCurRate, sCurOperatorM, mCurCode, sCurCode);

            return new CurrencyContext
            {
                CurCode = curCode,
                MCurBaseRate = mCurBaseRate,
                SCurBaseRate = sCurBaseRate,
                MCurOperator = mCurOperator,
                SCurOperator = sCurOperator,
                MCurCode = mCurCode,
                SCurCode = sCurCode,
                MCurOperatorM = mCurOperatorM,
                SCurOperatorM = sCurOperatorM,
                MToSCurRate = mToSCurRate,
                MCurFinalAmt = finalRes.MCurAmt,
                SCurFinalAmt = finalRes.SCurAmt
            };
        }

        private async Task InsertSalePurAsync(
            SqlConnection conn, SqlTransaction trans, int maxInvNo,
            SolitairePurchaseReturnHeaderDto salePur, CurrencyContext ctx,
            int usercode, string userId, string companyId)
        {
            using var cmd = new SqlCommand("SP_InsertSalePur", conn, trans);
            cmd.CommandType = CommandType.StoredProcedure;
            cmd.Parameters.Add(new SqlParameter("@invno", maxInvNo));
            cmd.Parameters.Add(new SqlParameter("@billno", salePur.BillNo ?? (object)DBNull.Value));
            cmd.Parameters.Add(new SqlParameter("@trntype", "PurRtn"));
            cmd.Parameters.Add(new SqlParameter("@invtype", salePur.InvType ?? (object)DBNull.Value));
            cmd.Parameters.Add(new SqlParameter("@category", salePur.Category ?? (object)DBNull.Value));
            cmd.Parameters.Add(new SqlParameter("@trndate", salePur.TrnDate));
            cmd.Parameters.Add(new SqlParameter("@duedays", salePur.DueDays));
            cmd.Parameters.Add(new SqlParameter("@duedate", salePur.DueDate));
            cmd.Parameters.Add(new SqlParameter("@partycode", salePur.PartyCode));
            cmd.Parameters.Add(new SqlParameter("@SellerCode", (object)0));
            cmd.Parameters.Add(new SqlParameter("@term", salePur.Term ?? ""));
            cmd.Parameters.Add(new SqlParameter("@countrycode", (object)0));
            cmd.Parameters.Add(new SqlParameter("@BrokerCode", salePur.BrokerCode ?? (object)DBNull.Value));
            cmd.Parameters.Add(new SqlParameter("@BrokerPer", salePur.BrokerPer));
            cmd.Parameters.Add(new SqlParameter("@BrokerAmount", salePur.BrokerAmount));
            cmd.Parameters.Add(new SqlParameter("@adatcode", salePur.AdatCode ?? (object)DBNull.Value));
            cmd.Parameters.Add(new SqlParameter("@adatper", salePur.AdatPer));
            cmd.Parameters.Add(new SqlParameter("@adatamount", salePur.AdatAmount));
            cmd.Parameters.Add(new SqlParameter("@totcts", salePur.TotCts));
            cmd.Parameters.Add(new SqlParameter("@totamount", Math.Round(salePur.TotAmount, 4)));
            cmd.Parameters.Add(new SqlParameter("@netamount", Math.Round(salePur.NetAmount, 4)));
            cmd.Parameters.Add(new SqlParameter("@PlusMinAmount", Math.Round(salePur.PlusMinusAmount, 4)));
            cmd.Parameters.Add(new SqlParameter("@RoundAmount", Math.Round(salePur.RoundAmount, 4)));
            cmd.Parameters.Add(new SqlParameter("@FinalAmount", Math.Round(salePur.FinalMAmount, 4)));
            cmd.Parameters.Add(new SqlParameter("@BaseRate", Math.Round(salePur.BaseRate, 4)));
            cmd.Parameters.Add(new SqlParameter("@Disc", salePur.InvDisc ?? ""));
            cmd.Parameters.Add(new SqlParameter("@CurCode", ctx.CurCode.ToString()));
            cmd.Parameters.Add(new SqlParameter("@Outstanding", false));
            cmd.Parameters.Add(new SqlParameter("@StockEffected", true));
            cmd.Parameters.Add(new SqlParameter("@Brokerage", false));
            cmd.Parameters.Add(new SqlParameter("@Commission", false));
            cmd.Parameters.Add(new SqlParameter("@Cheque", false));
            cmd.Parameters.Add(new SqlParameter("@usercode", usercode));
            cmd.Parameters.Add(new SqlParameter("@mastercurrencyrate", Math.Round(ctx.MCurBaseRate, 4)));
            cmd.Parameters.Add(new SqlParameter("@mastercurrencyfinalamount", Math.Round(ctx.MCurFinalAmt, 4)));
            cmd.Parameters.Add(new SqlParameter("@stockcurrencyrate", Math.Round(ctx.SCurBaseRate, 4)));
            cmd.Parameters.Add(new SqlParameter("@stockcurrencyfinalamount", Math.Round(ctx.SCurFinalAmt, 4)));
            cmd.Parameters.Add(new SqlParameter("@ExpPartyCode", salePur.ExpPartyCode));
            cmd.Parameters.Add(new SqlParameter("@RoundDate", salePur.DueDate));
            cmd.Parameters.Add(new SqlParameter("@DivideDays", salePur.DivideDays));
            cmd.Parameters.Add(new SqlParameter("@InterestPer", salePur.InterestPer));
            cmd.Parameters.Add(new SqlParameter("@VatPer", salePur.VatPer));
            cmd.Parameters.Add(new SqlParameter("@VatAmount", salePur.VatAmount));
            cmd.Parameters.Add(new SqlParameter("@invdescription", salePur.InvDisc ?? ""));
            cmd.Parameters.Add(new SqlParameter("@bankname", (object)0));
            cmd.Parameters.Add(new SqlParameter("@subtype", salePur.SubType ?? ""));
            cmd.Parameters.Add(new SqlParameter("@ShipVia", salePur.ShipVia ?? ""));
            cmd.Parameters.Add(new SqlParameter("@deliverto", salePur.DeliverTo ?? ""));
            cmd.Parameters.Add(new SqlParameter("@Tracking", salePur.Tracking ?? ""));
            cmd.Parameters.Add(new SqlParameter("@SalesPerson", ""));
            cmd.Parameters.Add(new SqlParameter("@Attendee", ""));
            cmd.Parameters.Add(new SqlParameter("@labcharges", salePur.LabCharges));
            cmd.Parameters.Add(new SqlParameter("@freightcharges", salePur.FreightCharges));
            cmd.Parameters.Add(new SqlParameter("@duedays1", (object)0));
            cmd.Parameters.Add(new SqlParameter("@duedays2", (object)0));
            cmd.Parameters.Add(new SqlParameter("@CGSTPer", salePur.CGSTPer));
            cmd.Parameters.Add(new SqlParameter("@CGSTAmount", salePur.CGSTAmt));
            cmd.Parameters.Add(new SqlParameter("@SGSTPer", salePur.SGSTPer));
            cmd.Parameters.Add(new SqlParameter("@SGSTAmount", salePur.SGSTAmt));
            cmd.Parameters.Add(new SqlParameter("@IGSTPer", salePur.IGSTPer));
            cmd.Parameters.Add(new SqlParameter("@IGSTAmount", salePur.IGSTAmt));
            cmd.Parameters.Add(new SqlParameter("@CreatedBy", userId ?? ""));
            cmd.Parameters.Add(new SqlParameter("@CompanyID", int.Parse(companyId)));
            cmd.Parameters.Add(new SqlParameter("@netMamount", salePur.NetMAmount));
            cmd.Parameters.Add(new SqlParameter("@FinalPayRecAmount", salePur.FinalMPayRecAmount));
            cmd.Parameters.Add(new SqlParameter("@Address", (object)1));
            cmd.Parameters.Add(new SqlParameter("@ActionType", "insert"));
            await cmd.ExecuteNonQueryAsync();
        }

        private async Task UpdateSalePurAsync(
            SqlConnection conn, SqlTransaction trans, int code, int invNo,
            SolitairePurchaseReturnHeaderDto salePur, CurrencyContext ctx,
            int usercode, string userId, string companyId)
        {
            using var cmd = new SqlCommand("SP_UpdateSalePur", conn, trans);
            cmd.CommandType = CommandType.StoredProcedure;
            cmd.Parameters.Add(new SqlParameter("@code", code));
            cmd.Parameters.Add(new SqlParameter("@invno", invNo));
            cmd.Parameters.Add(new SqlParameter("@ModifyBy", userId ?? ""));
            cmd.Parameters.Add(new SqlParameter("@BillNo", salePur.BillNo ?? (object)DBNull.Value));
            cmd.Parameters.Add(new SqlParameter("@TrnType", "PurRtn"));
            cmd.Parameters.Add(new SqlParameter("@invtype", salePur.InvType ?? (object)DBNull.Value));
            cmd.Parameters.Add(new SqlParameter("@SubType", salePur.SubType ?? ""));
            cmd.Parameters.Add(new SqlParameter("@BankID", (object)0));
            cmd.Parameters.Add(new SqlParameter("@Category", salePur.Category ?? (object)DBNull.Value));
            cmd.Parameters.Add(new SqlParameter("@Trndate", salePur.TrnDate));
            cmd.Parameters.Add(new SqlParameter("@RoundDate", salePur.DueDate));
            cmd.Parameters.Add(new SqlParameter("@duedays", salePur.DueDays));
            cmd.Parameters.Add(new SqlParameter("@duedate", salePur.DueDate));
            cmd.Parameters.Add(new SqlParameter("@DivideDays", salePur.DivideDays));
            cmd.Parameters.Add(new SqlParameter("@partycode", salePur.PartyCode));
            cmd.Parameters.Add(new SqlParameter("@SellerCode", (object)0));
            cmd.Parameters.Add(new SqlParameter("@countrycode", (object)0));
            cmd.Parameters.Add(new SqlParameter("@brokercode", salePur.BrokerCode ?? (object)DBNull.Value));
            cmd.Parameters.Add(new SqlParameter("@brokerper", salePur.BrokerPer));
            cmd.Parameters.Add(new SqlParameter("@BrokerAmount", salePur.BrokerAmount));
            cmd.Parameters.Add(new SqlParameter("@Adatcode", salePur.AdatCode ?? (object)DBNull.Value));
            cmd.Parameters.Add(new SqlParameter("@Adatper", salePur.AdatPer));
            cmd.Parameters.Add(new SqlParameter("@AdatAmount", salePur.AdatAmount));
            cmd.Parameters.Add(new SqlParameter("@totcts", salePur.TotCts));
            cmd.Parameters.Add(new SqlParameter("@totamount", Math.Round(salePur.TotAmount, 4)));
            cmd.Parameters.Add(new SqlParameter("@netamount", Math.Round(salePur.NetAmount, 4)));
            cmd.Parameters.Add(new SqlParameter("@NetMAmount", salePur.NetMAmount));
            cmd.Parameters.Add(new SqlParameter("@plusminamount", Math.Round(salePur.PlusMinusAmount, 4)));
            cmd.Parameters.Add(new SqlParameter("@RoundAmount", Math.Round(salePur.RoundAmount, 4)));
            cmd.Parameters.Add(new SqlParameter("@finalamount", Math.Round(salePur.FinalMAmount, 4)));
            cmd.Parameters.Add(new SqlParameter("@FinalPayRecAmount", salePur.FinalMPayRecAmount));
            cmd.Parameters.Add(new SqlParameter("@baserate", Math.Round(salePur.BaseRate, 4)));
            cmd.Parameters.Add(new SqlParameter("@ExpPartyCode", salePur.ExpPartyCode));
            cmd.Parameters.Add(new SqlParameter("@ShipVia", salePur.ShipVia ?? ""));
            cmd.Parameters.Add(new SqlParameter("@Tracking", salePur.Tracking ?? ""));
            cmd.Parameters.Add(new SqlParameter("@SalesPerson", ""));
            cmd.Parameters.Add(new SqlParameter("@Attendee", ""));
            cmd.Parameters.Add(new SqlParameter("@disc", salePur.InvDisc ?? ""));
            cmd.Parameters.Add(new SqlParameter("@CurCode", ctx.CurCode.ToString()));
            cmd.Parameters.Add(new SqlParameter("@OutStanding", false));
            cmd.Parameters.Add(new SqlParameter("@StockEffected", true));
            cmd.Parameters.Add(new SqlParameter("@Brokerage", false));
            cmd.Parameters.Add(new SqlParameter("@Commission", false));
            cmd.Parameters.Add(new SqlParameter("@Cheque", false));
            cmd.Parameters.Add(new SqlParameter("@UserCode", usercode));
            cmd.Parameters.Add(new SqlParameter("@term", salePur.Term ?? ""));
            cmd.Parameters.Add(new SqlParameter("@InterestPer", salePur.InterestPer));
            cmd.Parameters.Add(new SqlParameter("@MasterCurrencyRate", Math.Round(ctx.MCurBaseRate, 4)));
            cmd.Parameters.Add(new SqlParameter("@MasterCurrencyFinalAmount", Math.Round(ctx.MCurFinalAmt, 4)));
            cmd.Parameters.Add(new SqlParameter("@StockCurrencyRate", Math.Round(ctx.SCurBaseRate, 4)));
            cmd.Parameters.Add(new SqlParameter("@StockCurrencyFinalAmount", Math.Round(ctx.SCurFinalAmt, 4)));
            cmd.Parameters.Add(new SqlParameter("@VatPer", salePur.VatPer));
            cmd.Parameters.Add(new SqlParameter("@VatAmount", salePur.VatAmount));
            cmd.Parameters.Add(new SqlParameter("@CGSTPer", salePur.CGSTPer));
            cmd.Parameters.Add(new SqlParameter("@CGSTAmount", salePur.CGSTAmt));
            cmd.Parameters.Add(new SqlParameter("@SGSTPer", salePur.SGSTPer));
            cmd.Parameters.Add(new SqlParameter("@SGSTAmount", salePur.SGSTAmt));
            cmd.Parameters.Add(new SqlParameter("@IGSTPer", salePur.IGSTPer));
            cmd.Parameters.Add(new SqlParameter("@IGSTAmount", salePur.IGSTAmt));
            cmd.Parameters.Add(new SqlParameter("@CompanyID", int.Parse(companyId)));
            await cmd.ExecuteNonQueryAsync();
        }

        private async Task ProcessReturnItemsAsync(
            SqlConnection conn, SqlTransaction trans,
            SolitairePurchaseReturnHeaderDto salePur,
            List<SolitairePurchaseReturnItemDto> items,
            int invCode, CurrencyContext ctx,
            int usercode, string userId, string companyId)
        {
            string caratFormat = await CaratFormatHelper.GetSolitaireCaratFormatAsync(conn, trans);
            foreach (var im in items)
            {
                var rateRes = GetConvertAmount(ctx.CurCode, im.Rate, ctx.MCurBaseRate, ctx.MCurOperator, ctx.SCurBaseRate, ctx.SCurOperator, ctx.MCurCode, ctx.SCurCode);
                var amtRes = GetConvertAmount(ctx.CurCode, im.Amount, ctx.MCurBaseRate, ctx.MCurOperator, ctx.SCurBaseRate, ctx.SCurOperator, ctx.MCurCode, ctx.SCurCode);

                string itemCodeStr = await ExecuteCommonDataScalarAsync(conn, trans, "ItemCode", $" AND LotNo = ''{im.LotNo}''");
                int itemCode = int.TryParse(itemCodeStr, out var ic) ? ic : 0;

                long origPurTranCode = 0;
                if (itemCode > 0)
                {
                    using var lookupCmd = new SqlCommand(@"
                        SELECT TOP 1 t.Code
                        FROM TabSalePurTran t
                        INNER JOIN TabSalePur h ON h.Code = t.InvCode AND ISNULL(h.DeleteFlag, 0) <> 1
                        WHERE t.TrnType = 'PUR'
                          AND t.ItemCode = @ItemCode
                          AND ISNULL(t.DeleteFlag, 0) <> 1
                          AND (@PartyCode = 0 OR h.PartyCode = @PartyCode)
                        ORDER BY t.Code DESC", conn, trans);
                    lookupCmd.Parameters.Add(new SqlParameter("@ItemCode", itemCode));
                    lookupCmd.Parameters.Add(new SqlParameter("@PartyCode", salePur.PartyCode));
                    var obj = await lookupCmd.ExecuteScalarAsync();
                    if (obj != null && obj != DBNull.Value)
                        origPurTranCode = Convert.ToInt64(obj);
                }

                using var cmd = new SqlCommand("SP_InsertSalePurTran", conn, trans);
                cmd.CommandType = CommandType.StoredProcedure;
                cmd.Parameters.Add(new SqlParameter("@SPdate", salePur.TrnDate));
                cmd.Parameters.Add(new SqlParameter("@TrnType", "PurRtn"));
                cmd.Parameters.Add(new SqlParameter("@InvType", salePur.InvType ?? ""));
                cmd.Parameters.Add(new SqlParameter("@InvCode", invCode));
                cmd.Parameters.Add(new SqlParameter("@ItemCode", itemCode));
                cmd.Parameters.Add(new SqlParameter("@ItemName", im.ItemName ?? ""));
                cmd.Parameters.Add(new SqlParameter("@Carats", CaratFormatHelper.TruncateFloat(im.Weight, caratFormat)));
                cmd.Parameters.Add(new SqlParameter("@Pcs", im.Pcs));
                cmd.Parameters.Add(new SqlParameter("@Rate", Convert.ToDouble(im.Rate.ToString("N2"))));
                cmd.Parameters.Add(new SqlParameter("@MRP", im.MRP));
                cmd.Parameters.Add(new SqlParameter("@PMRPDown", Convert.ToDouble(im.Back.ToString("N2"))));
                cmd.Parameters.Add(new SqlParameter("@ReturnCarats", 0d));
                cmd.Parameters.Add(new SqlParameter("@IssueCarats", 0d));
                cmd.Parameters.Add(new SqlParameter("@amount", Convert.ToDouble(im.Amount.ToString("N2"))));
                cmd.Parameters.Add(new SqlParameter("@ExportNo", im.ExportNo ?? ""));
                cmd.Parameters.Add(new SqlParameter("@Less1", im.Less1));
                cmd.Parameters.Add(new SqlParameter("@Less2", im.Less2));
                cmd.Parameters.Add(new SqlParameter("@Less3", im.Less3));
                cmd.Parameters.Add(new SqlParameter("@CurCode", ctx.CurCode.ToString()));
                cmd.Parameters.Add(new SqlParameter("@memotrancode", origPurTranCode));
                cmd.Parameters.Add(new SqlParameter("@StockEffected", true));
                cmd.Parameters.Add(new SqlParameter("@ExportDone", false));
                cmd.Parameters.Add(new SqlParameter("@spcarats", 0f));
                cmd.Parameters.Add(new SqlParameter("@FItemCode", (object)0));
                cmd.Parameters.Add(new SqlParameter("@TItemCode", (object)0));
                cmd.Parameters.Add(new SqlParameter("@FItemRate", 0.0));
                cmd.Parameters.Add(new SqlParameter("@TItemRate", 0.0));
                cmd.Parameters.Add(new SqlParameter("@FromSuratCode", (object)0));
                cmd.Parameters.Add(new SqlParameter("@AssorterCode", (object)0));
                cmd.Parameters.Add(new SqlParameter("@RoughCode", (object)0));
                cmd.Parameters.Add(new SqlParameter("@MemoRemark", ""));
                cmd.Parameters.Add(new SqlParameter("@UserCode", usercode));
                cmd.Parameters.Add(new SqlParameter("@MasterCurrencyRate", Math.Round(ctx.MCurBaseRate, 4)));
                cmd.Parameters.Add(new SqlParameter("@MasterCurrencyAmount", Convert.ToDouble(amtRes.MCurAmt.ToString("N2"))));
                cmd.Parameters.Add(new SqlParameter("@StockCurrencyRate", Math.Round(ctx.SCurBaseRate, 4)));
                cmd.Parameters.Add(new SqlParameter("@StockCurrencyAmount", Convert.ToDouble(amtRes.SCurAmt.ToString("N2"))));
                cmd.Parameters.Add(new SqlParameter("@CreatedBy", userId ?? ""));
                cmd.Parameters.Add(new SqlParameter("@CompanyID", int.Parse(companyId)));
                cmd.Parameters.Add(new SqlParameter("@PShape", ""));
                cmd.Parameters.Add(new SqlParameter("@PSize", ""));
                cmd.Parameters.Add(new SqlParameter("@PSieve", ""));
                cmd.Parameters.Add(new SqlParameter("@PColor", ""));
                cmd.Parameters.Add(new SqlParameter("@PClarity", ""));
                cmd.Parameters.Add(new SqlParameter("@COGS", 0.0f));
                cmd.Parameters.Add(new SqlParameter("@StockType", ""));
                cmd.Parameters.Add(new SqlParameter("@InvDescription", ""));
                cmd.Parameters.Add(new SqlParameter("@ActionType", "insert"));
                await cmd.ExecuteNonQueryAsync();
            }
        }

        private async Task InsertPurRtnJvEntriesAsync(
            SqlConnection conn, SqlTransaction trans,
            SolitairePurchaseReturnHeaderDto salePur, int maxSPCode,
            CurrencyContext ctx, int usercode, string userId, string companyId)
        {

            long purchaseCode = 0;
            long.TryParse(await ExecuteCommonDataScalarAsync(conn, trans, "Party", " And AccGrpName=''Purchase''"), out purchaseCode);
            long vatCode = 0;
            long.TryParse(await ExecuteCommonDataScalarAsync(conn, trans, "Party", " And AccGrpName=''Vat''"), out vatCode);
            long sgstCode = 0;
            long.TryParse(await ExecuteCommonDataScalarAsync(conn, trans, "Party", " And AccGrpName=''SGST''"), out sgstCode);
            long cgstCode = 0;
            long.TryParse(await ExecuteCommonDataScalarAsync(conn, trans, "Party", " And AccGrpName=''CGST''"), out cgstCode);
            long igstCode = 0;
            long.TryParse(await ExecuteCommonDataScalarAsync(conn, trans, "Party", " And AccGrpName=''IGST''"), out igstCode);
            long brokerageCode = 0;
            long.TryParse(await ExecuteCommonDataScalarAsync(conn, trans, "Party", " And AccGrpName=''Brokerage''"), out brokerageCode);
            long adatAccCode = 0;
            long.TryParse(await ExecuteCommonDataScalarAsync(conn, trans, "Party", " And AccGrpName=''Adat''"), out adatAccCode);
            long cashCode = 0;
            long.TryParse(await ExecuteCommonDataScalarAsync(conn, trans, "Party", " And AccGrpName=''Cash''"), out cashCode);

            //long purchaseCode = long.Parse(await ExecuteCommonDataScalarAsync(conn, trans, "Party", " And AccGrpName=''Purchase''"));
            //long vatCode = long.Parse(await ExecuteCommonDataScalarAsync(conn, trans, "Party", " And AccGrpName=''Vat''"));
            //long sgstCode = long.Parse(await ExecuteCommonDataScalarAsync(conn, trans, "Party", " And AccGrpName=''SGST''"));
            //long cgstCode = long.Parse(await ExecuteCommonDataScalarAsync(conn, trans, "Party", " And AccGrpName=''CGST''"));
            //long igstCode = long.Parse(await ExecuteCommonDataScalarAsync(conn, trans, "Party", " And AccGrpName=''IGST''"));
            //long brokerageCode = long.Parse(await ExecuteCommonDataScalarAsync(conn, trans, "Party", " And AccGrpName=''Brokerage''"));
            //long adatAccCode = long.Parse(await ExecuteCommonDataScalarAsync(conn, trans, "Party", " And AccGrpName=''Adat''"));
            //long cashCode = long.Parse(await ExecuteCommonDataScalarAsync(conn, trans, "Party", " And AccGrpName=''Cash''"));

            float saleJvAmount = salePur.FinalMAmount;
            var jvConvert = GetConvertAmount(ctx.MCurCode, saleJvAmount, 1, ctx.MCurOperatorM, ctx.MToSCurRate, ctx.SCurOperatorM, ctx.MCurCode, ctx.SCurCode);

            float saleJvAmountF = ctx.MCurOperator == "*"
                ? (ctx.MCurBaseRate != 0 ? saleJvAmount / ctx.MCurBaseRate : 0f)
                : saleJvAmount * ctx.MCurBaseRate;

            // PurRtn main JV: Debit Party, Credit Purchase
            await InsertJvAsync(conn, trans, salePur.TrnDate, salePur.DueDate, salePur.PartyCode, purchaseCode,
                Math.Abs(saleJvAmountF), ctx.CurCode.ToString(), "PurRtn", maxSPCode, salePur.InvDisc ?? "", 0,
                salePur.BaseRate, ctx.MCurBaseRate, jvConvert.MCurAmt, ctx.SCurBaseRate, jvConvert.SCurAmt, usercode, userId, companyId);

            if (Convert.ToDouble(salePur.BrokerAmount) != 0 && salePur.BrokerCode != null)
            {
                var broConvert = GetConvertAmount(ctx.MCurCode, salePur.BrokerAmount, 1, ctx.MCurOperatorM, ctx.MToSCurRate, ctx.SCurOperatorM, ctx.MCurCode, 0);
                await InsertJvAsync(conn, trans, salePur.TrnDate, salePur.DueDate, salePur.BrokerCode.Value, brokerageCode,
                    Math.Abs(salePur.BrokerAmount), ctx.MCurCode.ToString(), "PurRtn", maxSPCode, salePur.InvDisc ?? "", 0,
                    salePur.BaseRate, ctx.MCurBaseRate, broConvert.MCurAmt, ctx.SCurBaseRate, broConvert.SCurAmt, usercode, userId, companyId);
            }

            if (Convert.ToDouble(salePur.AdatAmount) != 0 && salePur.AdatCode != null)
            {
                var adatConvert = GetConvertAmount(ctx.MCurCode, salePur.AdatAmount, 1, ctx.MCurOperatorM, ctx.MToSCurRate, ctx.SCurOperatorM, ctx.MCurCode, 0);
                await InsertJvAsync(conn, trans, salePur.TrnDate, salePur.DueDate, salePur.AdatCode.Value, adatAccCode,
                    salePur.AdatAmount, ctx.MCurCode.ToString(), "PurRtn", maxSPCode, salePur.InvDisc ?? "", 0,
                    salePur.BaseRate, ctx.MCurBaseRate, adatConvert.MCurAmt, ctx.SCurBaseRate, adatConvert.SCurAmt, usercode, userId, companyId);
            }

            if (Convert.ToDouble(salePur.VatAmount) != 0)
            {
                var vatConvert = GetConvertAmount(ctx.MCurCode, salePur.VatAmount, 1, ctx.MCurOperatorM, ctx.MToSCurRate, ctx.SCurOperatorM, ctx.MCurCode, 0);
                await InsertJvAsync(conn, trans, salePur.TrnDate, salePur.DueDate, purchaseCode, vatCode,
                    salePur.VatAmount, ctx.MCurCode.ToString(), "PurRtn", maxSPCode, salePur.InvDisc ?? "", 0,
                    salePur.BaseRate, ctx.MCurBaseRate, vatConvert.MCurAmt, ctx.SCurBaseRate, vatConvert.SCurAmt, usercode, userId, companyId);
            }

            if (Convert.ToDouble(salePur.SGSTAmt) != 0)
            {
                var sgstConvert = GetConvertAmount(ctx.MCurCode, salePur.SGSTAmt, 1, ctx.MCurOperatorM, ctx.MToSCurRate, ctx.SCurOperatorM, ctx.MCurCode, 0);
                await InsertJvAsync(conn, trans, salePur.TrnDate, salePur.DueDate, purchaseCode, sgstCode,
                    salePur.SGSTAmt, ctx.MCurCode.ToString(), "PurRtn", maxSPCode, salePur.InvDisc ?? "", 0,
                    salePur.BaseRate, ctx.MCurBaseRate, sgstConvert.MCurAmt, ctx.SCurBaseRate, sgstConvert.SCurAmt, usercode, userId, companyId);
            }

            if (Convert.ToDouble(salePur.CGSTAmt) != 0)
            {
                var cgstConvert = GetConvertAmount(ctx.MCurCode, salePur.CGSTAmt, 1, ctx.MCurOperatorM, ctx.MToSCurRate, ctx.SCurOperatorM, ctx.MCurCode, 0);
                await InsertJvAsync(conn, trans, salePur.TrnDate, salePur.DueDate, purchaseCode, cgstCode,
                    salePur.CGSTAmt, ctx.MCurCode.ToString(), "PurRtn", maxSPCode, salePur.InvDisc ?? "", 0,
                    salePur.BaseRate, ctx.MCurBaseRate, cgstConvert.MCurAmt, ctx.SCurBaseRate, cgstConvert.SCurAmt, usercode, userId, companyId);
            }

            if (Convert.ToDouble(salePur.IGSTAmt) != 0)
            {
                var igstConvert = GetConvertAmount(ctx.MCurCode, salePur.IGSTAmt, 1, ctx.MCurOperatorM, ctx.MToSCurRate, ctx.SCurOperatorM, ctx.MCurCode, 0);
                await InsertJvAsync(conn, trans, salePur.TrnDate, salePur.DueDate, purchaseCode, igstCode,
                    salePur.IGSTAmt, ctx.MCurCode.ToString(), "PurRtn", maxSPCode, salePur.InvDisc ?? "", 0,
                    salePur.BaseRate, ctx.MCurBaseRate, igstConvert.MCurAmt, ctx.SCurBaseRate, igstConvert.SCurAmt, usercode, userId, companyId);
            }

            if (Convert.ToDouble(salePur.RoundAmount) > 0)
            {
                var roundConvert = GetConvertAmount(ctx.MCurCode, salePur.RoundAmount, 1, ctx.MCurOperatorM, ctx.MToSCurRate, ctx.SCurOperatorM, ctx.MCurCode, 0);
                await InsertJvAsync(conn, trans, salePur.TrnDate, salePur.DueDate, salePur.PartyCode, cashCode,
                    salePur.RoundAmount, ctx.MCurCode.ToString(), "PurRtn", maxSPCode, salePur.InvDisc ?? "", 0,
                    salePur.BaseRate, ctx.MCurBaseRate, roundConvert.MCurAmt, ctx.SCurBaseRate, roundConvert.SCurAmt, usercode, userId, companyId);
            }
            else if (Convert.ToDouble(salePur.RoundAmount) < 0)
            {
                var roundConvert = GetConvertAmount(ctx.MCurCode, salePur.RoundAmount, 1, ctx.MCurOperatorM, ctx.MToSCurRate, ctx.SCurOperatorM, ctx.MCurCode, 0);
                await InsertJvAsync(conn, trans, salePur.TrnDate, salePur.DueDate, cashCode, salePur.PartyCode,
                    Math.Abs(salePur.RoundAmount), ctx.MCurCode.ToString(), "PurRtn", maxSPCode, salePur.InvDisc ?? "", 0,
                    salePur.BaseRate, ctx.MCurBaseRate, Math.Abs(roundConvert.MCurAmt), ctx.SCurBaseRate, Math.Abs(roundConvert.SCurAmt), usercode, userId, companyId);
            }
        }

        private async Task<string> ExecuteCommonDataScalarAsync(SqlConnection conn, SqlTransaction trans, string type, string where = "")
        {
            using var cmd = new SqlCommand("GetAllCommonData", conn, trans);
            cmd.CommandType = CommandType.StoredProcedure;
            cmd.Parameters.Add(new SqlParameter("@Type", type));
            cmd.Parameters.Add(new SqlParameter("@Where", where?.Replace("''", "'") ?? ""));
            return (await cmd.ExecuteScalarAsync())?.ToString() ?? string.Empty;
        }

        private async Task<string> ExecuteCurrencyDetailScalarAsync(SqlConnection conn, SqlTransaction trans, string type, string where = "")
        {
            using var cmd = new SqlCommand("GetCurrencyDetail", conn, trans);
            cmd.CommandType = CommandType.StoredProcedure;
            cmd.Parameters.Add(new SqlParameter("@Type", type));
            cmd.Parameters.Add(new SqlParameter("@Where", where?.Replace("''", "'") ?? ""));
            return (await cmd.ExecuteScalarAsync())?.ToString() ?? string.Empty;
        }

        private static (double MCurAmt, double SCurAmt) GetConvertAmount(
            double curCode, double amount, double mCurBaseRate, string mCurOperator,
            double sCurBaseRate, string sCurOperator, double mCurCode, double sCurCode)
        {
            double mCurAmt = 0, sCurAmt = 0;

            if (curCode == mCurCode)
            {
                mCurAmt = amount;
                sCurAmt = sCurOperator == "*" ? amount * sCurBaseRate : (sCurBaseRate != 0 ? amount / sCurBaseRate : 0);
            }
            else if (curCode == sCurCode)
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

        private async Task InsertJvAsync(
            SqlConnection conn, SqlTransaction trans, DateTime jvDate, DateTime dueDate,
            long dAccCode, long cAccCode, double amount, string curCode, string vType, int vCode,
            string disc, int adjustVCode, double baseRate, double masterCurrencyRate, double masterCurrencyAmount,
            double stockCurrencyRate, double stockCurrencyAmount, int userCode, string createdBy, string companyId)
        {
            using var cmd = new SqlCommand("SP_insertjv", conn, trans);
            cmd.CommandType = CommandType.StoredProcedure;
            cmd.Parameters.Add(new SqlParameter("@dacccode", dAccCode));
            cmd.Parameters.Add(new SqlParameter("@cacccode", cAccCode));
            cmd.Parameters.Add(new SqlParameter("@amount", amount));
            cmd.Parameters.Add(new SqlParameter("@JVdate", jvDate));
            cmd.Parameters.Add(new SqlParameter("@duedate", dueDate));
            cmd.Parameters.Add(new SqlParameter("@curcode", curCode ?? (object)DBNull.Value));
            cmd.Parameters.Add(new SqlParameter("@vtype", vType ?? (object)DBNull.Value));
            cmd.Parameters.Add(new SqlParameter("@vcode", vCode));
            cmd.Parameters.Add(new SqlParameter("@disc", disc ?? (object)DBNull.Value));
            cmd.Parameters.Add(new SqlParameter("@Adjustvtype", (object)DBNull.Value));
            cmd.Parameters.Add(new SqlParameter("@Adjustvcode", adjustVCode));
            cmd.Parameters.Add(new SqlParameter("@BaseRate", baseRate));
            cmd.Parameters.Add(new SqlParameter("@MasterCurrencyRate", masterCurrencyRate));
            cmd.Parameters.Add(new SqlParameter("@MasterCurrencyAmount", masterCurrencyAmount));
            cmd.Parameters.Add(new SqlParameter("@StockCurrencyRate", stockCurrencyRate));
            cmd.Parameters.Add(new SqlParameter("@StockCurrencyAmount", stockCurrencyAmount));
            cmd.Parameters.Add(new SqlParameter("@GCode", 0));
            cmd.Parameters.Add(new SqlParameter("@UserCode", userCode));
            cmd.Parameters.Add(new SqlParameter("@CreatedBy", createdBy ?? (object)DBNull.Value));
            cmd.Parameters.Add(new SqlParameter("@Companyid", companyId));
            cmd.Parameters.Add(new SqlParameter("@AgainstAccCode", 0));
            cmd.Parameters.Add(new SqlParameter("@ActionType", "insert"));
            await cmd.ExecuteNonQueryAsync();
        }

        #endregion
    }
}

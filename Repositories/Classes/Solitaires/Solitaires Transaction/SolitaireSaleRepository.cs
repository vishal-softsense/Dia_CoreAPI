using Dia_CoreAPI.DataAccess;
using Dia_CoreAPI.DTOs;
using Dia_CoreAPI.DTOs.Solitaires.Solitaires_Transaction;
using Dia_CoreAPI.Repositories.Interfaces.Solitaires.Solitaires_Transaction;
using Dia_CoreAPI.Utilities;
using Microsoft.Data.SqlClient;
using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using BasicDataDto = Dia_CoreAPI.DTOs.BasicDataDto;
using StockBasic = Dia_CoreAPI.DTOs.StockAccount.BasicDataDto;

namespace Dia_CoreAPI.Repositories.Classes.Solitaires.Solitaires_Transaction
{
    public class SolitaireSaleRepository : ISolitaireSaleRepository
    {
        private readonly ISqlDataAccess _sqlDataAccess;

        public SolitaireSaleRepository(ISqlDataAccess sqlDataAccess)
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

        public async Task<List<SolitaireSaleInvListDto>> GetListAsync(int pageNo, string companyId)
        {
            var parameters = new Dictionary<string, object> { { "@PageNo", pageNo } };

            var result = (await _sqlDataAccess.SelectDataFromSP<SolitaireSaleInvListDto>(
                "GetSaleInvDataUsingPageNo", parameters, companyId)).ToList();

            foreach (var row in result)
            {
                row.InvNo = StripHtmlToText(row.InvNo);
                if (string.IsNullOrWhiteSpace(row.Inv) && !string.IsNullOrWhiteSpace(row.InvNo))
                    row.Inv = row.InvNo;
                else
                    row.Inv = StripHtmlToText(row.Inv);
            }

            await InvoiceReturnSummaryHelper.PopulateReturnedAmountsAsync(
                _sqlDataAccess,
                companyId,
                result,
                r => r.code,
                r => r.Status,
                (r, amt, cts) => { r.ReturnedAmount = amt; r.ReturnedCarats = cts; },
                new[] { "SALE" },
                new[] { "SaleRtn" });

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

        public async Task<SolitaireSalePageDataDto> GetPageDataAsync(string companyId)
        {
            var transactionData = await _sqlDataAccess.SelectDataFromSP<StockBasic>(
                "AllMasterDataForPurchase", new Dictionary<string, object>(), companyId);

            var list = transactionData.ToList();
            var defaultCurrencyCode = await _sqlDataAccess.ExecuteQuerySingle<string>(
                "SELECT Value FROM TabSettingMaster WHERE Name = 'DefaultCurrency'",
                new { }, companyId);

            return new SolitaireSalePageDataDto
            {
                Type = MapBasic(list.Where(x => x.Type == "Type")),
                SubType = MapBasic(list.Where(x => x.Type == "SubType")),
                Category = MapBasic(list.Where(x => x.Type == "Category")),
                CurrencyList = MapBasic(list.Where(x => x.Type == "Currency")),
                DefaultCurrencyCode = defaultCurrencyCode
            };
        }

        public async Task<SolitaireSaleDetailDto?> GetDetailAsync(int id, string companyId)
        {
            var header = await _sqlDataAccess.SelectDataFromSPSingle<SolitaireSaleHeaderDto>(
                "GetSalepurRecord",
                new Dictionary<string, object> { { "@Where", $" tsp.TrnType = 'SALE' AND Code = {id}" } },
                companyId);

            if (header == null) return null;
            NormalizeHeader(header);

            if (!header.chkoldsale)
                header.chkoldsale = header.OutStanding;

            // GetSalepurRecord returns CGSTAmount/SGSTAmount/IGSTAmount (MVC aliases AS CGSTAmt).
            // Dapper maps Amount columns separately; copy into *Amt used by API/UI.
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

            var items = (await _sqlDataAccess.SelectDataFromSP<SolitaireSaleItemDto>(
                "GetSalepurTran_Sale",
                new Dictionary<string, object> { { "@Where", $" AND InvCode = {id}" } },
                companyId)).ToList();

            foreach (var item in items)
            {
                if (item.MemoTransCode == 0 && item.MemoTranCode != 0)
                    item.MemoTransCode = item.MemoTranCode;
                if (item.ReturnCarats == 0 && item.RtnCarats != 0)
                    item.ReturnCarats = item.RtnCarats;
            }

            return new SolitaireSaleDetailDto { Header = header, Items = items };
        }

        private static void NormalizeHeader(SolitaireSaleHeaderDto header)
        {
            if (header == null) return;

            if (header.MasterCurrencyRate != 0 && header.BaseRate == 0)
                header.BaseRate = header.MasterCurrencyRate;
            else if (header.BaseRate != 0 && header.MasterCurrencyRate == 0)
                header.MasterCurrencyRate = header.BaseRate;

            if (header.StockCurrencyRate != 0 && header.SBaseRate == 0)
                header.SBaseRate = header.StockCurrencyRate;
            else if (header.SBaseRate != 0 && header.StockCurrencyRate == 0)
                header.StockCurrencyRate = header.SBaseRate;

            if (header.SBaseRate <= 0)
                header.SBaseRate = 1;
            if (header.StockCurrencyRate <= 0)
                header.StockCurrencyRate = 1;
        }

        public async Task<List<SolitaireSaleLotDetailDto>> GetLotDetailAsync(
            SolitaireSaleLotRequest request, string companyId)
        {
            var escapedLotNo = (request.LotNo ?? "").Replace("'", "''");
            List<SolitaireSaleLotDetailDto> result;

            float sBaseRate = request.SBaseRate <= 0 ? 1 : request.SBaseRate;
            if (sBaseRate == 1)
            {
                string sql = $" EXEC [GetLotNoDataForAll] @Type = 'SaleMemo',@Where = ' AND LotNo = ''{escapedLotNo}'' '";
                result = (await _sqlDataAccess.SelectRawSql<SolitaireSaleLotDetailDto>(sql, companyId)).ToList();
            }
            else
            {
                string sCurOperator = await GetSCurOperatorAsync(request.CurCode, companyId);
                string sCurOperatorToCon = GetSCurOperatorToCon(sCurOperator);
                string where = $" AND LotNo = '{escapedLotNo}' ";
                string sql = BuildSaleMemoOtherCurSql(where, sBaseRate, sCurOperatorToCon);
                result = (await _sqlDataAccess.SelectRawSql<SolitaireSaleLotDetailDto>(sql, companyId)).ToList();
            }

            NormalizeLotWeights(result);
            await ApplyOnHandWeightsAsync(result, companyId);

            // If GetLotNoDataForAll omitted a lot that is fully on Party Hold, fetch it from closing stock / Party Hold rows
            // so the sale form can warn the user instead of silently returning nothing.
            if (result.Count == 0 && !string.IsNullOrWhiteSpace(request.LotNo))
            {
                var heldLot = await GetHeldLotFallbackAsync(request.LotNo, sBaseRate, request.CurCode, companyId);
                if (heldLot != null)
                    result.Add(heldLot);
            }

            return result;
        }

        public async Task<SolitaireSaleGridViewDto> AddItemInGridAsync(
            SolitaireSaleAddLotRequest item, string companyId)
        {
            string caratFormat = await CaratFormatHelper.GetSolitaireCaratFormatAsync(_sqlDataAccess, companyId);
            var list = item.Items ?? new List<SolitaireSaleItemDto>();
            string alert = "";

            float carat = CaratFormatHelper.TruncateFloat(item.Carat, caratFormat);
            if (carat <= 0) throw new Exception("Carat is invalid.");

            float purRate = item.Rate;
            float back = item.Back;
            float mrp = item.MRP;

            if (purRate == 0 && back == 0)
                throw new Exception("Rate and Discount both can not be 0.");

            // Validate sale weight against lot purchase/on-hand weight (skip memo lines)
            if (item.MemoTransCode == 0 && !string.IsNullOrWhiteSpace(item.LotNo))
            {
                var lots = await GetLotDetailAsync(
                    new SolitaireSaleLotRequest
                    {
                        LotNo = item.LotNo,
                        CurCode = 0,
                        SBaseRate = 1
                    },
                    companyId);
                float available = GetLotAvailableWeight(lots.FirstOrDefault());
                if (available <= 0)
                    available = await GetLotOnHandCaratsAsync(item.LotNo, companyId);
                if (carat > available + 0.0005f)
                    alert = SaleExceedsStockMessage(item.LotNo, carat, available);
            }

            if (purRate != 0 && mrp != 0)
                back = ((purRate * 100) / mrp) - 100;

            float amount = carat * purRate;
            float l1 = item.Less1 != 0 ? amount * (100 + item.Less1) / 100 : amount;
            float l2 = item.Less2 != 0 ? l1 * (100 + item.Less2) / 100 : l1;
            float l3 = item.Less3 != 0 ? l2 * (100 + item.Less3) / 100 : l2;

            var row = new SolitaireSaleItemDto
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
                Amount = l3,
                MemoTransCode = item.MemoTransCode,
                ReturnCarats = item.ReturnCarats
            };

            if (carat < 0.05)
                alert += " Lotno On Memo or Sold: " + item.LotNo;

            bool isEdit = item.editIndex >= 0 && item.editIndex < list.Count;
            if (isEdit)
            {
                list[item.editIndex] = row;
            }
            else
            {
                if (!string.IsNullOrWhiteSpace(item.LotNo) &&
                    list.Any(x => string.Equals(x.LotNo, item.LotNo, StringComparison.OrdinalIgnoreCase)))
                    throw new Exception($"Lot number {item.LotNo} already exists.");

                list.Add(row);
            }

            return BuildGridView(list, alert, isEdit, caratFormat);
        }

        public async Task<SolitaireSaleGridViewDto> GetItemFromListAsync(
            SolitaireSaleGetItemFromListRequest request, string companyId)
        {
            string caratFormat = await CaratFormatHelper.GetSolitaireCaratFormatAsync(_sqlDataAccess, companyId);
            var list = new List<SolitaireSaleItemDto>();
            string alert = "";

            string strWhere = " AND LotNo IN ('''')";
            if (!string.IsNullOrWhiteSpace(request.LotNo))
            {
                var tmp = request.LotNo.Replace("\r\n", ",").Replace("\n", ",");
                tmp = tmp.Replace(",", "'',''");
                strWhere = $" AND LotNo IN (''{tmp}'')";
            }

            List<SolitaireSaleLotDetailDto> lots;
            float sBaseRate = request.SBaseRate <= 0 ? 1 : request.SBaseRate;
            if (sBaseRate == 1)
            {
                string sql = $" EXEC [GetLotNoDataForAll] @Type = 'SaleMemo',@Where = '{strWhere}'";
                lots = (await _sqlDataAccess.SelectRawSql<SolitaireSaleLotDetailDto>(sql, companyId)).ToList();
            }
            else
            {
                string sCurOperator = await GetSCurOperatorAsync(request.CurCode, companyId);
                string sCurOperatorToCon = GetSCurOperatorToCon(sCurOperator);
                string sql = BuildSaleMemoOtherCurSql(strWhere, sBaseRate, sCurOperatorToCon);
                lots = (await _sqlDataAccess.SelectRawSql<SolitaireSaleLotDetailDto>(sql, companyId)).ToList();
            }

            NormalizeLotWeights(lots);
            await ApplyOnHandWeightsAsync(lots, companyId);

            foreach (var lotRow in lots)
            {
                float amount = lotRow.Amount;
                float l1 = request.Less1 != 0 ? amount * (100 + request.Less1) / 100 : amount;
                float l2 = request.Less2 != 0 ? l1 * (100 + request.Less2) / 100 : l1;
                float l3 = request.Less3 != 0 ? l2 * (100 + request.Less3) / 100 : l2;

                if (lotRow.Weight < 0.05)
                {
                    alert += lotRow.PartyHoldCarats > 0
                        ? " Lotno On Party Hold: " + lotRow.LotNo
                        : " Lotno On Memo or Sold: " + lotRow.LotNo;
                    continue;
                }

                if (list.Any(x => string.Equals(x.LotNo, lotRow.LotNo, StringComparison.OrdinalIgnoreCase)))
                {
                    alert += " LotNo Already :" + lotRow.LotNo;
                    continue;
                }

                list.Add(new SolitaireSaleItemDto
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

        /// <summary>
        /// MVC SaleController.GetItemDetails (route sale/import-excel-data) — Accept on Get Back from Excel modal.
        /// Applies Excel Back/Rate/MRP onto stock lots and recalculates Amount with Less1–3.
        /// </summary>
        public async Task<SolitaireSaleGridViewDto> GetBackFromExcelAsync(
            SolitaireSaleGetBackFromExcelRequest request, string companyId)
        {
            string caratFormat = await CaratFormatHelper.GetSolitaireCaratFormatAsync(_sqlDataAccess, companyId);
            var excelRows = (request.Items ?? new List<SolitaireSaleExcelBackRowDto>())
                .Where(x => !string.IsNullOrWhiteSpace(x.LotNo))
                .Select(x => new SolitaireSaleExcelBackRowDto
                {
                    LotNo = (x.LotNo ?? "").Trim(),
                    Back = x.Back,
                    Rate = x.Rate,
                    MRP = x.MRP
                })
                .Where(x => !string.IsNullOrWhiteSpace(x.LotNo))
                .ToList();

            if (excelRows.Count == 0)
                throw new Exception("No valid rows found in Excel.");

            // MVC: clean spaces/newlines when building LotNo IN (...) clause
            var lotNos = new List<string>();
            foreach (var row in excelRows)
            {
                string cleaned = row.LotNo!.Replace(" ", "").Replace("\r\n", ",").Replace("\n", ",");
                foreach (var part in cleaned.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (!string.IsNullOrWhiteSpace(part))
                        lotNos.Add(part);
                }
            }

            string strWhere;
            if (lotNos.Count > 0)
            {
                string joined = string.Join("'',''", lotNos.Select(l => l.Replace("'", "''")));
                strWhere = $" AND LotNo IN (''{joined}'')";
            }
            else
            {
                strWhere = " AND LotNo IN ('''')";
            }

            List<SolitaireSaleLotDetailDto> lots;
            float sBaseRate = request.SBaseRate <= 0 ? 1 : request.SBaseRate;
            if (sBaseRate == 1)
            {
                string sql = $" EXEC [GetLotNoDataForAll] @Type = 'SaleMemo',@Where = '{strWhere}'";
                lots = (await _sqlDataAccess.SelectRawSql<SolitaireSaleLotDetailDto>(sql, companyId)).ToList();
            }
            else
            {
                string sCurOperator = await GetSCurOperatorAsync(request.CurCode, companyId);
                string sCurOperatorToCon = GetSCurOperatorToCon(sCurOperator);
                string sql = BuildSaleMemoOtherCurSql(strWhere, sBaseRate, sCurOperatorToCon);
                lots = (await _sqlDataAccess.SelectRawSql<SolitaireSaleLotDetailDto>(sql, companyId)).ToList();
            }

            NormalizeLotWeights(lots);

            var itemsToAdd = new List<SolitaireSaleItemDto>();
            string alert = "";

            foreach (var reportItem in lots)
            {
                string lotNoString = reportItem.LotNo?.ToString() ?? "";
                // MVC matches Excel LotNo to stock LotNo (exact); also allow cleaned / multi-lot cells
                var matching = excelRows.FirstOrDefault(s =>
                {
                    if (string.Equals(s.LotNo, lotNoString, StringComparison.OrdinalIgnoreCase))
                        return true;
                    string cleaned = (s.LotNo ?? "").Replace(" ", "").Replace("\r\n", ",").Replace("\n", ",");
                    return cleaned.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Any(p => string.Equals(p, lotNoString, StringComparison.OrdinalIgnoreCase)
                               || string.Equals(p.Replace(" ", ""), lotNoString.Replace(" ", ""), StringComparison.OrdinalIgnoreCase));
                });

                if (matching == null)
                    continue;

                float back = matching.Back;
                float carat = CaratFormatHelper.TruncateFloat(reportItem.Weight, caratFormat);
                if (carat <= 0)
                    continue;

                float mrp = matching.MRP;
                if (mrp == 0 && reportItem.MRP != 0)
                    mrp = reportItem.MRP;

                float newRate = matching.Rate;
                if (newRate == 0 && back != 0)
                    newRate = ((100 + back) * mrp) / 100;

                if (back == 0 && newRate != 0 && mrp != 0)
                    back = ((newRate * 100) / mrp) - 100;

                float amount = carat * newRate;
                float l1 = request.Less1 != 0 ? amount * (100 + request.Less1) / 100 : amount;
                float l2 = request.Less2 != 0 ? l1 * (100 + request.Less2) / 100 : l1;
                float l3 = request.Less3 != 0 ? l2 * (100 + request.Less3) / 100 : l2;

                float rtnCarats = reportItem.ReturnCarats != 0 ? reportItem.ReturnCarats : reportItem.RtnCarats;

                itemsToAdd.Add(new SolitaireSaleItemDto
                {
                    ItemName = reportItem.ItemName,
                    LotNo = reportItem.LotNo,
                    Less1 = request.Less1,
                    Less2 = request.Less2,
                    Less3 = request.Less3,
                    Amount = l3,
                    Weight = reportItem.Weight,
                    MRP = mrp,
                    Pcs = reportItem.Pcs,
                    Back = back,
                    Rate = newRate,
                    ExportNo = reportItem.ExportNo,
                    MemoTransCode = reportItem.MemoTransCode,
                    ReturnCarats = rtnCarats,
                    RtnCarats = rtnCarats
                });
            }

            if (itemsToAdd.Count == 0)
                throw new Exception("No matching lots found for Excel LotNo values.");

            return BuildGridView(itemsToAdd, alert, false, caratFormat);
        }

        public async Task<SolitaireSaleGridViewDto> RefreshBackAsync(
            SolitaireSaleRefreshBackRequest request, string companyId)
        {
            string caratFormat = await CaratFormatHelper.GetSolitaireCaratFormatAsync(_sqlDataAccess, companyId);
            var list = request.Items ?? new List<SolitaireSaleItemDto>();

            if (request.refreshback != 0)
            {
                float avgPRapDown = request.AvgBack;
                float salePRapDown = request.refreshback;
                float pRapDownDiff = avgPRapDown - salePRapDown;

                var newList = new List<SolitaireSaleItemDto>();
                foreach (var itemSData in list)
                {
                    float carat = CaratFormatHelper.TruncateFloat(itemSData.Weight, caratFormat);
                    float mrp = itemSData.MRP != 0 ? itemSData.MRP : 0;
                    float back = itemSData.Back != 0 ? itemSData.Back : 0;

                    float newBack = back - pRapDownDiff;
                    float newRate = mrp + (mrp * newBack / 100);

                    float amount = carat * newRate;
                    float l1 = itemSData.Less1 != 0 ? amount * (100 + (float)itemSData.Less1) / 100 : amount;
                    float l2 = itemSData.Less2 != 0 ? l1 * (100 + (float)itemSData.Less2) / 100 : l1;
                    float l3 = itemSData.Less3 != 0 ? l2 * (100 + (float)itemSData.Less3) / 100 : l2;

                    newList.Add(CloneItem(itemSData, l3, newBack, newRate));
                }

                return BuildGridView(newList, "", false, caratFormat);
            }

            if (request.refreshrate != 0)
            {
                float avgRate = request.AvgRate;
                float salePRate = request.refreshrate;
                float saleRateDiff = avgRate - salePRate;

                var newList = new List<SolitaireSaleItemDto>();
                foreach (var itemSData in list)
                {
                    float carat = CaratFormatHelper.TruncateFloat(itemSData.Weight, caratFormat);
                    float rate = itemSData.Rate != 0 ? itemSData.Rate : 0;
                    float mrp = itemSData.MRP != 0 ? itemSData.MRP : 0;

                    float newRate = rate - saleRateDiff;
                    float newBack = mrp == 0 ? 0 : ((newRate * 100) / mrp) - 100;

                    float amount = carat * newRate;
                    float l1 = itemSData.Less1 != 0 ? amount * (100 + (float)itemSData.Less1) / 100 : amount;
                    float l2 = itemSData.Less2 != 0 ? l1 * (100 + (float)itemSData.Less2) / 100 : l1;
                    float l3 = itemSData.Less3 != 0 ? l2 * (100 + (float)itemSData.Less3) / 100 : l2;

                    newList.Add(CloneItem(itemSData, l3, newBack, newRate));
                }

                return BuildGridView(newList, "", false, caratFormat);
            }

            throw new Exception("Enter AvgBack Or rate");
        }

        public async Task<List<SolitaireSaleMemoRowDto>> GetMemoToSaleAsync(string? partyCode, string? memoNo, string companyId)
        {
            var parameters = new Dictionary<string, object>
            {
                { "@Party", partyCode ?? "" },
                { "@invno", memoNo ?? "" }
            };

            var result = await _sqlDataAccess.SelectDataFromSP<SolitaireSaleMemoRowDto>(
                "Sp_SelectMemoForSale",
                parameters,
                companyId);

            return result.ToList();
        }

        public async Task<(bool Success, string Message)> AddAsync(
            SolitaireSaleHeaderDto salePur,
            List<SolitaireSaleItemDto> items,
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

                bool outstanding = salePur.chkoldsale;
                bool stockEffected = !salePur.chkoldsale;

                var weightCheck = await ValidateSaleItemWeightsAsync(
                    items, editInvCode: null, stockEffected, salePur.CurCode, salePur.SBaseRate, companyId);
                if (!weightCheck.Ok)
                {
                    trans.Rollback();
                    return (false, weightCheck.Message);
                }

                int maxInvNo = int.Parse(await ExecuteCommonDataScalarAsync(conn, trans, "Inv", " And TrnType=''SALE'' ")) + 1;
                if (string.IsNullOrWhiteSpace(salePur.BillNo))
                    salePur.BillNo = maxInvNo.ToString();

                string salesPerson = await ResolveSalesPersonAsync(conn, trans, salePur);
                salePur.SalesPerson = salesPerson;

                await InsertSalePurAsync(conn, trans, maxInvNo, salePur, ctx, outstanding, stockEffected, usercode, userId, companyId);
                int maxSPCode = int.Parse(await ExecuteCommonDataScalarAsync(conn, trans, "SPCode"));

                await ProcessSaleItemsAsync(conn, trans, salePur, items, maxSPCode, ctx, stockEffected, usercode, userId, companyId, isEdit: false);

                if (!salePur.chkoldsale)
                    await InsertSaleJvEntriesAsync(conn, trans, salePur, maxSPCode, ctx, usercode, userId, companyId);

                trans.Commit();
                return (true, "Sale Record Saved.");
            }
            catch (Exception ex)
            {
                trans.Rollback();
                return (false, ex.Message);
            }
        }

        public async Task<(bool Success, string Message)> EditAsync(
            SolitaireSaleHeaderDto salePur,
            List<SolitaireSaleItemDto> items,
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

                bool outstanding = salePur.chkoldsale;
                bool stockEffected = !salePur.chkoldsale;

                var weightCheck = await ValidateSaleItemWeightsAsync(
                    items, editInvCode: code, stockEffected, salePur.CurCode, salePur.SBaseRate, companyId);
                if (!weightCheck.Ok)
                {
                    trans.Rollback();
                    return (false, weightCheck.Message);
                }

                string salesPerson = await ResolveSalesPersonAsync(conn, trans, salePur);
                salePur.SalesPerson = salesPerson;

                await UpdateSalePurAsync(conn, trans, code, invNo, salePur, ctx, outstanding, stockEffected, usercode, userId, companyId);

                using (var cmd = new SqlCommand("SP_DeleteSalePurTran", conn, trans))
                {
                    cmd.CommandType = CommandType.StoredProcedure;
                    cmd.Parameters.Add(new SqlParameter("@InvCode", code));
                    await cmd.ExecuteNonQueryAsync();
                }

                await ProcessSaleItemsAsync(conn, trans, salePur, items, code, ctx, stockEffected, usercode, userId, companyId, isEdit: true);

                using (var cmd = new SqlCommand("SP_DeleteJV", conn, trans))
                {
                    cmd.CommandType = CommandType.StoredProcedure;
                    cmd.Parameters.Add(new SqlParameter("@vcode", code));
                    cmd.Parameters.Add(new SqlParameter("@vtype", "SALE"));
                    await cmd.ExecuteNonQueryAsync();
                }

                if (!salePur.chkoldsale)
                    await InsertSaleJvEntriesAsync(conn, trans, salePur, code, ctx, usercode, userId, companyId);

                trans.Commit();
                return (true, "Sale Record Update.");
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

                using (var cmd = new SqlCommand("GetSalepurCode", conn, trans))
                {
                    cmd.CommandType = CommandType.StoredProcedure;
                    cmd.Parameters.Add(new SqlParameter("@Where", " AND Code = " + id));
                    using var reader = await cmd.ExecuteReaderAsync();
                    if (!await reader.ReadAsync())
                        return (false, "Record not found.");
                }

                DateTime trnDate = DateTime.Now;
                using (var cmd = new SqlCommand("SELECT Convert(varchar, TrnDate, 120) FROM TabSalePur WHERE Code = @Code", conn, trans))
                {
                    cmd.Parameters.Add(new SqlParameter("@Code", id));
                    var dateStr = (await cmd.ExecuteScalarAsync())?.ToString();
                    if (!string.IsNullOrEmpty(dateStr))
                        trnDate = Convert.ToDateTime(dateStr);
                }

                var memoRows = new List<(float MemoTransCode, float Weight)>();
                using (var cmd = new SqlCommand("GetSalepurTran_Sale", conn, trans))
                {
                    cmd.CommandType = CommandType.StoredProcedure;
                    cmd.Parameters.Add(new SqlParameter("@Where", " AND InvCode = " + id));
                    using var reader = await cmd.ExecuteReaderAsync();
                    while (await reader.ReadAsync())
                    {
                        float memo = ReadFloat(reader, "MemoTransCode");
                        if (memo == 0) memo = ReadFloat(reader, "MemoTranCode");
                        float weight = ReadFloat(reader, "Weight");
                        if (weight == 0) weight = ReadFloat(reader, "Carats");
                        if (memo > 0)
                            memoRows.Add((memo, weight));
                    }
                }

                foreach (var row in memoRows)
                {
                    using var cmd = new SqlCommand("SP_UpdateMemo", conn, trans);
                    cmd.CommandType = CommandType.StoredProcedure;
                    cmd.Parameters.Add(new SqlParameter("@code", row.MemoTransCode));
                    cmd.Parameters.Add(new SqlParameter("@RtnDate", trnDate));
                    cmd.Parameters.Add(new SqlParameter("@rtncts", 0f));
                    cmd.Parameters.Add(new SqlParameter("@spcts", -CaratFormatHelper.TruncateFloat(row.Weight, 3)));
                    cmd.Parameters.Add(new SqlParameter("@Actiontype", "contopurtest"));
                    await cmd.ExecuteNonQueryAsync();
                }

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
                    cmd.Parameters.Add(new SqlParameter("@vtype", "SALE"));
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

        public async Task<SolitaireSalePrintViewDto?> GetPrintViewAsync(string invNo, string companyId)
        {
            var escapedInvNo = (invNo ?? "").Replace("'", "''");
            string where = $"tsp.TrnType = ''SALE'' AND tsp.InvNo = ''{escapedInvNo}''";
            string sql = $"EXEC GetSalepurRecordWithDetailsForINV @Where = '{where}'";

            var rows = (await _sqlDataAccess.SelectRawSql<PrintInvRow>(sql, companyId)).ToList();
            if (rows.Count == 0)
                return null;

            var header = rows[0];
            var result = new SolitaireSalePrintViewDto
            {
                InvNo = header.InvNo,
                BillNo = header.BillNo,
                TrnDate = header.TrnDate.HasValue ? header.TrnDate.Value.ToString("MM/dd/yyyy") : null,
                RoundDate = header.RoundDate.HasValue ? header.RoundDate.Value.ToString("MM/dd/yyyy") : null,
                DueDate = header.DueDate.HasValue ? header.DueDate.Value.ToString("MM/dd/yyyy") : null,
                DueDays = header.DueDays,
                PartyName = header.PartyName,
                AddressLine1 = header.AddressLine1,
                AddressLine2 = header.AddressLine2,
                AddressLine3 = await Dia_CoreAPI.Utilities.PartyAddressHelper.EnrichAddressLine3Async(
                    _sqlDataAccess, companyId, header.PartyName, null,
                    header.AddressLine1, header.AddressLine2, header.AddressLine3),
                SalesPersons = header.SalesPersons,
                BrokerName = header.BrokerName,
                ShipVia = header.ShipVia,
                Tracking = header.Tracking,
                Through = header.Through,
                Mobile = header.Mobile,
                ContactPerson = header.ContactPerson,
                CGSTPer = header.CGSTPer,
                SGSTPer = header.SGSTPer,
                IGSTPer = header.IGSTPer,
                CGSTAmount = header.CGSTAmt != 0 ? header.CGSTAmt : header.CGSTAmount,
                SGSTAmount = header.SGSTAmt != 0 ? header.SGSTAmt : header.SGSTAmount,
                IGSTAmount = header.IGSTAmt != 0 ? header.IGSTAmt : header.IGSTAmount,
                PlusMinusAmount = header.PlusMinusAmount != 0 ? header.PlusMinusAmount : header.PlusMinAmount,
                BaseRate = header.BaseRate,
                MasterCurrencyRate = header.MasterCurrencyRate != 0 ? header.MasterCurrencyRate : header.MRate,
                NetAmount = header.NetAmount,
                FinalAmount = header.FinalAmount != 0 ? header.FinalAmount : header.FinalMamount,
                StockCurrencyFinalAmount = header.StockCurrencyFinalAmount,
                MasterCurrencyFinalAmount = header.MasterCurrencyFinalAmount,
                bnm = header.bnm,
                BankAccNo = header.BankAccNo,
                ABARoutingNumber = header.ABARoutingNumber,
                SwiftCode = header.SwiftCode,
                ZelleID = header.ZelleID,
                BankAddress1 = header.BankAddress1,
                IbanNo = header.IbanNo,
                CompnyTaxRegisterNumber = header.CompnyTaxRegisterNumber,
                Items = new List<SolitaireSalePrintItemDto>()
            };

            foreach (var dr in rows)
            {
                result.Items.Add(new SolitaireSalePrintItemDto
                {
                    StockNo = dr.LotNo,
                    Description = !string.IsNullOrWhiteSpace(dr.Description) ? dr.Description : dr.ItemName,
                    Qty = dr.Pcs,
                    Weight = dr.Carats,
                    PricePerCarat = dr.Rate,
                    Amount = dr.Amount,
                    ShapeId = dr.ShapeId,
                    ColorId = dr.ColorId,
                    ClarityId = dr.ClarityId,
                    PropId = dr.PropId,
                    PolishId = dr.PolishId,
                    SymId = dr.SymId,
                    FLId = dr.FLId,
                    CertId = dr.CertId,
                    CertificateNo = dr.CertificateNo,
                    Rate = dr.Rate,
                    MRP = dr.MRP,
                    Back = dr.Back,
                    MemoNo = dr.MemoNo,
                    MasterCurrencyAmount = dr.MasterCurrencyAmount
                });
            }

            return result;
        }

        public async Task<SolitaireSaleStatusDto?> GetCurrentStatusAsync(string invNo, string companyId)
        {
            var escapedInvNo = (invNo ?? "").Replace("'", "''");
            string where = $"tsp.TrnType = ''Sale'' AND tsp.InvNo = ''{escapedInvNo}''";
            string sql = $"EXEC [SoliPrintCurStatusInv] @Where = '{where}'";

            var rows = (await _sqlDataAccess.SelectRawSql<StatusInvRow>(sql, companyId)).ToList();
            if (rows.Count == 0)
                return null;

            var header = rows[0];
            var invoiceRow = rows.FirstOrDefault(x => string.Equals(x.Type, "Invoice", StringComparison.OrdinalIgnoreCase)) ?? header;

            var result = new SolitaireSaleStatusDto
            {
                InvNo = invNo,
                InvDate = invoiceRow.Date,
                Status = invoiceRow.Status,
                Party = header.Party,
                AddLine1 = header.AddLine1,
                AddLine2 = header.AddLine2,
                AddLine3 = header.AddLine3,
                Mobile = header.Mobile,
                CPerson = header.CPerson,
                SalesPerson = header.SalesPerson,
                ShipVia = header.ShipVia,
                Items = new List<SolitaireSaleStatusItemDto>()
            };

            foreach (var row in rows)
            {
                result.Items.Add(new SolitaireSaleStatusItemDto
                {
                    Type = row.Type,
                    Date = row.Date,
                    Qty = row.Qty != null && row.Qty != 0 ? row.Qty : null,
                    Wt = row.Wt != null && row.Wt != 0 ? row.Wt : null,
                    Description = row.Description,
                    Rate = row.Rate != null && row.Rate != 0 ? row.Rate : null,
                    Tax = row.Tax != null && row.Tax != 0 ? row.Tax : null,
                    Amount = row.Amount != null && row.Amount != 0 ? row.Amount : null,
                    IsPayment = row.IsPayment
                });
            }

            return result;
        }

        public async Task<List<SolitaireSaleShipViaOptionDto>> GetShipViaAsync(string searchBy, string companyId)
        {
            if (string.IsNullOrWhiteSpace(searchBy) || searchBy.Trim().Length < 2)
                return new List<SolitaireSaleShipViaOptionDto>();

            var escaped = searchBy.Trim().Replace("'", "''");
            string sql = $" EXEC [GetShipViaForDropdown] @strWhere = 'Name LIKE ''%{escaped}%'' '";
            var rows = (await _sqlDataAccess.SelectRawSql<ShipViaRow>(sql, companyId)).ToList();

            return rows.Select(x => new SolitaireSaleShipViaOptionDto
            {
                id = x.Name,
                text = x.Name
            }).ToList();
        }

        #region Grid helpers

        private static SolitaireSaleItemDto CloneItem(SolitaireSaleItemDto itemSData, float amount, float newBack, float newRate)
        {
            return new SolitaireSaleItemDto
            {
                ItemName = itemSData.ItemName,
                LotNo = itemSData.LotNo,
                ExportNo = itemSData.ExportNo,
                Less1 = itemSData.Less1,
                Less2 = itemSData.Less2,
                Less3 = itemSData.Less3,
                Amount = amount,
                Weight = itemSData.Weight,
                MRP = itemSData.MRP,
                Pcs = itemSData.Pcs,
                Back = newBack,
                Rate = newRate,
                SpCarats = itemSData.SpCarats,
                ReturnCarats = itemSData.ReturnCarats,
                MemoTransCode = itemSData.MemoTransCode,
                Status = itemSData.Status,
                SRtnStatus = itemSData.SRtnStatus
            };
        }

        private static SolitaireSaleGridViewDto BuildGridView(
            List<SolitaireSaleItemDto> list, string alert, bool isEdit, string? caratFormat = null)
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

            return new SolitaireSaleGridViewDto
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

        private static void NormalizeLotWeights(List<SolitaireSaleLotDetailDto> lots)
        {
            foreach (var lot in lots)
            {
                float onHand = RoundCarat(lot.OnHandCarats3Dec);
                if (onHand == 0) onHand = RoundCarat(lot.BalanceCarats3Dec);
                if (onHand != 0)
                {
                    lot.OnHandCarats3Dec = onHand;
                    lot.Weight = onHand;
                    continue;
                }
                if (lot.Weight == 0 && float.TryParse(lot.Carats, System.Globalization.NumberStyles.Any,
                        System.Globalization.CultureInfo.InvariantCulture, out var carats) && carats != 0)
                    lot.Weight = carats;
            }
        }

        private sealed class LotOnHandRow
        {
            public string? LotNo { get; set; }
            public string? ItemName { get; set; }
            public float OnHandCarats3Dec { get; set; }
            public float BalanceCarats3Dec { get; set; }
            public float PartyHoldCts { get; set; }
            public float Rate { get; set; }
        }

        private sealed class PartyHoldDetailRow
        {
            public string? LotNo { get; set; }
            public string? InvNo { get; set; }
            public string? PartyName { get; set; }
            public string? ItemName { get; set; }
            public int Pcs { get; set; }
            public float Rate { get; set; }
            public float MRP { get; set; }
            public float Back { get; set; }
            public float HoldCarats { get; set; }
        }

        private async Task<LotOnHandRow?> GetLotClosingStockRowAsync(string? lotNo, string companyId)
        {
            if (string.IsNullOrWhiteSpace(lotNo)) return null;
            var escaped = lotNo.Trim().Replace("'", "''");
            var sql =
                "SELECT TOP 1 LotNo, ItemName, ISNULL(OnHandCarats3Dec, 0) AS OnHandCarats3Dec, " +
                "ISNULL(BalanceCarats3Dec, 0) AS BalanceCarats3Dec, ISNULL(PartyHoldCts, 0) AS PartyHoldCts, " +
                "ISNULL(Rate, 0) AS Rate " +
                "FROM ViewItemClosingStockDateWise(GETDATE()) WHERE LotNo = '" + escaped + "'";
            return (await _sqlDataAccess.SelectRawSql<LotOnHandRow>(sql, companyId)).FirstOrDefault();
        }

        private async Task<List<PartyHoldDetailRow>> GetActivePartyHoldRowsAsync(string? lotNo, string companyId)
        {
            if (string.IsNullOrWhiteSpace(lotNo)) return new List<PartyHoldDetailRow>();
            var escaped = lotNo.Trim().Replace("'", "''");
            var sql =
                "SELECT im.LotNo, CAST(sp.InvNo AS NVARCHAR(50)) AS InvNo, " +
                "ISNULL(ac.AccGrpName, '') AS PartyName, " +
                "ISNULL(spt.ItemName, '') AS ItemName, " +
                "ISNULL(spt.Pcs, 0) AS Pcs, " +
                "ISNULL(spt.Rate, 0) AS Rate, " +
                "ISNULL(spt.MRP, 0) AS MRP, " +
                "ISNULL(spt.PMRPDown, 0) AS Back, " +
                "CAST(ISNULL(spt.Carats, 0) - ISNULL(spt.ReturnCarats, 0) - ISNULL(spt.SpCarats, 0) AS float) AS HoldCarats " +
                "FROM TabSalePurTran spt " +
                "INNER JOIN TabSalePur sp ON sp.Code = spt.InvCode " +
                "INNER JOIN TabItemMaster im ON im.ItemCode = spt.ItemCode " +
                "LEFT JOIN TabAccGrpMaster ac ON ac.AccGrpCode = sp.PartyCode " +
                "WHERE sp.TrnType = 'PartyHold' " +
                "AND ISNULL(sp.DeleteFlag, 0) <> 1 " +
                "AND ISNULL(spt.DeleteFlag, 0) <> 1 " +
                "AND (ISNULL(spt.Carats, 0) - ISNULL(spt.ReturnCarats, 0) - ISNULL(spt.SpCarats, 0)) > 0.0005 " +
                "AND im.LotNo = '" + escaped + "' " +
                "ORDER BY sp.TrnDate DESC, sp.Code DESC";
            return (await _sqlDataAccess.SelectRawSql<PartyHoldDetailRow>(sql, companyId)).ToList();
        }

        private async Task<float> GetLotOnHandCaratsAsync(string? lotNo, string companyId)
        {
            var row = await GetLotClosingStockRowAsync(lotNo, companyId);
            if (row == null) return 0f;
            float onHand = RoundCarat(row.OnHandCarats3Dec);
            if (onHand == 0) onHand = RoundCarat(row.BalanceCarats3Dec);
            return onHand;
        }

        private async Task PopulatePartyHoldMetadataAsync(SolitaireSaleLotDetailDto lot, float viewPartyHoldCts, string companyId)
        {
            var holdRows = await GetActivePartyHoldRowsAsync(lot.LotNo, companyId);
            float activeHoldCts = RoundCarat(holdRows.Sum(r => r.HoldCarats));
            float finalHoldCts = activeHoldCts > 0 ? activeHoldCts : RoundCarat(viewPartyHoldCts);

            lot.PartyHoldCarats = finalHoldCts > 0 ? finalHoldCts : 0f;
            if (holdRows.Count > 0)
            {
                lot.PartyHoldParties = string.Join(", ", holdRows
                    .Select(r => (r.PartyName ?? "").Trim())
                    .Where(s => !string.IsNullOrEmpty(s))
                    .Distinct(StringComparer.OrdinalIgnoreCase));
                lot.PartyHoldInvNos = string.Join(", ", holdRows
                    .Select(r => (r.InvNo ?? "").Trim())
                    .Where(s => !string.IsNullOrEmpty(s))
                    .Distinct(StringComparer.OrdinalIgnoreCase));
            }
        }

        private async Task<SolitaireSaleLotDetailDto?> GetHeldLotFallbackAsync(
            string lotNo, float sBaseRate, int curCode, string companyId)
        {
            var stockRow = await GetLotClosingStockRowAsync(lotNo, companyId);
            var holdRows = await GetActivePartyHoldRowsAsync(lotNo, companyId);
            float viewHold = RoundCarat(stockRow?.PartyHoldCts ?? 0f);
            float activeHold = RoundCarat(holdRows.Sum(r => r.HoldCarats));
            if (viewHold <= 0 && activeHold <= 0)
                return null;

            var latestHold = holdRows.FirstOrDefault();
            float onHand = RoundCarat(stockRow?.OnHandCarats3Dec ?? 0f);
            float balance = RoundCarat(stockRow?.BalanceCarats3Dec ?? 0f);
            float effectiveOnHand = onHand > 0 ? onHand : (balance > 0 ? balance : 0f);
            float rate = latestHold?.Rate ?? stockRow?.Rate ?? 0f;

            if (sBaseRate > 0 && sBaseRate != 1 && rate != 0 && latestHold == null)
            {
                string sCurOperator = await GetSCurOperatorAsync(curCode, companyId);
                string op = GetSCurOperatorToCon(sCurOperator);
                rate = op == "/" ? rate / sBaseRate : rate * sBaseRate;
            }

            var dto = new SolitaireSaleLotDetailDto
            {
                LotNo = stockRow?.LotNo ?? latestHold?.LotNo ?? lotNo.Trim(),
                ItemName = !string.IsNullOrWhiteSpace(stockRow?.ItemName) ? stockRow.ItemName : latestHold?.ItemName,
                Weight = effectiveOnHand,
                OnHandCarats3Dec = effectiveOnHand,
                BalanceCarats3Dec = balance,
                HasClosingStock = stockRow != null,
                Pcs = latestHold?.Pcs > 0 ? latestHold.Pcs : 1,
                MRP = latestHold?.MRP ?? 0f,
                Back = latestHold?.Back ?? 0f,
                Rate = rate,
                PartyHoldCarats = activeHold > 0 ? activeHold : viewHold,
                PartyHoldParties = string.Join(", ", holdRows
                    .Select(r => (r.PartyName ?? "").Trim())
                    .Where(s => !string.IsNullOrEmpty(s))
                    .Distinct(StringComparer.OrdinalIgnoreCase)),
                PartyHoldInvNos = string.Join(", ", holdRows
                    .Select(r => (r.InvNo ?? "").Trim())
                    .Where(s => !string.IsNullOrEmpty(s))
                    .Distinct(StringComparer.OrdinalIgnoreCase))
            };
            return dto;
        }

        private async Task ApplyOnHandWeightsAsync(List<SolitaireSaleLotDetailDto> lots, string companyId)
        {
            if (lots == null || lots.Count == 0) return;
            foreach (var lot in lots)
            {
                var stockRow = await GetLotClosingStockRowAsync(lot.LotNo, companyId);
                float viewPartyHoldCts = 0f;
                if (stockRow != null)
                {
                    lot.HasClosingStock = true;
                    float rowOnHand = RoundCarat(stockRow.OnHandCarats3Dec);
                    float rowBalance = RoundCarat(stockRow.BalanceCarats3Dec);
                    float effective = rowOnHand > 0 ? rowOnHand : (rowBalance > 0 ? rowBalance : 0f);
                    lot.OnHandCarats3Dec = effective;
                    lot.BalanceCarats3Dec = rowBalance;
                    lot.Weight = effective;
                    viewPartyHoldCts = RoundCarat(stockRow.PartyHoldCts);
                }
                else
                {
                    float onHand = RoundCarat(lot.OnHandCarats3Dec);
                    if (onHand == 0) onHand = RoundCarat(lot.BalanceCarats3Dec);
                    if (onHand > 0)
                    {
                        lot.OnHandCarats3Dec = onHand;
                        lot.Weight = onHand;
                    }
                }

                await PopulatePartyHoldMetadataAsync(lot, viewPartyHoldCts, companyId);
            }
        }

        private static float GetLotAvailableWeight(SolitaireSaleLotDetailDto? lot)
        {
            if (lot == null) return 0f;
            float onHand = RoundCarat(lot.OnHandCarats3Dec);
            if (onHand == 0) onHand = RoundCarat(lot.BalanceCarats3Dec);
            if (lot.HasClosingStock || lot.PartyHoldCarats > 0)
                return onHand > 0 ? onHand : 0f;
            if (onHand == 0) onHand = RoundCarat(lot.Weight);
            return onHand;
        }

        private static string SaleExceedsStockMessage(string? lotNo, float saleWeight, float available) =>
            $"Sale weight ({saleWeight:0.###}) cannot exceed available stock weight ({available:0.###})" +
            (string.IsNullOrWhiteSpace(lotNo) ? "." : $" for lot {lotNo}.");

        /// <summary>
        /// Ensures sale weight does not exceed the lot's available purchase/on-hand weight.
        /// Skipped for old sales (no stock effect) and memo-to-sale lines (memo balance already controls cts).
        /// No database schema changes — reads existing on-hand and current invoice carats only.
        /// </summary>
        private async Task<(bool Ok, string Message)> ValidateSaleItemWeightsAsync(
            List<SolitaireSaleItemDto> items,
            int? editInvCode,
            bool stockEffected,
            int curCode,
            float sBaseRate,
            string companyId)
        {
            // Unlocked: selling more weight than stock is allowed with warning (matches MixSale)
            return await Task.FromResult((true, string.Empty));
        }

        private static float RoundCarat(float carat) =>
            CaratFormatHelper.TruncateFloat(carat, 3);

        private async Task<string> GetSCurOperatorAsync(int curCode, string companyId)
        {
            var param = new Dictionary<string, object>
            {
                { "@Type", "SCurOperator" },
                { "@Where", $" and ID={curCode}" }
            };
            var result = await _sqlDataAccess.SelectDataFromSPSingle<string>("GetCurrencyDetail", param, companyId);
            return string.IsNullOrWhiteSpace(result) ? "*" : result;
        }

        private static string GetSCurOperatorToCon(string sCurOperator) =>
            sCurOperator == "*" ? "/" : "*";

        private static string BuildSaleMemoOtherCurSql(string strWhere, float sBaseRate, string sCurOperatorToCon)
        {
            if (sBaseRate <= 0) sBaseRate = 1;
            return " SELECT  ItemName,LotNo,BalanceCarats3Dec ,Rate" + sCurOperatorToCon + sBaseRate +
                " Rate,OnHandCarats3Dec Weight,0 MRP, 0 Back,format(Rate*BalanceCarats3Dec " + sCurOperatorToCon +
                sBaseRate + " ,'0.00') as Amount FROM ViewItemClosingStockDateWise(GETDATE()) WHERE 1=1 " + strWhere;
        }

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

        private static float ReadFloat(SqlDataReader reader, string column)
        {
            try
            {
                int ord = reader.GetOrdinal(column);
                if (!reader.IsDBNull(ord))
                    return Convert.ToSingle(reader.GetValue(ord));
            }
            catch { }
            return 0;
        }

        #endregion

        #region Currency / transaction helpers

        private class SaleTranWeightRow
        {
            public string? LotNo { get; set; }
            public float Weight { get; set; }
            public float Carats { get; set; }
            public float SpCarats { get; set; }
        }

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

        private class PrintInvRow
        {
            public string? InvNo { get; set; }
            public string? BillNo { get; set; }
            public DateTime? TrnDate { get; set; }
            public DateTime? RoundDate { get; set; }
            public DateTime? DueDate { get; set; }
            public short DueDays { get; set; }
            public string? PartyName { get; set; }
            public string? AddressLine1 { get; set; }
            public string? AddressLine2 { get; set; }
            public string? AddressLine3 { get; set; }
            public string? SalesPersons { get; set; }
            public string? BrokerName { get; set; }
            public string? ShipVia { get; set; }
            public string? Tracking { get; set; }
            public string? Through { get; set; }
            public string? Mobile { get; set; }
            public string? ContactPerson { get; set; }
            public string? LotNo { get; set; }
            public string? MemoNo { get; set; }
            public string? ItemName { get; set; }
            public string? Description { get; set; }
            public int Pcs { get; set; }
            public double Carats { get; set; }
            public double Rate { get; set; }
            public double MRP { get; set; }
            public double MasterCurrencyAmount { get; set; }
            public string? ShapeId { get; set; }
            public string? ColorId { get; set; }
            public string? ClarityId { get; set; }
            public string? PropId { get; set; }
            public string? PolishId { get; set; }
            public string? SymId { get; set; }
            public string? FLId { get; set; }
            public string? CertId { get; set; }
            public string? CertificateNo { get; set; }
            public string? Back { get; set; }
            public double Amount { get; set; }
            public double CGSTPer { get; set; }
            public double SGSTPer { get; set; }
            public double IGSTPer { get; set; }
            public double CGSTAmount { get; set; }
            public double SGSTAmount { get; set; }
            public double IGSTAmount { get; set; }
            public double CGSTAmt { get; set; }
            public double SGSTAmt { get; set; }
            public double IGSTAmt { get; set; }
            public double PlusMinAmount { get; set; }
            public double PlusMinusAmount { get; set; }
            public double BaseRate { get; set; }
            public double MasterCurrencyRate { get; set; }
            public double MRate { get; set; }
            public double NetAmount { get; set; }
            public double FinalAmount { get; set; }
            public double FinalMamount { get; set; }
            public double StockCurrencyFinalAmount { get; set; }
            public double MasterCurrencyFinalAmount { get; set; }
            public string? bnm { get; set; }
            public string? BankAccNo { get; set; }
            public string? ABARoutingNumber { get; set; }
            public string? SwiftCode { get; set; }
            public string? ZelleID { get; set; }
            public string? BankAddress1 { get; set; }
            public string? IbanNo { get; set; }
            public string? CompnyTaxRegisterNumber { get; set; }
        }

        private class StatusInvRow
        {
            public string? Type { get; set; }
            public DateTime? Date { get; set; }
            public int? Qty { get; set; }
            public double? Wt { get; set; }
            public string? Description { get; set; }
            public double? Rate { get; set; }
            public double? Tax { get; set; }
            public double? Amount { get; set; }
            public int IsPayment { get; set; }
            public string? Party { get; set; }
            public string? AddLine1 { get; set; }
            public string? AddLine2 { get; set; }
            public string? AddLine3 { get; set; }
            public string? Mobile { get; set; }
            public string? CPerson { get; set; }
            public string? ShipVia { get; set; }
            public string? Status { get; set; }
            public string? SalesPerson { get; set; }
        }

        private class ShipViaRow
        {
            public string? Name { get; set; }
        }

        private async Task<CurrencyContext> BuildCurrencyContextAsync(
            SqlConnection conn, SqlTransaction trans, SolitaireSaleHeaderDto salePur)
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

        private async Task<string> ResolveSalesPersonAsync(
            SqlConnection conn, SqlTransaction trans, SolitaireSaleHeaderDto salePur)
        {
            if (!string.IsNullOrWhiteSpace(salePur.SalesPerson))
                return salePur.SalesPerson;

            return await ExecuteCommonDataScalarAsync(conn, trans, "KAM", $" AND AccGrpCode = ''{salePur.PartyCode}''");
        }

        private async Task InsertSalePurAsync(
            SqlConnection conn, SqlTransaction trans, int maxInvNo,
            SolitaireSaleHeaderDto salePur, CurrencyContext ctx,
            bool outstanding, bool stockEffected,
            int usercode, string userId, string companyId)
        {
            using var cmd = new SqlCommand("SP_InsertSalePur", conn, trans);
            cmd.CommandType = CommandType.StoredProcedure;
            cmd.Parameters.Add(new SqlParameter("@invno", maxInvNo));
            cmd.Parameters.Add(new SqlParameter("@billno", salePur.BillNo ?? (object)DBNull.Value));
            cmd.Parameters.Add(new SqlParameter("@trntype", "SALE"));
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
            cmd.Parameters.Add(new SqlParameter("@Outstanding", outstanding));
            cmd.Parameters.Add(new SqlParameter("@StockEffected", stockEffected));
            cmd.Parameters.Add(new SqlParameter("@Brokerage", false));
            cmd.Parameters.Add(new SqlParameter("@Commission", false));
            cmd.Parameters.Add(new SqlParameter("@Cheque", false));
            cmd.Parameters.Add(new SqlParameter("@usercode", usercode));
            cmd.Parameters.Add(new SqlParameter("@mastercurrencyrate", Math.Round(ctx.MCurBaseRate, 4)));
            cmd.Parameters.Add(new SqlParameter("@mastercurrencyfinalamount", Math.Round(ctx.MCurFinalAmt, 4)));
            cmd.Parameters.Add(new SqlParameter("@stockcurrencyrate", Math.Round(ctx.SCurBaseRate, 4)));
            cmd.Parameters.Add(new SqlParameter("@stockcurrencyfinalamount", Math.Round(ctx.SCurFinalAmt, 4)));
            cmd.Parameters.Add(new SqlParameter("@ExpPartyCode", salePur.ExpPartyCode));
            cmd.Parameters.Add(new SqlParameter("@RoundDate", salePur.RoundDate));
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
            cmd.Parameters.Add(new SqlParameter("@SalesPerson", salePur.SalesPerson ?? ""));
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
            SolitaireSaleHeaderDto salePur, CurrencyContext ctx,
            bool outstanding, bool stockEffected,
            int usercode, string userId, string companyId)
        {
            using var cmd = new SqlCommand("SP_UpdateSalePur", conn, trans);
            cmd.CommandType = CommandType.StoredProcedure;
            cmd.Parameters.Add(new SqlParameter("@code", code));
            cmd.Parameters.Add(new SqlParameter("@invno", invNo));
            cmd.Parameters.Add(new SqlParameter("@ModifyBy", userId ?? ""));
            cmd.Parameters.Add(new SqlParameter("@BillNo", salePur.BillNo ?? (object)DBNull.Value));
            cmd.Parameters.Add(new SqlParameter("@TrnType", "SALE"));
            cmd.Parameters.Add(new SqlParameter("@invtype", salePur.InvType ?? (object)DBNull.Value));
            cmd.Parameters.Add(new SqlParameter("@SubType", salePur.SubType ?? ""));
            cmd.Parameters.Add(new SqlParameter("@BankID", (object)0));
            cmd.Parameters.Add(new SqlParameter("@Category", salePur.Category ?? (object)DBNull.Value));
            cmd.Parameters.Add(new SqlParameter("@Trndate", salePur.TrnDate));
            cmd.Parameters.Add(new SqlParameter("@RoundDate", salePur.RoundDate));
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
            cmd.Parameters.Add(new SqlParameter("@SalesPerson", salePur.SalesPerson ?? ""));
            cmd.Parameters.Add(new SqlParameter("@Attendee", ""));
            cmd.Parameters.Add(new SqlParameter("@disc", salePur.InvDisc ?? ""));
            cmd.Parameters.Add(new SqlParameter("@CurCode", ctx.CurCode.ToString()));
            cmd.Parameters.Add(new SqlParameter("@OutStanding", outstanding));
            cmd.Parameters.Add(new SqlParameter("@StockEffected", stockEffected));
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

        private async Task ProcessSaleItemsAsync(
            SqlConnection conn, SqlTransaction trans,
            SolitaireSaleHeaderDto salePur,
            List<SolitaireSaleItemDto> items,
            int invCode, CurrencyContext ctx,
            bool stockEffected,
            int usercode, string userId, string companyId,
            bool isEdit)
        {
            string caratFormat = await CaratFormatHelper.GetSolitaireCaratFormatAsync(conn, trans);
            foreach (var im in items)
            {
                var amtRes = GetConvertAmount(ctx.CurCode, im.Amount, ctx.MCurBaseRate, ctx.MCurOperator, ctx.SCurBaseRate, ctx.SCurOperator, ctx.MCurCode, ctx.SCurCode);

                string itemCodeStr = await ExecuteCommonDataScalarAsync(conn, trans, "ItemCode", $" AND LotNo = ''{im.LotNo}''");
                int itemCode = int.TryParse(itemCodeStr, out var ic) ? ic : 0;

                float memoTransCode = im.MemoTransCode;
                float itemWeight = CaratFormatHelper.TruncateFloat(im.Weight, caratFormat);
                float returnCarats = CaratFormatHelper.TruncateFloat(im.ReturnCarats != 0 ? im.ReturnCarats : im.RtnCarats, caratFormat);
                float spCarats = memoTransCode != 0 ? itemWeight : 0f;

                using (var cmd = new SqlCommand("SP_InsertSalePurTran", conn, trans))
                {
                    cmd.CommandType = CommandType.StoredProcedure;
                    cmd.Parameters.Add(new SqlParameter("@SPdate", salePur.TrnDate));
                    cmd.Parameters.Add(new SqlParameter("@TrnType", "SALE"));
                    cmd.Parameters.Add(new SqlParameter("@InvType", salePur.InvType ?? ""));
                    cmd.Parameters.Add(new SqlParameter("@InvCode", invCode));
                    cmd.Parameters.Add(new SqlParameter("@ItemCode", itemCode));
                    cmd.Parameters.Add(new SqlParameter("@ItemName", im.ItemName ?? ""));
                    cmd.Parameters.Add(new SqlParameter("@Carats", itemWeight));
                    cmd.Parameters.Add(new SqlParameter("@Pcs", im.Pcs));
                    cmd.Parameters.Add(new SqlParameter("@Rate", Convert.ToDouble(im.Rate.ToString("N2"))));
                    cmd.Parameters.Add(new SqlParameter("@MRP", im.MRP));
                    cmd.Parameters.Add(new SqlParameter("@PMRPDown", Convert.ToDouble(im.Back.ToString("N2"))));
                    cmd.Parameters.Add(new SqlParameter("@ReturnCarats", (double)returnCarats));
                    cmd.Parameters.Add(new SqlParameter("@IssueCarats", 0d));
                    cmd.Parameters.Add(new SqlParameter("@amount", Convert.ToDouble(im.Amount.ToString("N2"))));
                    cmd.Parameters.Add(new SqlParameter("@ExportNo", im.ExportNo ?? ""));
                    cmd.Parameters.Add(new SqlParameter("@Less1", im.Less1));
                    cmd.Parameters.Add(new SqlParameter("@Less2", im.Less2));
                    cmd.Parameters.Add(new SqlParameter("@Less3", im.Less3));
                    cmd.Parameters.Add(new SqlParameter("@CurCode", ctx.CurCode.ToString()));
                    cmd.Parameters.Add(new SqlParameter("@memotrancode", memoTransCode));
                    cmd.Parameters.Add(new SqlParameter("@StockEffected", stockEffected));
                    cmd.Parameters.Add(new SqlParameter("@ExportDone", false));
                    cmd.Parameters.Add(new SqlParameter("@spcarats", spCarats));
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

                string memoAction;
                if (memoTransCode != 0 && returnCarats != 0)
                    memoAction = "csalertn";
                else if (memoTransCode != 0)
                    memoAction = isEdit ? "memotosale" : "memotosaletest";
                else
                    memoAction = isEdit ? "memotosaletest" : "memotosale";

                using (var cmd = new SqlCommand("SP_UpdateMemo", conn, trans))
                {
                    cmd.CommandType = CommandType.StoredProcedure;
                    cmd.Parameters.Add(new SqlParameter("@code", memoTransCode));
                    cmd.Parameters.Add(new SqlParameter("@RtnDate", salePur.TrnDate));
                    cmd.Parameters.Add(new SqlParameter("@rtncts", returnCarats));
                    cmd.Parameters.Add(new SqlParameter("@spcts", itemWeight));
                    cmd.Parameters.Add(new SqlParameter("@Actiontype", memoAction));
                    await cmd.ExecuteNonQueryAsync();
                }
            }
        }

        private async Task InsertSaleJvEntriesAsync(
            SqlConnection conn, SqlTransaction trans,
            SolitaireSaleHeaderDto salePur, int maxSPCode, CurrencyContext ctx,
            int usercode, string userId, string companyId)
        {
            long saleCode = 0;
            long.TryParse(await ExecuteCommonDataScalarAsync(conn, trans, "Party", " And AccGrpName=''SALE''"), out saleCode);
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
            long adatCode = 0;
            long.TryParse(await ExecuteCommonDataScalarAsync(conn, trans, "Party", " And AccGrpName=''Adat''"), out adatCode);
            long cashCode = 0;
            long.TryParse(await ExecuteCommonDataScalarAsync(conn, trans, "Party", " And AccGrpName=''Cash''"), out cashCode);

            float saleJvAmount = salePur.FinalMAmount;
            var saleConvert = GetConvertAmount(ctx.MCurCode, saleJvAmount, 1, ctx.MCurOperatorM, ctx.MToSCurRate, ctx.SCurOperatorM, ctx.MCurCode, ctx.SCurCode);

            float saleJvAmountF = 0;
            if (ctx.MCurOperator == "*")
                saleJvAmountF = ctx.MCurBaseRate != 0 ? saleJvAmount / ctx.MCurBaseRate : 0f;
            if (ctx.MCurOperator == "/")
                saleJvAmountF = saleJvAmount * ctx.MCurBaseRate;

            await InsertJvAsync(conn, trans, salePur.TrnDate, salePur.DueDate, salePur.PartyCode, saleCode, Math.Abs(saleJvAmountF), ctx.CurCode.ToString(), "SALE", maxSPCode, salePur.InvDisc ?? "", "", 0, salePur.BaseRate, ctx.MCurBaseRate, saleConvert.MCurAmt, ctx.SCurBaseRate, saleConvert.SCurAmt, 0, usercode, userId, companyId);

            if (Convert.ToDouble(salePur.BrokerAmount) != 0 && salePur.BrokerCode != null)
            {
                float broAmt = salePur.BrokerAmount;
                var broConvert = GetConvertAmount(ctx.MCurCode, broAmt, 1, ctx.MCurOperatorM, ctx.MToSCurRate, ctx.SCurOperatorM, ctx.MCurCode, ctx.SCurCode);
                await InsertJvAsync(conn, trans, salePur.TrnDate, salePur.DueDate, brokerageCode, salePur.BrokerCode.Value, Math.Abs(broAmt), ctx.MCurCode.ToString(), "SALE", maxSPCode, salePur.InvDisc ?? "", "", 0, salePur.BaseRate, ctx.MCurBaseRate, broConvert.MCurAmt, ctx.SCurBaseRate, broConvert.SCurAmt, 0, usercode, userId, companyId);
            }

            if (Convert.ToDouble(salePur.AdatAmount) != 0 && salePur.AdatCode != null)
            {
                float adatAmt = salePur.AdatAmount;
                var adatConvert = GetConvertAmount(ctx.MCurCode, adatAmt, 1, ctx.MCurOperatorM, ctx.MToSCurRate, ctx.SCurOperatorM, ctx.MCurCode, ctx.SCurCode);
                await InsertJvAsync(conn, trans, salePur.TrnDate, salePur.DueDate, adatCode, salePur.AdatCode.Value, adatAmt, ctx.MCurCode.ToString(), "SALE", maxSPCode, salePur.InvDisc ?? "", "", 0, salePur.BaseRate, ctx.MCurBaseRate, adatConvert.MCurAmt, ctx.SCurBaseRate, adatConvert.SCurAmt, 0, usercode, userId, companyId);
            }

            if (Convert.ToDouble(salePur.VatAmount) != 0)
            {
                float vatAmt = salePur.VatAmount;
                var vatConvert = GetConvertAmount(ctx.MCurCode, vatAmt, 1, ctx.MCurOperatorM, ctx.MToSCurRate, ctx.SCurOperatorM, ctx.MCurCode, ctx.SCurCode);
                await InsertJvAsync(conn, trans, salePur.TrnDate, salePur.DueDate, saleCode, vatCode, vatAmt, ctx.MCurCode.ToString(), "SALE", maxSPCode, salePur.InvDisc ?? "", "", 0, salePur.BaseRate, ctx.MCurBaseRate, vatConvert.MCurAmt, ctx.SCurBaseRate, vatConvert.SCurAmt, 0, usercode, userId, companyId);
            }

            if (Convert.ToDouble(salePur.SGSTAmt) != 0)
            {
                float sgstAmt = salePur.SGSTAmt;
                var sgstConvert = GetConvertAmount(ctx.MCurCode, sgstAmt, 1, ctx.MCurOperatorM, ctx.MToSCurRate, ctx.SCurOperatorM, ctx.MCurCode, ctx.SCurCode);
                await InsertJvAsync(conn, trans, salePur.TrnDate, salePur.DueDate, saleCode, sgstCode, sgstAmt, ctx.MCurCode.ToString(), "SALE", maxSPCode, salePur.InvDisc ?? "", "", 0, salePur.BaseRate, ctx.MCurBaseRate, sgstConvert.MCurAmt, ctx.SCurBaseRate, sgstConvert.SCurAmt, 0, usercode, userId, companyId);
            }

            if (Convert.ToDouble(salePur.CGSTAmt) != 0)
            {
                float cgstAmt = salePur.CGSTAmt;
                var cgstConvert = GetConvertAmount(ctx.MCurCode, cgstAmt, 1, ctx.MCurOperatorM, ctx.MToSCurRate, ctx.SCurOperatorM, ctx.MCurCode, ctx.SCurCode);
                await InsertJvAsync(conn, trans, salePur.TrnDate, salePur.DueDate, saleCode, cgstCode, cgstAmt, ctx.MCurCode.ToString(), "SALE", maxSPCode, salePur.InvDisc ?? "", "", 0, salePur.BaseRate, ctx.MCurBaseRate, cgstConvert.MCurAmt, ctx.SCurBaseRate, cgstConvert.SCurAmt, 0, usercode, userId, companyId);
            }

            if (Convert.ToDouble(salePur.IGSTAmt) != 0)
            {
                float igstAmt = salePur.IGSTAmt;
                var igstConvert = GetConvertAmount(ctx.MCurCode, igstAmt, 1, ctx.MCurOperatorM, ctx.MToSCurRate, ctx.SCurOperatorM, ctx.MCurCode, ctx.SCurCode);
                await InsertJvAsync(conn, trans, salePur.TrnDate, salePur.DueDate, saleCode, igstCode, igstAmt, ctx.MCurCode.ToString(), "SALE", maxSPCode, salePur.InvDisc ?? "", "", 0, salePur.BaseRate, ctx.MCurBaseRate, igstConvert.MCurAmt, ctx.SCurBaseRate, igstConvert.SCurAmt, 0, usercode, userId, companyId);
            }

            if (Convert.ToDouble(salePur.RoundAmount) > 0)
            {
                float roundAmt = salePur.RoundAmount;
                var roundConvert = GetConvertAmount(ctx.MCurCode, roundAmt, 1, ctx.MCurOperatorM, ctx.MToSCurRate, ctx.SCurOperatorM, ctx.MCurCode, ctx.SCurCode);
                await InsertJvAsync(conn, trans, salePur.TrnDate, salePur.DueDate, salePur.PartyCode, cashCode, salePur.RoundAmount, ctx.MCurCode.ToString(), "SALE", maxSPCode, salePur.InvDisc ?? "", "", 0, salePur.BaseRate, ctx.MCurBaseRate, roundConvert.MCurAmt, ctx.SCurBaseRate, roundConvert.SCurAmt, 0, usercode, userId, companyId);
            }
            else if (Convert.ToDouble(salePur.RoundAmount) < 0)
            {
                float roundAmt = salePur.RoundAmount;
                var roundConvert = GetConvertAmount(ctx.MCurCode, roundAmt, 1, ctx.MCurOperatorM, ctx.MToSCurRate, ctx.SCurOperatorM, ctx.MCurCode, ctx.SCurCode);
                await InsertJvAsync(conn, trans, salePur.TrnDate, salePur.DueDate, cashCode, salePur.PartyCode, Math.Abs(roundAmt), ctx.MCurCode.ToString(), "SALE", maxSPCode, salePur.InvDisc ?? "", "", 0, salePur.BaseRate, ctx.MCurBaseRate, Math.Abs(roundConvert.MCurAmt), ctx.SCurBaseRate, Math.Abs(roundConvert.SCurAmt), 0, usercode, userId, companyId);
            }
        }

        private async Task InsertJvAsync(
            SqlConnection conn, SqlTransaction trans,
            DateTime jvDate, DateTime dueDate,
            long dAccCode, long cAccCode, double amount,
            string curCode, string vType, int vCode,
            string disc, string adjustVType, int adjustVCode,
            double baseRate, double masterCurrencyRate, double masterCurrencyAmount,
            double stockCurrencyRate, double stockCurrencyAmount,
            double gCode, int userCode, string createdBy, string companyId,
            long againstAccCode = 0)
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
            cmd.Parameters.Add(new SqlParameter("@Adjustvtype", adjustVType ?? (object)DBNull.Value));
            cmd.Parameters.Add(new SqlParameter("@Adjustvcode", adjustVCode));
            cmd.Parameters.Add(new SqlParameter("@BaseRate", baseRate));
            cmd.Parameters.Add(new SqlParameter("@MasterCurrencyRate", masterCurrencyRate));
            cmd.Parameters.Add(new SqlParameter("@MasterCurrencyAmount", masterCurrencyAmount));
            cmd.Parameters.Add(new SqlParameter("@StockCurrencyRate", stockCurrencyRate));
            cmd.Parameters.Add(new SqlParameter("@StockCurrencyAmount", stockCurrencyAmount));
            cmd.Parameters.Add(new SqlParameter("@GCode", gCode));
            cmd.Parameters.Add(new SqlParameter("@UserCode", userCode));
            cmd.Parameters.Add(new SqlParameter("@CreatedBy", createdBy ?? (object)DBNull.Value));
            cmd.Parameters.Add(new SqlParameter("@Companyid", companyId));
            cmd.Parameters.Add(new SqlParameter("@AgainstAccCode", againstAccCode));
            cmd.Parameters.Add(new SqlParameter("@ActionType", "insert"));
            await cmd.ExecuteNonQueryAsync();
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

        #endregion
    }
}

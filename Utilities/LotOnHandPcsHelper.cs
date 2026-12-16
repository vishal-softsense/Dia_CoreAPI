namespace Dia_CoreAPI.Utilities
{
    /// <summary>Shared SQL expression computing live non-negative on-hand Pcs for ViewItemClosingStockDateWise rows.</summary>
    public static class LotOnHandPcsHelper
    {
        public static string OnHandPcsExpr(string viewAlias = "v")
        {
            string raw =
                $"(CASE WHEN ISNULL({viewAlias}.Carats, 0) > 0 THEN ISNULL({viewAlias}.Pcs, 0) ELSE 0 END + " +
                "ISNULL((SELECT SUM(CASE " +
                "WHEN t.TrnType IN ('PUR','PPUR','CPUR','SaleRtn','PSaleRtn','CSaleRtn','SJEWRtn'," +
                "'MemoIn','PMemoIn','CMemoIn','MemoRtnP','MixMemoRtnP') " +
                "OR (t.TrnType IN ('SALE','PSALE','CSALE') AND ISNULL(t.MemoTranCode, 0) > 0) THEN ISNULL(t.Pcs, 0) " +
                "WHEN t.TrnType IN ('SALE','PSALE','CSALE','PurRtn','PPurRtn','CPurRtn','CPurrtn'," +
                "'MemoOut','PMemoOut','CMemoOut','MemoInRtnP','MixMemoInRtn','PartyHold') " +
                "OR (t.TrnType IN ('PUR','PPUR','CPUR') AND ISNULL(t.MemoTranCode, 0) > 0) THEN -ISNULL(t.Pcs, 0) " +
                "ELSE 0 END) FROM TabSalePurTran t " +
                "WHERE ISNULL(t.DeleteFlag, 0) <> 1 AND ISNULL(t.StockEffected, 1) = 1 " +
                $"AND t.ItemCode = {viewAlias}.ItemCode), 0) + " +
                "ISNULL((SELECT SUM(ISNULL(t.Pcs, 0)) FROM TabSalePurTran t " +
                "WHERE ISNULL(t.DeleteFlag, 0) <> 1 AND ISNULL(t.StockEffected, 1) = 1 " +
                $"AND t.TrnType = 'StkTrn' AND t.TItemCode = {viewAlias}.ItemCode), 0) - " +
                "ISNULL((SELECT SUM(ISNULL(t.Pcs, 0)) FROM TabSalePurTran t " +
                "WHERE ISNULL(t.DeleteFlag, 0) <> 1 AND ISNULL(t.StockEffected, 1) = 1 " +
                $"AND t.TrnType = 'StkTrn' AND t.FItemCode = {viewAlias}.ItemCode), 0))";

            return $"CONVERT(INT, ROUND(CASE WHEN {raw} > 0 THEN {raw} ELSE 0 END, 0))";
        }
    }
}

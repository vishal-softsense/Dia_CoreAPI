using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Dia_CoreAPI.DataAccess;

namespace Dia_CoreAPI.Utilities
{
    /// <summary>
    /// Enriches invoice list DTOs with returned amount and carats from TabSalePurTran
    /// for invoices whose SP status indicates a partial or full return, without modifying DB SPs.
    /// </summary>
    public static class InvoiceReturnSummaryHelper
    {
        private sealed class ReturnedSummaryRow
        {
            public long Code { get; set; }
            public double ReturnedAmount { get; set; }
            public double ReturnedCarats { get; set; }
        }

        public static async Task PopulateReturnedAmountsAsync<T>(
            ISqlDataAccess sqlDataAccess,
            string companyId,
            List<T> rows,
            Func<T, long> getCode,
            Func<T, string?> getStatus,
            Action<T, double, double> applyReturned,
            string[] origTrnTypes,
            string[] rtnTrnTypes)
        {
            if (rows == null || rows.Count == 0)
                return;

            var returnedCodes = rows
                .Where(r =>
                {
                    var code = getCode(r);
                    if (code <= 0) return false;
                    var status = getStatus(r) ?? string.Empty;
                    return status.Contains("RETURN", StringComparison.OrdinalIgnoreCase);
                })
                .Select(getCode)
                .Distinct()
                .ToList();

            if (returnedCodes.Count == 0)
                return;

            string FormatSqlStringList(string[] values) =>
                string.Join(",", values.Select(v => $"'{v.Replace("'", "''")}'"));

            string origIn = FormatSqlStringList(origTrnTypes);
            string rtnIn = FormatSqlStringList(rtnTrnTypes);

            // Process in chunks of 500 to keep SQL IN clause compact
            const int chunkSize = 500;
            var summaryMap = new Dictionary<long, ReturnedSummaryRow>();

            for (int i = 0; i < returnedCodes.Count; i += chunkSize)
            {
                var chunk = returnedCodes.Skip(i).Take(chunkSize);
                string codeIn = string.Join(",", chunk.Select(c => c.ToString(CultureInfo.InvariantCulture)));
                string sql = $@"
                    SELECT
                        CAST(orig.InvCode AS bigint) AS Code,
                        CAST(ISNULL(SUM(rtn.MasterCurrencyAmount), 0) AS float) AS ReturnedAmount,
                        CAST(ISNULL(SUM(rtn.Carats), 0) AS float) AS ReturnedCarats
                    FROM TabSalePurTran orig
                    INNER JOIN TabSalePurTran rtn
                        ON rtn.MemoTranCode = orig.Code
                        AND rtn.TrnType IN ({rtnIn})
                        AND ISNULL(rtn.DeleteFlag, 0) <> 1
                    INNER JOIN TabSalePur rtnHdr
                        ON rtnHdr.Code = rtn.InvCode
                        AND ISNULL(rtnHdr.DeleteFlag, 0) <> 1
                    WHERE orig.TrnType IN ({origIn})
                      AND ISNULL(orig.DeleteFlag, 0) <> 1
                      AND orig.InvCode IN ({codeIn})
                    GROUP BY orig.InvCode";

                var fetched = await sqlDataAccess.SelectRawSql<ReturnedSummaryRow>(sql, companyId);
                foreach (var item in fetched)
                    summaryMap[item.Code] = item;
            }

            foreach (var row in rows)
            {
                if (summaryMap.TryGetValue(getCode(row), out var info))
                    applyReturned(row, info.ReturnedAmount, info.ReturnedCarats);
            }
        }

        /// <summary>
        /// List SPs use a flat `<= 5` check in Master Currency, which equals only ~$0.15 in THB (rate ~33)
        /// while Outstanding uses `RemainAmount + ExDiff > 1` in Stock Currency (USD).
        /// Marks PARTIALPAID / PARTIALPAID_PARTIALRETURN rows as PAID when remaining <= 1 Stock Currency unit.
        /// </summary>
        public static void NormalizeSmallBalancePaidStatus<T>(
            List<T> rows,
            Func<T, string?> getStatus,
            Func<T, double> getMasterAmount,
            Func<T, double> getStockAmount,
            Func<T, double> getPaidAmount,
            Func<T, double> getReturnedAmount,
            Action<T, string, string, string> applyPaidStatus)
        {
            if (rows == null || rows.Count == 0)
                return;

            foreach (var row in rows)
            {
                string status = (getStatus(row) ?? string.Empty).Trim().ToUpperInvariant();
                if (status != "PARTIALPAID" && status != "PARTIALPAID_PARTIALRETURN")
                    continue;

                double masterAmt = getMasterAmount(row);
                double paidAmt = getPaidAmount(row);
                if (masterAmt <= 0 || paidAmt <= 5)
                    continue;

                double returnedAmt = Math.Max(0, getReturnedAmount(row));
                double netPayableMaster = Math.Max(0, masterAmt - returnedAmt);
                double remMaster = netPayableMaster - paidAmt;
                if (remMaster <= 0)
                    continue;

                double stockAmt = getStockAmount(row);
                double masterPerStock = (stockAmt > 0 && masterAmt > 0) ? (masterAmt / stockAmt) : 1.0;
                double effectiveTolerance = Math.Max(5.0, masterPerStock * 1.0);

                if (remMaster <= effectiveTolerance)
                {
                    if (status == "PARTIALPAID_PARTIALRETURN")
                        applyPaidStatus(row, "PAID_PARTIALRETURN", "PAID & PARTIAL RETURN", "100");
                    else
                        applyPaidStatus(row, "PAID", "PAID", "100");
                }
            }
        }
    }
}

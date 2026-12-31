using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Dia_CoreAPI.DTOs.Solitaires.Solitaires_Reports;
using Dia_CoreAPI.Repositories.Interfaces.Solitaires.Solitaires_Reports;
using Dia_CoreAPI.Services.Interfaces.Solitaires.Solitaires_Reports;

namespace Dia_CoreAPI.Services.Classes.Solitaires.Solitaires_Reports
{
    public class SolitaireStockHistoryReportService : ISolitaireStockHistoryReportService
    {
        private readonly ISolitaireStockHistoryReportRepository _repo;

        public SolitaireStockHistoryReportService(ISolitaireStockHistoryReportRepository repo)
        {
            _repo = repo;
        }

        public async Task<IEnumerable<SolitaireStockHistoryReportResponseDTO>> GetStockHistoryReportAsync(
            SolitaireStockHistoryReportDto filter,
            string companyId)
        {
            var spRows = await _repo.GetStockHistoryReportAsync(filter, companyId);

            return spRows.Select(row => new SolitaireStockHistoryReportResponseDTO
            {
                TrnDate = row.Trndate.HasValue ? row.Trndate.Value.ToString("dd-MM-yyyy") : null,
                Trntype = row.Trntype,
                Perticulors = row.RelatedRemark,
                LotNo = row.Lotnosearch,

                InCts = row.InCts,
                InRate = row.InRate,
                InAmount = row.InAmount,

                OutCts = row.OutCts,
                OutRate = row.OutRate,
                OutAmount = row.OutAmount,

                BalCts = row.BalCts,
                BalRate = row.BalRate,
                BalAmount = row.BalAmount,

                invcode = row.Invcode,
                InvNo = string.Equals(row.Trntype, "OpStk", StringComparison.OrdinalIgnoreCase)
                    ? string.Empty
                    : (Convert.ToString(row.DocNo, CultureInfo.InvariantCulture)?.Trim() is { Length: > 0 } doc && doc != "-"
                        ? doc
                        : string.Empty),
                ItemCode = row.Itemcode
            }).ToList();
        }
    }
}

using Dia_CoreAPI.DTOs.Parcel.Parcel_Reports;
using System.Globalization;

namespace Dia_CoreAPI.Utilities
{
    public static class ParcelStockFilterHelper
    {
        public static string BuildWhere(ParcelStockSearchReportFilterDto? filter)
        {
            if (filter == null)
                return string.Empty;

            string where = string.Empty;

            // --- Show ---
            if (!string.IsNullOrEmpty(filter.Show) && filter.Show != "All")
            {
                if (filter.Show == "Sold")
                    where += " And (CurStatus = 'Sold' or Round((CONVERT(decimal(9,3),TotCarats + MemoIn)),3,1) = 0) ";
                else if (filter.Show == "Unsold")
                    where += " And (totcarats + memoIn > 0.05 OR OnHandCarats > 0.05) ";
            }

            // --- Hold / Unhold ---
            if (!string.IsNullOrEmpty(filter.HoldUnHold) && filter.HoldUnHold != "All")
            {
                if (filter.HoldUnHold == "Hold")
                    where += " And NotShow = 1 ";
                else if (filter.HoldUnHold == "Unhold")
                    where += " And NotShow = 0 ";
            }

            // --- Stone Types ---
            if (!string.IsNullOrEmpty(filter.StoneTypes) && filter.StoneTypes != "All")
            {
                if (filter.StoneTypes == "Single")
                    where += " And singlepcs = 1 ";
                else if (filter.StoneTypes == "Parcel")
                    where += " And singlepcs = 0 ";
            }

            // --- Status ---
            if (!string.IsNullOrEmpty(filter.Status) && filter.Status != "All")
            {
                switch (filter.Status)
                {
                    case "OnHand":
                        where += " And onhand>0.01 And CurStatus in ('S') "; break;
                    case "OnMemo":
                        where += " And CurStatus in ('M','I','L','PS') "; break;
                    case "OnHand + OnMemo":
                        where += " And (CurStatus in ('M','I','L','PS') OR ISNULL(MemoOut, 0) > 0) "; break;
                    case "OnHand&Int.Memo":
                        where += " And CurStatus in ('S','I') "; break;
                    case "OnHand + Memo In":
                        where += " And CurStatus in ('S','MI') "; break;
                    case "OnHand + Party Hold":
                        where += " And onhand>0.01 And CurStatus in ('S','PH') "; break;
                    case "Memo In":
                        where += " And CurStatus in ('MI') "; break;
                    case "Party Hold":
                        where += " And CurStatus in ('PH') "; break;
                    case "All - Party Hold":
                        where += " And CurStatus not in ('PH') "; break;
                }
            }

            if (filter.HideTempMixingLot)
                where += " And LotNo <> 'TempMixingLot' ";

            // --- List / Multi-select filters ---
            AddInClause(ref where, "ShapeGroupId", filter.ShapeGroup);
            AddInClause(ref where, "Shp", filter.Shape);
            AddInClause(ref where, "ColorGroupId", filter.ColorGroup);
            AddInClause(ref where, "Col", filter.Color);
            AddInClause(ref where, "Size", filter.Size);
            AddInClause(ref where, "Cla", filter.Clarity);
            AddInClause(ref where, "Prop", filter.Proportion);
            AddInClause(ref where, "Pol", filter.Polish);
            AddInClause(ref where, "Sym", filter.Symmetry);
            AddInClause(ref where, "Cert", filter.LAB);
            AddInClause(ref where, "RoughId", MergeNonEmpty(filter.Rough, filter.Pair));
            AddInClause(ref where, "HA", filter.HA);
            AddInClause(ref where, "City", filter.Location);

            // Fluorescence (special: null check)
            if (filter.Fluorescence != null && filter.Fluorescence.Count > 0)
            {
                if (filter.Fluorescence.Contains("IS_NULL"))
                    where += " And FL IS NULL ";
                else
                {
                    string flVal = BuildInClauseString(filter.Fluorescence);
                    if (!string.IsNullOrEmpty(flVal))
                        where += " And FL In (" + flVal + ")";
                }
            }

            AddInClause(ref where, "[Ml.]", filter.Milky);
            AddInClause(ref where, "[LS.]", filter.Luster);
            AddInClause(ref where, "[Nts.]", filter.Natts);
            AddInClause(ref where, "Shade", filter.Shade);
            AddInClause(ref where, "FLColor", filter.FlColor);
            AddInClause(ref where, "ItemgroupId", filter.ItemGroup);
            AddInClause(ref where, "BoxName", filter.BoxNm);
            AddInClause(ref where, "BoxName", filter.BoxName);
            AddInClause(ref where, "City", filter.City);
            AddInClause(ref where, "State", filter.State);
            AddInClause(ref where, "Country", filter.Country);
            AddInClause(ref where, "Category", filter.Category);
            AddInClause(ref where, "Instruction", filter.Instruction);
            AddInClause(ref where, "ProductType", filter.ProductType);

            // --- Numeric range filters ---
            if (filter.CtsFrm != 0 && filter.CtsTo != 0)
                where += $" And Round((CONVERT(decimal(9,3),TotCarats + MemoIn)),3,1) between {FormatNum(filter.CtsFrm)} And {FormatNum(filter.CtsTo)}";

            if (filter.BackFrm != 0 && filter.BackTo != 0)
                where += $" And (Back between {FormatNum(filter.BackFrm)} And {FormatNum(filter.BackTo)})";

            if (filter.PriceFrm != 0 && filter.PriceTo != 0)
                where += $" And (Rate between {FormatNum(filter.PriceFrm)} And {FormatNum(filter.PriceTo)})";

            if (filter.LotFrm != 0 && filter.LotTo != 0)
                where += $" And (ItemSrno between {filter.LotFrm.ToString(CultureInfo.InvariantCulture)} And {filter.LotTo.ToString(CultureInfo.InvariantCulture)})";

            if (filter.TDepthFrm != 0 && filter.TDepthTo != 0)
                where += $" And (TDep between {FormatNum(filter.TDepthFrm)} And {FormatNum(filter.TDepthTo)})";

            if (filter.TablePerFrm != 0 && filter.TablePerTo != 0)
                where += $" And ([Tab%] between {FormatNum(filter.TablePerFrm)} And {FormatNum(filter.TablePerTo)})";

            if (filter.CAFrm != 0 && filter.CATo != 0)
                where += $" And (CA between {FormatNum(filter.CAFrm)} And {FormatNum(filter.CATo)})";

            if (filter.CHFrm != 0 && filter.CHTo != 0)
                where += $" And (CH between {FormatNum(filter.CHFrm)} And {FormatNum(filter.CHTo)})";

            if (filter.PHFrm != 0 && filter.PHTo != 0)
                where += $" And (PH between {FormatNum(filter.PHFrm)} And {FormatNum(filter.PHTo)})";

            if (filter.PAFrm != 0 && filter.PATo != 0)
                where += $" And (PA between {filter.PAFrm.ToString(CultureInfo.InvariantCulture)} And {filter.PATo.ToString(CultureInfo.InvariantCulture)})";

            // --- Date range filters (only when checkbox is true AND dates are valid) ---
            if (filter.PurchaseChkBox && TryNormalizeDate(filter.FrmPurchaseDate, out var frmPur) && TryNormalizeDate(filter.ToPurchaseDate, out var toPur))
                where += $" And (convert(date,PDate,111) Between '{frmPur}' And '{toPur}') ";

            if (filter.ReviseCheckBox && TryNormalizeDate(filter.FrmReviseDate, out var frmRev) && TryNormalizeDate(filter.ToReviseDate, out var toRev))
                where += $" And (convert(date,RDate,111) Between '{frmRev}' And '{toRev}') ";

            if (filter.NewArrivalChkBox && TryNormalizeDate(filter.FrmNewArrivalDate, out var frmNew) && TryNormalizeDate(filter.ToNewArrivalDate, out var toNew))
                where += $" And (convert(date,NewDate,111) Between '{frmNew}' And '{toNew}') ";

            if (filter.WebRevisedChkBox && TryNormalizeDate(filter.FrmWebRevisedDate, out var frmWeb) && TryNormalizeDate(filter.ToWebRevisedDate, out var toWeb))
                where += $" And (convert(date,WebRDate,111) Between '{frmWeb}' And '{toWeb}') ";

            if (filter.UnholdDateChkBox && TryNormalizeDate(filter.FrmUnholdDate, out var frmUnhold) && TryNormalizeDate(filter.ToUnholdDate, out var toUnhold))
                where += $" And (convert(date,UnholdDate,111) Between '{frmUnhold}' And '{toUnhold}') ";

            if (filter.LabDateChkBox && TryNormalizeDate(filter.FrmLabDate, out var frmLab) && TryNormalizeDate(filter.ToLabDate, out var toLab))
                where += $" And (convert(date,GRecDate,111) Between '{frmLab}' And '{toLab}') ";

            // --- LotNo / CertNo / SrNo / KapanNo / PacketNo text filter ---
            if (!string.IsNullOrWhiteSpace(filter.LotNo))
            {
                string lotNoClean = filter.LotNo.Replace("\r\n", ",").Replace("\n", ",").Trim();
                var items = lotNoClean
                    .Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(i => i.Trim())
                    .Where(i => !string.IsNullOrEmpty(i))
                    .ToList();

                if (items.Count > 0)
                {
                    string inList = string.Join("','", items.Select(i => i.Replace("'", "''")));

                    switch (filter.Filters)
                    {
                        case "LotNo":
                            where += $" AND (LotNo IN ('{inList}'))"; break;
                        case "LotNo Not":
                        case "LotNoNot":
                            where += $" AND (LotNo NOT IN ('{inList}'))"; break;
                        case "LotNo Like":
                        case "LotNoLike":
                            where += $" AND (LotNo Like ('{inList}%'))"; break;
                        case "CertNo":
                            where += $" AND ([C.No.] IN ('{inList}'))"; break;
                        case "CertNo Not":
                        case "CertNoNot":
                            where += $" AND ([C.No.] NOT IN ('{inList}'))"; break;
                        case "SrNo":
                            where += $" AND (ItemSrNo IN ('{inList}'))"; break;
                        case "SrNo Not":
                        case "SrNoNot":
                            where += $" AND (ItemSrNo NOT IN ('{inList}'))"; break;
                        case "KapanNo":
                            where += $" AND (Kapan IN ('{inList}'))"; break;
                        case "KapanNo Not":
                        case "KapanNoNot":
                            where += $" AND (Kapan NOT IN ('{inList}'))"; break;
                        case "PacketNo":
                            where += $" AND (Packet IN ('{inList}'))"; break;
                        case "PacketNo Not":
                        case "PacketNoNot":
                            where += $" AND (Packet NOT IN ('{inList}'))"; break;
                    }
                }
            }

            return where;
        }

        private static List<string>? MergeNonEmpty(List<string>? first, List<string>? second)
        {
            if ((first == null || first.Count == 0) && (second == null || second.Count == 0))
                return null;

            var merged = new List<string>();
            if (first != null) merged.AddRange(first.Where(x => !string.IsNullOrWhiteSpace(x)));
            if (second != null) merged.AddRange(second.Where(x => !string.IsNullOrWhiteSpace(x)));
            return merged.Distinct().ToList();
        }

        private static void AddInClause(ref string where, string columnName, List<string>? list)
        {
            if (list == null || list.Count == 0) return;
            string inClause = BuildInClauseString(list);
            if (!string.IsNullOrEmpty(inClause))
                where += $" And {columnName} In ({inClause})";
        }

        private static string BuildInClauseString(List<string> list)
        {
            var escaped = list
                .Where(el => !string.IsNullOrWhiteSpace(el))
                .Select(el => $"'{el.Trim().Replace("'", "''")}'");
            return string.Join(",", escaped);
        }

        private static string FormatNum(float value) => value.ToString(CultureInfo.InvariantCulture);

        private static bool TryNormalizeDate(string? value, out string normalized)
        {
            if (!string.IsNullOrWhiteSpace(value) && DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            {
                normalized = parsed.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                return true;
            }
            if (!string.IsNullOrWhiteSpace(value) && DateTime.TryParse(value, out var fallbackParsed))
            {
                normalized = fallbackParsed.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                return true;
            }
            normalized = string.Empty;
            return false;
        }
    }
}

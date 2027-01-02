using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Dia_CoreAPI.DTOs.Parcel.Parcel_Transaction;
using Dia_CoreAPI.DTOs.Solitaires.Solitaires_Transaction;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Dia_CoreAPI.Services.Classes
{
    public partial class DocumentEmailService
    {
        private const string FallbackMemoInformation =
            "The goods described and valued as below are delivered to you for examination and inspection only and remain our property and shall be returned to us on demand and in any event, such merchandise, until returned to us and actually received by us, is at your risk from all hazards, no right or power is given to you to sell, pledge, hypothetical or otherwise dispose of this merchandise regardless of prior transactions. A sale of this merchandise can only be effected and title will pass only if as and when we the said owners shall agree to such sale in writing and shall have billed you for the merchandise. All money received by you on the sale of the merchandise shall be held in trust for us until the full amount invoiced has been paid to us. The undersigned personally guarantee the below obligations on behalf of the company.";

        private const string FallbackMemoConditions =
            "The diamonds invoiced herein are purchased from legitimate sources, not involved in funding conflict & in compliance with the United Nations resolutions. The seller hereby agrees the assurances are based on personal knowledge and /or written assurances given by the supplier of these diamonds";

        private const string SoftSenseWebsiteUrl = "https://softsense.in/";

        private static void RenderFooterText(IContainer container, string? footerText, float fontSize, string? fontColor = null)
        {
            container.Text(t =>
            {
                t.DefaultTextStyle(s =>
                {
                    var styled = s.FontSize(fontSize);
                    return string.IsNullOrEmpty(fontColor) ? styled : styled.FontColor(fontColor);
                });

                var parts = Regex.Split(footerText ?? string.Empty, "(SoftOnCloud)", RegexOptions.IgnoreCase);
                foreach (var part in parts)
                {
                    if (string.IsNullOrEmpty(part)) continue;
                    if (part.Equals("SoftOnCloud", StringComparison.OrdinalIgnoreCase))
                        t.Hyperlink(part, SoftSenseWebsiteUrl);
                    else
                        t.Span(part);
                }
            });
        }

        private static string CollapseKey(string? value) =>
            Regex.Replace((value ?? string.Empty).Trim(), @"[\s_]+", "").ToLowerInvariant();

        private static string FormatDateSlash(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            if (DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt)
                || DateTime.TryParse(raw, out dt))
                return dt.ToString("MM/dd/yyyy", CultureInfo.InvariantCulture);
            return raw.Trim();
        }

        private static string FormatDateLong(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            if (DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt)
                || DateTime.TryParse(raw, out dt))
                return dt.ToString("d-MMMM-yyyy", CultureInfo.InvariantCulture);
            return raw.Trim();
        }

        private static string FormatDateMmm(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            if (DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt)
                || DateTime.TryParse(raw, out dt))
                return dt.ToString("d-MMM-yyyy", CultureInfo.InvariantCulture);
            return raw.Trim();
        }

        private static string FormatMoney(double value, int decimals) =>
            value.ToString($"N{Math.Clamp(decimals, 0, 4)}", CultureInfo.InvariantCulture);

        private static List<List<T>> PaginateFixed<T>(List<T> items, int pageSize)
        {
            var pages = new List<List<T>>();
            if (items.Count == 0)
            {
                pages.Add(new List<T>());
                return pages;
            }
            for (int i = 0; i < items.Count; i += pageSize)
                pages.Add(items.GetRange(i, Math.Min(pageSize, items.Count - i)));
            return pages;
        }

        private static bool IsJewelleryPdfItem(string? stockType, double? grossWeight, double? totalDiamondCarat)
        {
            if (!string.IsNullOrWhiteSpace(stockType))
            {
                var st = stockType.Trim();
                return st.Equals("Jewellery", StringComparison.OrdinalIgnoreCase)
                    || st.Equals("Jewelry", StringComparison.OrdinalIgnoreCase)
                    || st.Equals("Jew", StringComparison.OrdinalIgnoreCase);
            }
            return (grossWeight.HasValue && grossWeight.Value > 0)
                || (totalDiamondCarat.HasValue && totalDiamondCarat.Value > 0);
        }

        // =========================================================================
        // MIX MEMO OUT — resolves DEFAULT MIX MEMO PRINT FORMAT (registry.js rules)
        // =========================================================================
        private static byte[] BuildMixMemoPdf(MixMemoOutPrintViewDto data, CompanyEmailSettings company, byte[]? logoBytes)
        {
            var items = data.Items ?? new List<MixMemoOutPrintItemDto>();
            // Jewellery Memo Out -> MVC JEWELLERY MEMORANDUM PDF (Diamond-only memos untouched below)
            if (items.Count > 0 && items.Any(i => IsJewelleryPdfItem(i.StockType, i.GrossWeight, i.TotalDiamondCarat)))
                return BuildJewelleryMixMemoPdf(data, items, company, logoBytes);

            var rawFmt = !string.IsNullOrWhiteSpace(company.MixMemoPrintFormat)
                ? company.MixMemoPrintFormat
                : (!string.IsNullOrWhiteSpace(company.ParcelMemoPrintFormat) ? company.ParcelMemoPrintFormat : "MixMemoUSA");

            var key = CollapseKey(rawFmt);

            // Match registry.js:
            // - "Mix Memo Dubai Single Fomat" -> Dual copy with Size column + Pcs/Carats/AvgRate/Amount TOTAL row
            // - "MixMemoDual" -> Dual copy
            // - "MixMemoUSA" with < 11 items -> Dual copy (OFFICE COPY + CUSTOMER COPY on one Letter page)
            // - "MixMemoUSA_Stella" or "MixMemoUSA" with >= 11 items -> Full-page GENERAL MEMO
            bool useSizeDual = key == "mixmemodubaisinglefomat" || key == "mixmemodubaisingleformat";
            bool useDual = useSizeDual || key.Contains("dual") || (key == "mixmemousa" && items.Count < 11);

            return useDual
                ? BuildMixMemoDualPdf(data, items, company, logoBytes, includeSizeColumn: useSizeDual)
                : BuildMixMemoUsaPdf(data, items, company, logoBytes);
        }

        /// <summary>Matches React MixMemoDualFormat.js — OFFICE COPY + CUSTOMER COPY on one Letter page (10 rows/page).</summary>
        private static byte[] BuildMixMemoDualPdf(
            MixMemoOutPrintViewDto data,
            List<MixMemoOutPrintItemDto> items,
            CompanyEmailSettings company,
            byte[]? logoBytes,
            bool includeSizeColumn = false)
        {
            const int pageSize = 10;
            var pages = PaginateFixed(items, pageSize);
            int dec = company.AmountDecimals;

            int totalPcs = items.Sum(i => i.Qty);
            double totalWeight = items.Sum(i => i.Weight);
            double itemsAmountSum = items.Sum(i => i.Amount > 0 ? i.Amount : i.MasterCurrencyAmount);
            double totalAmount = data.SubTotal != 0 ? data.SubTotal : itemsAmountSum;
            double avgRate = totalWeight > 0 ? totalAmount / totalWeight : 0;
            double plusMinus = data.PlusMinusAmount;
            double finalAmount = totalAmount + plusMinus;
            string curSym = string.IsNullOrWhiteSpace(data.CurrencySymbol)
                ? (string.Equals(data.Currency?.Trim(), "USD", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(data.Currency) ? "$" : data.Currency!.Trim())
                : data.CurrencySymbol!.Trim();
            string dateStr = FormatDateLong(data.TrnDate);
            string footerText = string.IsNullOrWhiteSpace(company.CompanyFooter) ? "Powered by SoftOnCloud" : company.CompanyFooter;

            void RenderCopy(ColumnDescriptor parent, string copyTitle, List<MixMemoOutPrintItemDto> pageItems, int pageIdx, bool isLastPage, bool isOffice)
            {
                int srNo = pageIdx * pageSize;

                parent.Item().PaddingBottom(isOffice ? 14 : 0).Column(copy =>
                {
                    // Header: Logo | Company Info | Copy Title + Date/Memo# table
                    copy.Item().Row(row =>
                    {
                        if (logoBytes != null && logoBytes.Length > 0)
                            row.ConstantItem(64).PaddingRight(6).AlignTop().Image(logoBytes).FitArea();

                        row.RelativeItem(5).Column(c =>
                        {
                            if (!string.IsNullOrWhiteSpace(company.CompanyName))
                                c.Item().Text(company.CompanyName).Bold().FontSize(10.5f);
                            if (!string.IsNullOrWhiteSpace(company.CompanyAddress))
                                c.Item().Text(company.CompanyAddress).FontSize(7.8f);
                            if (!string.IsNullOrWhiteSpace(company.CompanyAddress1))
                                c.Item().Text(company.CompanyAddress1).FontSize(7.8f);
                            if (!string.IsNullOrWhiteSpace(company.CompanyAddress2))
                                c.Item().Text(company.CompanyAddress2).FontSize(7.8f);
                            if (!string.IsNullOrWhiteSpace(company.CompanyPhone))
                                c.Item().Text(company.CompanyPhone).FontSize(7.8f);
                            if (!string.IsNullOrWhiteSpace(company.CompanyEmail))
                                c.Item().Text(company.CompanyEmail).FontSize(7.8f);
                        });

                        row.RelativeItem(4).AlignRight().Column(c =>
                        {
                            c.Item().AlignRight().Text(copyTitle).Bold().FontSize(14);
                            c.Item().PaddingTop(2).Table(t =>
                            {
                                t.ColumnsDefinition(cols => { cols.RelativeColumn(); cols.RelativeColumn(); });
                                t.Cell().Background("#CCCCCC").Border(0.6f).BorderColor("#A2A1A1").Padding(2).AlignCenter().Text("Date").Bold().FontSize(7.5f);
                                t.Cell().Background("#CCCCCC").Border(0.6f).BorderColor("#A2A1A1").Padding(2).AlignCenter().Text("Memo #").Bold().FontSize(7.5f);
                                t.Cell().Border(0.6f).BorderColor("#A2A1A1").Padding(2).AlignCenter().Text(string.IsNullOrWhiteSpace(dateStr) ? "-" : dateStr).FontSize(8f);
                                t.Cell().Border(0.6f).BorderColor("#A2A1A1").Padding(2).AlignCenter().Text(data.InvNo ?? "-").FontSize(8f);
                            });
                        });
                    });

                    // Memo To + Ship Via / Tracking No
                    copy.Item().PaddingTop(3).Row(row =>
                    {
                        row.RelativeItem(5).Border(0.6f).BorderColor("#A2A1A1").Column(c =>
                        {
                            c.Item().Background("#C0C0C0").BorderBottom(0.6f).BorderColor("#A2A1A1").Padding(2).AlignCenter().Text("Memo To").Bold().FontSize(8f);
                            c.Item().PaddingHorizontal(5).PaddingVertical(3).Column(p =>
                            {
                                p.Item().Text(data.PartyName ?? "-").Bold().FontSize(8.5f);
                                if (!string.IsNullOrWhiteSpace(data.AddressLine1)) p.Item().Text(data.AddressLine1).FontSize(7.5f);
                                if (!string.IsNullOrWhiteSpace(data.AddressLine2)) p.Item().Text(data.AddressLine2).FontSize(7.5f);
                                if (!string.IsNullOrWhiteSpace(data.AddressLine3)) p.Item().Text(data.AddressLine3).FontSize(7.5f);
                            });
                        });

                        row.ConstantItem(14);

                        row.RelativeItem(4).AlignTop().Table(t =>
                        {
                            t.ColumnsDefinition(cols => { cols.RelativeColumn(); cols.RelativeColumn(); });
                            t.Cell().Background("#CCCCCC").Border(0.6f).BorderColor("#A2A1A1").Padding(2).AlignCenter().Text("Ship Via").Bold().FontSize(7.5f);
                            t.Cell().Background("#CCCCCC").Border(0.6f).BorderColor("#A2A1A1").Padding(2).AlignCenter().Text("Tracking No").Bold().FontSize(7.5f);
                            t.Cell().Border(0.6f).BorderColor("#A2A1A1").Padding(2).MinHeight(14).AlignCenter().Text(data.ShipVia ?? "").FontSize(8f);
                            t.Cell().Border(0.6f).BorderColor("#A2A1A1").Padding(2).MinHeight(14).AlignCenter().Text(data.Tracking ?? "").FontSize(8f);
                        });
                    });

                    // Items table matching MixMemoDualFormat.js (8 columns standard, 9 columns when includeSizeColumn=true)
                    copy.Item().PaddingTop(3).Table(table =>
                    {
                        table.ColumnsDefinition(cols =>
                        {
                            if (includeSizeColumn)
                            {
                                cols.RelativeColumn(5);   // Sr No
                                cols.RelativeColumn(23);  // DESCRIPTION
                                cols.RelativeColumn(11);  // SIZE
                                cols.RelativeColumn(6);   // Pcs
                                cols.RelativeColumn(9);   // Carats
                                cols.RelativeColumn(10);  // Rate
                                cols.RelativeColumn(9);   // Return
                                cols.RelativeColumn(9);   // Kept
                                cols.RelativeColumn(18);  // Amount
                            }
                            else
                            {
                                cols.RelativeColumn(5);   // Sr No
                                cols.RelativeColumn(25);  // DESCRIPTION
                                cols.RelativeColumn(7);   // Pcs
                                cols.RelativeColumn(12);  // Carat / Qty.
                                cols.RelativeColumn(11);  // Price / Carat
                                cols.RelativeColumn(10);  // Return Cts
                                cols.RelativeColumn(10);  // Kept Cts
                                cols.RelativeColumn(20);  // Amount
                            }
                        });

                        IContainer Th(IContainer c) => c.Background("#C0C0C0").Border(0.6f).BorderColor("#A2A1A1").Padding(2).AlignCenter().AlignMiddle();
                        IContainer Td(IContainer c) => c.Border(0.5f).BorderColor("#A2A1A1").PaddingHorizontal(3).PaddingVertical(1.5f).MinHeight(12).AlignMiddle();
                        IContainer EmptyTd(IContainer c) => c.PaddingHorizontal(3).PaddingVertical(1.5f).MinHeight(12);

                        table.Header(h =>
                        {
                            h.Cell().Element(Th).Text("Sr No").Bold().FontSize(7.2f);
                            h.Cell().Element(Th).Text("DESCRIPTION").Bold().FontSize(7.2f);
                            if (includeSizeColumn)
                                h.Cell().Element(Th).Text("SIZE").Bold().FontSize(7.2f);
                            h.Cell().Element(Th).Text("Pcs").Bold().FontSize(7.2f);
                            h.Cell().Element(Th).Text(includeSizeColumn ? "Carats" : "Carat / Qty.").Bold().FontSize(7.2f);
                            h.Cell().Element(Th).Text(includeSizeColumn ? "Rate" : "Price / Carat").Bold().FontSize(7.2f);
                            h.Cell().Element(Th).Text(includeSizeColumn ? "Return" : "Return Cts").Bold().FontSize(7.2f);
                            h.Cell().Element(Th).Text(includeSizeColumn ? "Kept" : "Kept Cts").Bold().FontSize(7.2f);
                            h.Cell().Element(Th).Text(includeSizeColumn ? $"Amount ({curSym})" : "Amount").Bold().FontSize(7.2f);
                        });

                        foreach (var item in pageItems)
                        {
                            srNo++;
                            var desc = !string.IsNullOrWhiteSpace(item.Description) ? item.Description : (item.StockNo ?? "");
                            var amt = item.Amount > 0 ? item.Amount : item.MasterCurrencyAmount;
                            var rate = item.PricePerCarat > 0 ? item.PricePerCarat : item.Rate;
                            double kept = item.ReturnCarats > 0
                                ? Math.Max(0, item.Weight - item.ReturnCarats)
                                : item.SpCarats;
                            bool showKept = item.ReturnCarats > 0 || kept > 0;

                            table.Cell().Element(Td).AlignCenter().Text(srNo.ToString(CultureInfo.InvariantCulture)).FontSize(7.5f);
                            table.Cell().Element(Td).AlignCenter().Text(desc).FontSize(7.5f);
                            if (includeSizeColumn)
                                table.Cell().Element(Td).AlignCenter().Text(Dia_CoreAPI.Utilities.MixPrintSizeHelper.FirstNonEmpty(item.Size, item.SizeId, item.SieveId) ?? "").FontSize(7.5f);
                            table.Cell().Element(Td).AlignCenter().Text(item.Qty.ToString(CultureInfo.InvariantCulture)).FontSize(7.5f);
                            table.Cell().Element(Td).AlignRight().Text(FormatCarat(item.Weight, company.ParcelCaratFormat)).FontSize(7.5f);
                            table.Cell().Element(Td).AlignRight().Text(FormatMoney(rate, dec)).FontSize(7.5f);
                            table.Cell().Element(Td).AlignRight().Text(item.ReturnCarats > 0 ? FormatCarat(item.ReturnCarats, company.ParcelCaratFormat) : "").FontSize(7.5f);
                            table.Cell().Element(Td).AlignRight().Text(showKept ? FormatCarat(kept, company.ParcelCaratFormat) : "").FontSize(7.5f);
                            table.Cell().Element(Td).AlignRight().Text(FormatMoney(amt, dec)).FontSize(7.5f);
                        }

                        // Pad to 10 rows per copy (matching MixMemoDualFormat.js)
                        int padCount = Math.Max(0, pageSize - pageItems.Count);
                        for (int i = 0; i < padCount; i++)
                        {
                            table.Cell().BorderLeft(0.5f).BorderColor("#A2A1A1").Element(EmptyTd).Text("");
                            table.Cell().Element(EmptyTd).Text("");
                            if (includeSizeColumn)
                                table.Cell().Element(EmptyTd).Text("");
                            table.Cell().Element(EmptyTd).Text("");
                            table.Cell().Element(EmptyTd).Text("");
                            table.Cell().Element(EmptyTd).Text("");
                            table.Cell().Element(EmptyTd).Text("");
                            table.Cell().Element(EmptyTd).Text("");
                            table.Cell().BorderLeft(0.5f).BorderRight(0.5f).BorderColor("#A2A1A1").Element(EmptyTd).Text("");
                        }

                        if (!isLastPage)
                        {
                            table.Cell().ColumnSpan((uint)(includeSizeColumn ? 9 : 8)).BorderTop(0.6f).BorderColor("#A2A1A1").Text("");
                        }
                        else if (includeSizeColumn)
                        {
                            IContainer SumCell(IContainer c) => c.Border(0.6f).BorderColor("#999999").PaddingHorizontal(4).PaddingVertical(2).AlignMiddle();

                            table.Cell().ColumnSpan(3).Element(SumCell).AlignCenter().Text("Total").Bold().FontSize(7.8f);
                            table.Cell().Element(SumCell).AlignCenter().Text(totalPcs.ToString(CultureInfo.InvariantCulture)).Bold().FontSize(7.8f);
                            table.Cell().Element(SumCell).AlignRight().Text(FormatCarat(totalWeight, company.ParcelCaratFormat)).Bold().FontSize(7.8f);
                            table.Cell().Element(SumCell).AlignRight().Text(FormatMoney(avgRate, dec)).Bold().FontSize(7.8f);
                            table.Cell().Element(SumCell).Text("");
                            table.Cell().Element(SumCell).Text("");
                            table.Cell().Element(SumCell).AlignRight().Text(FormatMoney(totalAmount, dec)).Bold().FontSize(7.8f);

                            if (Math.Abs(plusMinus) > 0.0001)
                            {
                                table.Cell().ColumnSpan(8).Text("");
                                table.Cell().Element(SumCell).Row(r =>
                                {
                                    r.RelativeItem().AlignLeft().Text("Round Off").FontSize(7.5f);
                                    r.RelativeItem().AlignRight().Text(FormatMoney(plusMinus, dec)).Bold().FontSize(7.5f);
                                });

                                table.Cell().ColumnSpan(8).Text("");
                                table.Cell().Element(SumCell).AlignRight().Text(FormatMoney(finalAmount, dec)).Bold().FontSize(8.2f);
                            }
                        }
                        else
                        {
                            IContainer SumCell(IContainer c) => c.Border(0.6f).BorderColor("#999999").PaddingHorizontal(4).PaddingVertical(2).AlignMiddle();

                            table.Cell().ColumnSpan(3).Element(SumCell).AlignLeft().Text("Total Carats :").Bold().FontSize(7.8f);
                            table.Cell().Element(SumCell).AlignRight().Text(FormatCarat(totalWeight, company.ParcelCaratFormat)).Bold().FontSize(7.8f);
                            table.Cell().ColumnSpan(3).Element(SumCell).AlignRight().Text("Total :").Bold().FontSize(7.8f);
                            table.Cell().Element(SumCell).AlignRight().Text(FormatMoney(totalAmount, dec)).Bold().FontSize(7.8f);

                            table.Cell().ColumnSpan(7).Text("");
                            table.Cell().Element(SumCell).Row(r =>
                            {
                                r.RelativeItem().AlignLeft().Text("Round Off").FontSize(7.5f);
                                r.RelativeItem().AlignRight().Text(FormatMoney(plusMinus, dec)).Bold().FontSize(7.5f);
                            });

                            table.Cell().ColumnSpan(7).Text("");
                            table.Cell().Element(SumCell).AlignRight().Text(FormatMoney(finalAmount, dec)).Bold().FontSize(8.2f);
                        }
                    });

                    // Copy footer + Signature
                    copy.Item().PaddingTop(6).Row(r =>
                    {
                        RenderFooterText(r.RelativeItem(4).AlignMiddle(), footerText, 7f, Colors.Grey.Darken1);
                        r.RelativeItem(4).AlignRight().AlignMiddle().Text("Signature   ______________________").Bold().FontSize(8.5f);
                    });

                    if (isOffice)
                    {
                        copy.Item().PaddingTop(10).LineHorizontal(0.5f).LineColor(Colors.Grey.Lighten1);
                    }
                });
            }

            return Document.Create(container =>
            {
                for (int pageIdx = 0; pageIdx < pages.Count; pageIdx++)
                {
                    int idx = pageIdx;
                    var pageItems = pages[idx];
                    bool isLastPage = idx == pages.Count - 1;

                    container.Page(page =>
                    {
                        page.Size(PageSizes.Letter);
                        page.MarginHorizontal(20);
                        page.MarginVertical(14);
                        page.DefaultTextStyle(x => x.FontSize(8).FontFamily("Lato"));

                        page.Content().Column(col =>
                        {
                            RenderCopy(col, "OFFICE COPY", pageItems, idx, isLastPage, true);
                            RenderCopy(col, "CUSTOMER COPY", pageItems, idx, isLastPage, false);
                        });
                    });
                }
            }).GeneratePdf();
        }

        /// <summary>Matches React MixMemoUsaFormat.js &amp; MixMemoStellaFormat.js — Full-page GENERAL MEMO (20 rows/page).</summary>
        private static byte[] BuildMixMemoUsaPdf(
            MixMemoOutPrintViewDto data,
            List<MixMemoOutPrintItemDto> items,
            CompanyEmailSettings company,
            byte[]? logoBytes)
        {
            const int pageSize = 20;
            var pages = PaginateFixed(items, pageSize);
            int dec = company.AmountDecimals;

            int totalQty = items.Sum(i => i.Qty);
            double totalWeight = items.Sum(i => i.Weight);
            double totalAmount = items.Sum(i => i.Amount > 0 ? i.Amount : i.MasterCurrencyAmount);
            double finalAmount = totalAmount + data.PlusMinusAmount;

            string trnDate = FormatDateSlash(data.TrnDate);
            string printedOn = FormatDateSlash(!string.IsNullOrWhiteSpace(data.RoundDate) ? data.RoundDate : DateTime.Now.ToString("MM/dd/yyyy", CultureInfo.InvariantCulture));
            string information = !string.IsNullOrWhiteSpace(company.Information) ? company.Information : FallbackMemoInformation;
            string conditions = !string.IsNullOrWhiteSpace(company.MemoConditions)
                ? company.MemoConditions
                : (!string.IsNullOrWhiteSpace(company.SaleConditions) ? company.SaleConditions : FallbackMemoConditions);
            string footerText = string.IsNullOrWhiteSpace(company.CompanyFooter) ? "Powered by SoftOnCloud" : company.CompanyFooter;

            void RenderAddressBox(IContainer container, string legend)
            {
                container.Border(0.75f).BorderColor(Colors.Black).Padding(6).MinHeight(68).Column(c =>
                {
                    c.Item().Text(legend).Bold().FontSize(8.5f);
                    c.Item().PaddingTop(2).Text(data.PartyName ?? "").FontSize(8.5f);
                    if (!string.IsNullOrWhiteSpace(data.AddressLine1)) c.Item().Text(data.AddressLine1).FontSize(7.8f);
                    if (!string.IsNullOrWhiteSpace(data.AddressLine2)) c.Item().Text(data.AddressLine2).FontSize(7.8f);
                    if (!string.IsNullOrWhiteSpace(data.AddressLine3)) c.Item().Text(data.AddressLine3).FontSize(7.8f);
                });
            }

            return Document.Create(container =>
            {
                for (int pageIdx = 0; pageIdx < pages.Count; pageIdx++)
                {
                    int idx = pageIdx;
                    var pageItems = pages[idx];
                    bool isLastPage = idx == pages.Count - 1;
                    int fillTo = isLastPage ? Math.Max(pageItems.Count, 12) : pageSize;
                    int srNo = idx * pageSize;

                    container.Page(page =>
                    {
                        page.Size(PageSizes.Letter);
                        page.MarginHorizontal(22);
                        page.MarginVertical(18);
                        page.DefaultTextStyle(x => x.FontSize(8.5f).FontFamily("Lato"));

                        page.Content().Column(col =>
                        {
                            // Top Header
                            col.Item().Row(row =>
                            {
                                if (logoBytes != null && logoBytes.Length > 0)
                                    row.ConstantItem(68).PaddingRight(8).AlignTop().Image(logoBytes).FitArea();

                                row.RelativeItem(5).Column(c =>
                                {
                                    if (!string.IsNullOrWhiteSpace(company.CompanyName))
                                        c.Item().Text(company.CompanyName).Bold().FontSize(11.5f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyAddress))
                                        c.Item().Text(company.CompanyAddress).FontSize(8.2f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyAddress1))
                                        c.Item().Text(company.CompanyAddress1).FontSize(8.2f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyAddress2))
                                        c.Item().Text(company.CompanyAddress2).FontSize(8.2f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyPhone))
                                        c.Item().PaddingTop(2).Text(t => { t.Span("Tel:  ").Bold().FontSize(8.2f); t.Span(company.CompanyPhone).FontSize(8.2f); });
                                    if (!string.IsNullOrWhiteSpace(company.CompanyEmail))
                                        c.Item().Text(t => { t.Span("Email:  ").Bold().FontSize(8.2f); t.Span(company.CompanyEmail).FontSize(8.2f); });
                                });

                                row.RelativeItem(3.5f).Column(c =>
                                {
                                    c.Item().Text("GENERAL MEMO").Bold().FontSize(16);
                                    c.Item().PaddingTop(4).Table(t =>
                                    {
                                        t.ColumnsDefinition(cols => { cols.ConstantColumn(65); cols.RelativeColumn(); });
                                        t.Cell().PaddingVertical(1).Text("Date :").Bold().FontSize(8.5f);
                                        t.Cell().PaddingVertical(1).Text(trnDate).FontSize(8.5f);
                                        t.Cell().PaddingVertical(1).Text("Memo # :").Bold().FontSize(8.5f);
                                        t.Cell().PaddingVertical(1).Text(data.InvNo ?? "").FontSize(8.5f);
                                        t.Cell().PaddingVertical(1).Text("Printed On :").Bold().FontSize(8.5f);
                                        t.Cell().PaddingVertical(1).Text(printedOn).FontSize(8.5f);
                                    });
                                });
                            });

                            // Consigned To / Ship To
                            col.Item().PaddingTop(6).Row(row =>
                            {
                                row.RelativeItem().Element(e => RenderAddressBox(e, "Consigned To:"));
                                row.ConstantItem(14);
                                row.RelativeItem().Element(e => RenderAddressBox(e, "Ship To:"));
                            });

                            // Information legal text
                            if (!string.IsNullOrWhiteSpace(information))
                                col.Item().PaddingVertical(5).Text(information).FontSize(7.2f).Justify();

                            // 6-col Meta Table
                            col.Item().PaddingBottom(5).Table(t =>
                            {
                                t.ColumnsDefinition(cols =>
                                {
                                    for (int i = 0; i < 6; i++) cols.RelativeColumn();
                                });
                                IContainer MTh(IContainer c) => c.Background("#BFBFBF").Border(0.75f).BorderColor(Colors.Black).Padding(3).AlignCenter();
                                IContainer MTd(IContainer c) => c.Border(0.75f).BorderColor(Colors.Black).Padding(3).MinHeight(15).AlignCenter();

                                foreach (var h in new[] { "CONTACT", "SALES PERSON", "CUST ORDER #", "SHIP VIA", "TRACKING #", "REPORT BY" })
                                    t.Cell().Element(MTh).Text(h).Bold().FontSize(7.2f);

                                t.Cell().Element(MTd).Text("");
                                t.Cell().Element(MTd).Text(data.SalesPersons ?? data.SalesPerson ?? "").FontSize(7.8f);
                                t.Cell().Element(MTd).Text("");
                                t.Cell().Element(MTd).Text(data.ShipVia ?? "").FontSize(7.8f);
                                t.Cell().Element(MTd).Text(data.Tracking ?? "").FontSize(7.8f);
                                t.Cell().Element(MTd).Text("");
                            });

                            // 7-col Items Table
                            col.Item().Table(table =>
                            {
                                table.ColumnsDefinition(cols =>
                                {
                                    cols.RelativeColumn(6);   // Sr No
                                    cols.RelativeColumn(12);  // Stock #
                                    cols.RelativeColumn(7);   // QTY
                                    cols.RelativeColumn(9);   // WT.
                                    cols.RelativeColumn(28);  // DESCRIPTION
                                    cols.RelativeColumn(16);  // Price/Carat
                                    cols.RelativeColumn(22);  // Amount
                                });

                                IContainer Th(IContainer c) => c.Background("#BFBFBF").Border(0.75f).BorderColor(Colors.Black).Padding(3.5f).AlignCenter().AlignMiddle();
                                IContainer Td(IContainer c) => c.BorderLeft(0.75f).BorderRight(0.75f).BorderColor(Colors.Black).PaddingHorizontal(4).PaddingVertical(2.5f).MinHeight(15).AlignMiddle();
                                IContainer TdFull(IContainer c) => c.Border(0.75f).BorderColor(Colors.Black).PaddingHorizontal(4).PaddingVertical(3).AlignTop();

                                table.Header(h =>
                                {
                                    foreach (var hdr in new[] { "Sr No", "Stock #", "QTY", "WT.", "DESCRIPTION", "Price/Carat", "Amount" })
                                        h.Cell().Element(Th).Text(hdr).Bold().FontSize(8f);
                                });

                                foreach (var item in pageItems)
                                {
                                    srNo++;
                                    var amt = item.Amount > 0 ? item.Amount : item.MasterCurrencyAmount;
                                    var rate = item.PricePerCarat > 0 ? item.PricePerCarat : item.Rate;

                                    table.Cell().Element(Td).AlignCenter().Text(srNo.ToString(CultureInfo.InvariantCulture)).FontSize(8f);
                                    table.Cell().Element(Td).AlignLeft().Text(item.StockNo ?? "").FontSize(8f);
                                    table.Cell().Element(Td).AlignRight().Text(item.Qty.ToString(CultureInfo.InvariantCulture)).FontSize(8f);
                                    table.Cell().Element(Td).AlignRight().Text(FormatCarat(item.Weight, company.ParcelCaratFormat)).FontSize(8f);
                                    table.Cell().Element(Td).AlignLeft().Text(item.Description ?? "").FontSize(8f);
                                    table.Cell().Element(Td).AlignRight().Text(FormatMoney(rate, dec)).FontSize(8f);
                                    table.Cell().Element(Td).AlignRight().Text(FormatMoney(amt, dec)).FontSize(8f);
                                }

                                for (int i = pageItems.Count; i < fillTo; i++)
                                {
                                    for (int c = 0; c < 7; c++)
                                        table.Cell().Element(Td).Text("");
                                }

                                if (!isLastPage)
                                {
                                    table.Cell().ColumnSpan(7).BorderTop(0.75f).BorderColor(Colors.Black).Text("");
                                }
                                else
                                {
                                    table.Cell().Element(TdFull).Text("");
                                    table.Cell().Element(TdFull).Text("");
                                    table.Cell().Element(TdFull).AlignRight().Text(totalQty.ToString(CultureInfo.InvariantCulture)).FontSize(8.5f);
                                    table.Cell().Element(TdFull).AlignRight().Text(FormatCarat(totalWeight, company.ParcelCaratFormat)).FontSize(8.5f);
                                    table.Cell().Element(TdFull).Text("");
                                    table.Cell().Element(TdFull).AlignRight().Column(sc =>
                                    {
                                        sc.Item().AlignRight().Text("Sub Total").FontSize(8f);
                                        if (Math.Abs(data.PlusMinusAmount) > 0.0001)
                                            sc.Item().PaddingTop(2).AlignRight().Text("+/- Amount").FontSize(8f);
                                        else
                                        {
                                            sc.Item().PaddingTop(2).AlignRight().Text("Charges").FontSize(8f);
                                            sc.Item().PaddingTop(2).AlignRight().Text("Discount").FontSize(8f);
                                        }
                                        sc.Item().PaddingTop(3).AlignRight().Text("TOTAL").Bold().FontSize(9.5f);
                                    });
                                    table.Cell().Element(TdFull).AlignRight().Column(vc =>
                                    {
                                        vc.Item().AlignRight().Text(FormatMoney(totalAmount, dec)).FontSize(8.5f);
                                        if (Math.Abs(data.PlusMinusAmount) > 0.0001)
                                            vc.Item().PaddingTop(2).AlignRight().Text(FormatMoney(data.PlusMinusAmount, dec)).FontSize(8.5f);
                                        else
                                        {
                                            vc.Item().PaddingTop(2).AlignRight().Text(" ").FontSize(8f);
                                            vc.Item().PaddingTop(2).AlignRight().Text(" ").FontSize(8f);
                                        }
                                        vc.Item().PaddingTop(3).AlignRight().Text(FormatMoney(finalAmount, dec)).Bold().FontSize(9.5f);
                                    });
                                }
                            });

                            // Signature + Conditions
                            col.Item().PaddingTop(14).Row(r =>
                            {
                                r.AutoItem().Text("Signature:   ").FontSize(8.5f);
                                r.ConstantItem(200).PaddingTop(10).LineHorizontal(0.75f).LineColor(Colors.Black);
                            });

                            if (!string.IsNullOrWhiteSpace(conditions))
                                col.Item().PaddingTop(8).Text(conditions).FontSize(7.2f).Justify();
                        });

                        page.Footer().Row(r =>
                        {
                            RenderFooterText(r.RelativeItem().AlignLeft(), footerText, 8f);
                            r.RelativeItem().AlignRight().Text($"{idx + 1}").FontSize(8f);
                        });
                    });
                }
            }).GeneratePdf();
        }

        // =========================================================================
        // MIX SALE — resolves DEFAULT SALE INVOICE PRINT FORMAT PARCEL
        // =========================================================================
        private static (string curSym, string amountHeader, double totalAmount, double finalTotal) ResolveSaleTotals(
            MixSalePrintViewDto data,
            List<MixSalePrintItemDto> items)
        {
            double totalAmount = items.Sum(i => i.Amount > 0 ? i.Amount : i.MasterCurrencyAmount);
            double charges = data.Charges;
            double discount = data.Discount;

            var rawCur = (data.Currency ?? data.Symbol ?? "").Trim();
            bool isUsd = rawCur.Equals("USD", StringComparison.OrdinalIgnoreCase)
                         || rawCur == "$"
                         || (!string.IsNullOrWhiteSpace(data.StockSymbol) && rawCur.Equals(data.StockSymbol, StringComparison.OrdinalIgnoreCase))
                         || string.IsNullOrWhiteSpace(rawCur);
            bool isInr = !isUsd && (rawCur.Equals("INR", StringComparison.OrdinalIgnoreCase) || rawCur == "₹");

            string curSym = !string.IsNullOrWhiteSpace(data.CurrencySymbol)
                ? data.CurrencySymbol
                : (isUsd ? "$" : (isInr ? "INR" : rawCur));
            string amountHeader = isUsd
                ? "Amount US $"
                : (!string.IsNullOrWhiteSpace(curSym) ? $"Amount ({curSym})" : "Amount");

            // Currency guard matching MixSalePrintUsaFormat.js L279-282
            double computedFinal = totalAmount + charges - discount;
            double finalTotal = data.FinalAmount > 0 && !(isUsd && computedFinal > 0 && data.FinalAmount > computedFinal * 5)
                ? data.FinalAmount
                : computedFinal;

            return (curSym, amountHeader, totalAmount, finalTotal);
        }

        private static byte[] BuildMixSalePdf(MixSalePrintViewDto data, CompanyEmailSettings company, byte[]? logoBytes)
        {
            var items = data.Items ?? new List<MixSalePrintItemDto>();
            // Jewellery Mix Sale -> MVC SALE INVOICE PDF (Diamond-only sales untouched below)
            if (items.Count > 0 && items.Any(i => IsJewelleryPdfItem(i.StockType, i.GrossWeight, i.TotalDiamondCarat)))
                return BuildJewelleryMixSalePdf(data, items, company, logoBytes);

            var key = CollapseKey(company.MixSalePrintFormat);

            if (key == "mixsaledubaisinglefomat" || key == "mixsaledubaisingleformat")
                return BuildMixSaleGeneralUsaPdf(data, items, company, logoBytes, includeSizeColumn: true);
            if (key.Contains("dubai"))
                return BuildMixSaleDubaiPdf(data, items, company, logoBytes);
            if (key.Contains("format2"))
                return BuildMixSaleParcelUsaFormat2Pdf(data, items, company, logoBytes);
            if (key == "mixsaleinvoiceusaformat")
                return BuildMixSaleParcelUsaPdf(data, items, company, logoBytes);

            // "Mix Sale Invoice General Format" or fallback -> MixSalePrintUsaFormat (GENERAL INVOICE)
            return BuildMixSaleGeneralUsaPdf(data, items, company, logoBytes);
        }

        private sealed class JewPdfRow
        {
            public byte[]? ImageBytes { get; set; }
            public string StockNo { get; set; } = "";
            public int Pcs { get; set; }
            public double? GrossWeight { get; set; }
            public double? TotalDiamondCarat { get; set; }
            public double Carats { get; set; }
            public string Description { get; set; } = "";
            public double Rate { get; set; }
            public double Amount { get; set; }
            public string Status { get; set; } = "";
            public double SpCarats { get; set; }
            public double ReturnCarats { get; set; }
        }

        private static byte[] BuildJewelleryMixSalePdf(
            MixSalePrintViewDto data,
            List<MixSalePrintItemDto> items,
            CompanyEmailSettings company,
            byte[]? logoBytes)
        {
            var (_, amountHeader, totalAmount, finalTotal) = ResolveSaleTotals(data, items);
            var rows = items.Select(i => new JewPdfRow
            {
                ImageBytes = i.ImageFullPath,
                StockNo = i.StockNo ?? "",
                Pcs = i.Pcs > 0 ? i.Pcs : i.Qty,
                GrossWeight = i.GrossWeight,
                TotalDiamondCarat = i.TotalDiamondCarat,
                Carats = i.Carats > 0 ? i.Carats : i.Weight,
                Description = !string.IsNullOrWhiteSpace(i.ItemName) ? i.ItemName! : (i.Description ?? ""),
                Rate = i.PricePerCarat > 0 ? i.PricePerCarat : i.Rate,
                Amount = i.Amount > 0 ? i.Amount : i.MasterCurrencyAmount
            }).ToList();

            return BuildJewelleryDocumentPdf(
                documentTitle: "JEWELLERY SALE INVOICE",
                numberLabel: "Invoice # :",
                invNo: data.InvNo ?? "",
                trnDate: FormatDateSlash(data.TrnDate),
                printedOn: FormatDateSlash(!string.IsNullOrWhiteSpace(data.RoundDate) ? data.RoundDate : DateTime.Now.ToString("MM/dd/yyyy", CultureInfo.InvariantCulture)),
                partyName: data.PartyName ?? "",
                addr1: data.AddressLine1,
                addr2: data.AddressLine2,
                addr3: data.AddressLine3,
                salesPerson: data.SalesPersons ?? "",
                shipVia: data.ShipVia ?? "",
                tracking: data.Tracking ?? "",
                amountHeader: amountHeader,
                rows: rows,
                totalAmount: totalAmount,
                charges: data.Charges,
                discount: data.Discount,
                finalTotal: finalTotal,
                showPaymentInstructions: true,
                showStatusColumns: false,
                invFeesDescription: data.InvFeesDescription,
                bankName: data.bnm,
                bankAccNo: data.BankAccNo,
                routingNo: data.ABARoutingNumber,
                swiftCode: data.SwiftCode,
                zelleId: data.ZelleID,
                company: company,
                logoBytes: logoBytes);
        }

        private static byte[] BuildJewelleryMixMemoPdf(
            MixMemoOutPrintViewDto data,
            List<MixMemoOutPrintItemDto> items,
            CompanyEmailSettings company,
            byte[]? logoBytes)
        {
            var rawCur = (data.Currency ?? "").Trim();
            bool isUsd = rawCur.Equals("USD", StringComparison.OrdinalIgnoreCase)
                         || rawCur == "$"
                         || (!string.IsNullOrWhiteSpace(data.StockSymbol) && rawCur.Equals(data.StockSymbol, StringComparison.OrdinalIgnoreCase))
                         || string.IsNullOrWhiteSpace(rawCur);
            string curSym = !string.IsNullOrWhiteSpace(data.CurrencySymbol) ? data.CurrencySymbol! : (isUsd ? "$" : rawCur);
            string amountHeader = isUsd ? "Amount US $" : (!string.IsNullOrWhiteSpace(curSym) ? $"Amount ({curSym})" : "Amount");

            double totalAmount = items.Sum(i => i.Amount > 0 ? i.Amount : i.MasterCurrencyAmount);
            double charges = data.Charges;
            double discount = data.Discount;
            double computedFinal = totalAmount + charges - discount;
            double finalTotal = data.FinalAmount > 0 && !(isUsd && computedFinal > 0 && data.FinalAmount > computedFinal * 5)
                ? data.FinalAmount
                : computedFinal;

            var rows = items.Select(i => new JewPdfRow
            {
                ImageBytes = i.ImageFullPath,
                StockNo = i.StockNo ?? "",
                Pcs = i.Qty,
                GrossWeight = i.GrossWeight,
                TotalDiamondCarat = i.TotalDiamondCarat,
                Carats = i.Weight,
                Description = i.Description ?? "",
                Rate = i.PricePerCarat > 0 ? i.PricePerCarat : i.Rate,
                Amount = i.Amount > 0 ? i.Amount : i.MasterCurrencyAmount,
                Status = i.Status ?? "",
                SpCarats = i.SpCarats,
                ReturnCarats = i.ReturnCarats
            }).ToList();

            return BuildJewelleryDocumentPdf(
                documentTitle: "JEWELLERY MEMORANDUM",
                numberLabel: "Memo # :",
                invNo: data.InvNo ?? "",
                trnDate: FormatDateSlash(data.TrnDate),
                printedOn: FormatDateSlash(!string.IsNullOrWhiteSpace(data.RoundDate) ? data.RoundDate : DateTime.Now.ToString("MM/dd/yyyy", CultureInfo.InvariantCulture)),
                partyName: data.PartyName ?? "",
                addr1: data.AddressLine1,
                addr2: data.AddressLine2,
                addr3: data.AddressLine3,
                salesPerson: data.SalesPersons ?? data.SalesPerson ?? "",
                shipVia: data.ShipVia ?? "",
                tracking: data.Tracking ?? "",
                amountHeader: amountHeader,
                rows: rows,
                totalAmount: totalAmount,
                charges: charges,
                discount: discount,
                finalTotal: finalTotal,
                showPaymentInstructions: false,
                showStatusColumns: true,
                invFeesDescription: null,
                bankName: null,
                bankAccNo: null,
                routingNo: null,
                swiftCode: null,
                zelleId: null,
                company: company,
                logoBytes: logoBytes);
        }

        /// <summary>Matches React JewSalePrintUsaFormat.js &amp; MVC Jewellery_SaleUSA_Print / Jewellery_MemoOuttUSA_Print.</summary>
        private static byte[] BuildJewelleryDocumentPdf(
            string documentTitle,
            string numberLabel,
            string invNo,
            string trnDate,
            string printedOn,
            string partyName,
            string? addr1,
            string? addr2,
            string? addr3,
            string salesPerson,
            string shipVia,
            string tracking,
            string amountHeader,
            List<JewPdfRow> rows,
            double totalAmount,
            double charges,
            double discount,
            double finalTotal,
            bool showPaymentInstructions,
            bool showStatusColumns,
            string? invFeesDescription,
            string? bankName,
            string? bankAccNo,
            string? routingNo,
            string? swiftCode,
            string? zelleId,
            CompanyEmailSettings company,
            byte[]? logoBytes)
        {
            const int itemsPerPage = 7;
            int maxLastPageItems = showPaymentInstructions ? 5 : 7;
            var pageSlices = new List<(int StartIndex, List<JewPdfRow> Items)>();
            if (rows.Count == 0)
            {
                pageSlices.Add((0, new List<JewPdfRow>()));
            }
            else
            {
                int idx = 0;
                while (idx < rows.Count)
                {
                    int remaining = rows.Count - idx;
                    if (remaining <= maxLastPageItems)
                    {
                        pageSlices.Add((idx, rows.Skip(idx).ToList()));
                        break;
                    }
                    int take = remaining <= itemsPerPage ? maxLastPageItems : itemsPerPage;
                    pageSlices.Add((idx, rows.Skip(idx).Take(take).ToList()));
                    idx += take;
                }
            }
            int totalRenderPages = pageSlices.Count;

            int dec = company.AmountDecimals;
            int totalPcs = rows.Sum(r => r.Pcs);
            string infoText = !string.IsNullOrWhiteSpace(company.Information) ? company.Information : FallbackMemoInformation;
            string conditions = !string.IsNullOrWhiteSpace(company.SaleConditions) ? company.SaleConditions : FallbackMemoConditions;
            string footerText = string.IsNullOrWhiteSpace(company.CompanyFooter) ? "Powered by SoftOnCloud" : company.CompanyFooter;

            void RenderAddressBox(IContainer box, string legend)
            {
                box.Border(0.75f).BorderColor(Colors.Black).CornerRadius(8).Padding(7).MinHeight(64).Column(c =>
                {
                    c.Item().Text(legend).Bold().FontSize(8.5f);
                    c.Item().PaddingTop(2).Text(partyName).FontSize(8.5f);
                    if (!string.IsNullOrWhiteSpace(addr1)) c.Item().Text(addr1).FontSize(7.8f);
                    if (!string.IsNullOrWhiteSpace(addr2)) c.Item().Text(addr2).FontSize(7.8f);
                    if (!string.IsNullOrWhiteSpace(addr3)) c.Item().Text(addr3).FontSize(7.8f);
                });
            }

            return Document.Create(container =>
            {
                for (int pageIdx = 0; pageIdx < totalRenderPages; pageIdx++)
                {
                    int pIdx = pageIdx;
                    bool showTotals = pIdx == totalRenderPages - 1;
                    int skip = pageSlices[pIdx].StartIndex;
                    var pageItems = pageSlices[pIdx].Items;

                    container.Page(page =>
                    {
                        page.Size(PageSizes.A4);
                        page.MarginHorizontal(22);
                        page.MarginVertical(18);
                        page.DefaultTextStyle(x => x.FontSize(8.2f).FontFamily("Lato"));

                        page.Content().Column(col =>
                        {
                            // Header
                            col.Item().Row(row =>
                            {
                                if (logoBytes != null && logoBytes.Length > 0)
                                    row.ConstantItem(66).PaddingRight(8).AlignTop().Image(logoBytes).FitArea();

                                row.RelativeItem(4.5f).Column(c =>
                                {
                                    if (!string.IsNullOrWhiteSpace(company.CompanyName)) c.Item().Text(company.CompanyName).Bold().FontSize(11f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyAddress)) c.Item().Text(company.CompanyAddress).FontSize(8f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyAddress1)) c.Item().Text(company.CompanyAddress1).FontSize(8f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyAddress2)) c.Item().Text(company.CompanyAddress2).FontSize(8f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyPhone)) c.Item().PaddingTop(2).Text($"Tel:  {company.CompanyPhone}").FontSize(8f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyEmail)) c.Item().Text($"Email:  {company.CompanyEmail}").FontSize(8f);
                                });

                                row.RelativeItem(4.2f).Column(c =>
                                {
                                    c.Item().AlignCenter().Text(documentTitle).Bold().FontSize(documentTitle.Length > 18 ? 14f : 16f);
                                    c.Item().PaddingTop(4).PaddingHorizontal(14).Table(t =>
                                    {
                                        t.ColumnsDefinition(cols => { cols.ConstantColumn(62); cols.RelativeColumn(); });
                                        t.Cell().PaddingVertical(1.5f).Text("Date :").Bold().FontSize(8.2f);
                                        t.Cell().PaddingVertical(1.5f).Text(trnDate).FontSize(8.2f);
                                        t.Cell().PaddingVertical(1.5f).Text(numberLabel).Bold().FontSize(8.2f);
                                        t.Cell().PaddingVertical(1.5f).Text(invNo).FontSize(8.2f);
                                        t.Cell().PaddingVertical(1.5f).Text("Printed On :").Bold().FontSize(8.2f);
                                        t.Cell().PaddingVertical(1.5f).Text(printedOn).FontSize(8.2f);
                                    });
                                });
                            });

                            // Bill To / Ship To
                            col.Item().PaddingTop(6).Row(row =>
                            {
                                row.RelativeItem().Element(e => RenderAddressBox(e, "Bill To:"));
                                row.ConstantItem(14);
                                row.RelativeItem().Element(e => RenderAddressBox(e, "Ship To:"));
                            });

                            if (!string.IsNullOrWhiteSpace(infoText))
                                col.Item().PaddingVertical(4).Text(infoText).FontSize(7.2f).Justify();

                            // Contact / Sales Person / Cust Order # / Ship Via / Tracking #
                            col.Item().PaddingTop(2).PaddingBottom(6).Table(t =>
                            {
                                t.ColumnsDefinition(cols => { for (int i = 0; i < 5; i++) cols.RelativeColumn(); });
                                IContainer MTh(IContainer c) => c.Background("#C0C0C0").Border(0.75f).BorderColor("#555555").Padding(3).AlignCenter();
                                IContainer MTd(IContainer c) => c.Border(0.75f).BorderColor("#555555").Padding(3).MinHeight(14).AlignCenter();

                                foreach (var h in new[] { "CONTACT", "SALES PERSON", "CUST ORDER #", "SHIP VIA", "TRACKING #" })
                                    t.Cell().Element(MTh).Text(h).Bold().FontSize(7.2f);

                                t.Cell().Element(MTd).Text("");
                                t.Cell().Element(MTd).Text(salesPerson).FontSize(7.5f);
                                t.Cell().Element(MTd).Text("");
                                t.Cell().Element(MTd).Text(shipVia).FontSize(7.5f);
                                t.Cell().Element(MTd).Text(tracking).FontSize(7.5f);
                            });

                            // Jewellery Item Table (7 cols or 10 cols for Memorandum)
                            col.Item().Table(table =>
                            {
                                table.ColumnsDefinition(cols =>
                                {
                                    if (showStatusColumns)
                                    {
                                        cols.RelativeColumn(5f);    // Sr No
                                        cols.RelativeColumn(8f);    // ITEM
                                        cols.RelativeColumn(10f);   // Stock ID
                                        cols.RelativeColumn(4f);    // PCS
                                        cols.RelativeColumn(11f);   // WT.
                                        cols.RelativeColumn(20.5f); // DESCRIPTION
                                        cols.RelativeColumn(10.5f); // Price/Carat
                                        cols.RelativeColumn(11.5f); // Amount
                                        cols.RelativeColumn(7.5f);  // Status
                                        cols.RelativeColumn(6f);    // SpCts
                                        cols.RelativeColumn(6f);    // RtnCts
                                    }
                                    else
                                    {
                                        cols.RelativeColumn(5.5f);  // Sr No
                                        cols.RelativeColumn(10.5f); // ITEM
                                        cols.RelativeColumn(12.5f); // Stock ID
                                        cols.RelativeColumn(5f);    // PCS
                                        cols.RelativeColumn(13f);   // WT.
                                        cols.RelativeColumn(27.5f); // DESCRIPTION
                                        cols.RelativeColumn(12.5f); // Price/Carat
                                        cols.RelativeColumn(13.5f); // Amount
                                    }
                                });

                                IContainer Th(IContainer c) => c.Background("#C0C0C0").Border(0.75f).BorderColor("#555555").Padding(3.5f).AlignCenter().AlignMiddle();
                                IContainer Td(IContainer c) => c.Border(0.75f).BorderColor("#555555").Padding(3.5f).MinHeight(46).AlignTop();
                                IContainer TdTot(IContainer c) => c.Border(0.75f).BorderColor("#555555").PaddingHorizontal(4).PaddingVertical(3).AlignMiddle();

                                table.Header(h =>
                                {
                                    var headers = showStatusColumns
                                        ? new[] { "Sr No", "ITEM", "Stock ID", "PCS", "WT.", "DESCRIPTION", "Price/Carat", amountHeader, "Status", "SpCts", "RtnCts" }
                                        : new[] { "Sr No", "ITEM", "Stock ID", "PCS", "WT.", "DESCRIPTION", "Price/Carat", amountHeader };
                                    float hFont = showStatusColumns ? 6.6f : 7.6f;
                                    foreach (var hdr in headers)
                                        h.Cell().Element(Th).Text(hdr).Bold().FontSize(hFont);
                                });

                                for (int i = 0; i < pageItems.Count; i++)
                                {
                                    var item = pageItems[i];
                                    int srNo = skip + i + 1;
                                    string grossStr = item.GrossWeight.HasValue && item.GrossWeight.Value > 0
                                        ? item.GrossWeight.Value.ToString("0.000", CultureInfo.InvariantCulture)
                                        : "";
                                    string tdcStr = item.TotalDiamondCarat.HasValue && item.TotalDiamondCarat.Value > 0
                                        ? item.TotalDiamondCarat.Value.ToString("0.000", CultureInfo.InvariantCulture)
                                        : (!string.IsNullOrEmpty(grossStr)
                                            ? "0.000"
                                            : (item.Carats > 0 ? item.Carats.ToString("0.000", CultureInfo.InvariantCulture) : ""));

                                    table.Cell().Element(Td).AlignCenter().Text(srNo.ToString(CultureInfo.InvariantCulture)).FontSize(7.6f);
                                    table.Cell().Element(Td).AlignCenter().AlignMiddle().Element(imgCell =>
                                    {
                                        if (item.ImageBytes != null && item.ImageBytes.Length > 0)
                                        {
                                            try { imgCell.MaxWidth(54).MaxHeight(40).Image(item.ImageBytes).FitArea(); }
                                            catch { imgCell.Text(""); }
                                        }
                                        else
                                        {
                                            imgCell.Text("");
                                        }
                                    });
                                    table.Cell().Element(Td).AlignCenter().Text(item.StockNo).FontSize(7.2f);
                                    table.Cell().Element(Td).AlignRight().Text(item.Pcs > 0 ? item.Pcs.ToString(CultureInfo.InvariantCulture) : "-").FontSize(7.6f);
                                    table.Cell().Element(Td).Column(wc =>
                                    {
                                        if (!string.IsNullOrEmpty(grossStr))
                                        {
                                            wc.Item().Row(wr =>
                                            {
                                                wr.RelativeItem().AlignLeft().Text(grossStr).FontSize(7.4f);
                                                wr.AutoItem().AlignRight().Text("GMS").FontSize(7.4f);
                                            });
                                        }
                                        if (!string.IsNullOrEmpty(tdcStr))
                                        {
                                            wc.Item().PaddingTop(string.IsNullOrEmpty(grossStr) ? 0 : 3).Row(wr =>
                                            {
                                                wr.RelativeItem().AlignLeft().Text(tdcStr).FontSize(7.4f);
                                                wr.AutoItem().AlignRight().Text("Carat").FontSize(7.4f);
                                            });
                                        }
                                    });
                                    table.Cell().Element(Td).AlignLeft().Text(item.Description).FontSize(7.6f);
                                    table.Cell().Element(Td).AlignRight().Text(FormatMoney(item.Rate, dec)).FontSize(7.6f);
                                    table.Cell().Element(Td).AlignRight().Text(FormatMoney(item.Amount, dec)).FontSize(7.6f);

                                    if (showStatusColumns)
                                    {
                                        var statusColor = string.Equals(item.Status, "Sold", StringComparison.OrdinalIgnoreCase)
                                            ? Colors.Purple.Medium
                                            : string.Equals(item.Status, "Return", StringComparison.OrdinalIgnoreCase)
                                                ? Colors.Red.Medium
                                                : string.Equals(item.Status, "Sold+Return", StringComparison.OrdinalIgnoreCase)
                                                    ? Colors.Green.Medium
                                                    : Colors.Black;
                                        table.Cell().Element(Td).AlignCenter().Text(item.Status).FontSize(7.4f).FontColor(statusColor);
                                        table.Cell().Element(Td).AlignRight().Text(FormatMoney(item.SpCarats, 2)).FontSize(7.4f).FontColor(Colors.Purple.Medium);
                                        table.Cell().Element(Td).AlignRight().Text(FormatMoney(item.ReturnCarats, 2)).FontSize(7.4f).FontColor(Colors.Red.Medium);
                                    }
                                }

                                {
                                    int targetRows = showTotals ? maxLastPageItems : 9;
                                    int missingRows = Math.Max(0, targetRows - pageItems.Count);
                                    if (missingRows > 0)
                                    {
                                        int colCount = showStatusColumns ? 11 : 8;
                                        float fillerHeight = missingRows * 46f;
                                        for (int cIdx = 0; cIdx < colCount; cIdx++)
                                        {
                                            var cell = table.Cell()
                                                .BorderLeft(0.75f).BorderRight(0.75f)
                                                .BorderColor("#555555");
                                            if (!showTotals || (showStatusColumns && cIdx >= 8))
                                                cell = cell.BorderBottom(0.75f).BorderColor("#555555");
                                            cell.MinHeight(fillerHeight).Text("");
                                        }
                                    }
                                }

                                if (showTotals)
                                {
                                    // Sub Total row
                                    table.Cell().Element(TdTot).Text("");
                                    table.Cell().Element(TdTot).Text("");
                                    table.Cell().Element(TdTot).Text("");
                                    table.Cell().Element(TdTot).AlignRight().Text(totalPcs > 0 ? totalPcs.ToString(CultureInfo.InvariantCulture) : "-").Bold().FontSize(8.2f);
                                    table.Cell().Element(TdTot).Text("");
                                    table.Cell().ColumnSpan(2).Element(TdTot).Row(tr =>
                                    {
                                        tr.RelativeItem().AlignLeft().Text("Terms: Due upon receipt").Bold().FontSize(showStatusColumns ? 7.4f : 8f);
                                        tr.AutoItem().AlignRight().Text("Sub Total").FontSize(showStatusColumns ? 7.6f : 8f);
                                    });
                                    table.Cell().Element(TdTot).AlignRight().Text(FormatMoney(totalAmount, dec)).Bold().FontSize(8.2f);
                                    if (showStatusColumns)
                                        table.Cell().ColumnSpan(3).Text("");

                                    // Charges / Discount / TOTAL row
                                    table.Cell().ColumnSpan(7u).Element(TdTot).AlignRight().Column(sc =>
                                    {
                                        sc.Item().AlignRight().Text("Charges").FontSize(7.8f);
                                        sc.Item().PaddingTop(2).AlignRight().Text("Discount").FontSize(7.8f);
                                        sc.Item().PaddingTop(2).AlignRight().Text("TOTAL").Bold().FontSize(9.5f);
                                    });
                                    table.Cell().Element(TdTot).AlignRight().Column(vc =>
                                    {
                                        vc.Item().AlignRight().Text(charges > 0 ? FormatMoney(charges, dec) : " ").FontSize(8f);
                                        vc.Item().PaddingTop(2).AlignRight().Text(discount > 0 ? FormatMoney(discount, dec) : " ").FontSize(8f);
                                        vc.Item().PaddingTop(2).AlignRight().Text(FormatMoney(finalTotal, dec)).Bold().FontSize(9f);
                                    });
                                    if (showStatusColumns)
                                        table.Cell().ColumnSpan(3).Text("");
                                }
                            });

                            if (showTotals)
                            {
                                if (showPaymentInstructions)
                                {
                                    col.Item().PaddingTop(8).Column(c =>
                                    {
                                        if (!string.IsNullOrWhiteSpace(invFeesDescription))
                                            c.Item().PaddingBottom(4).Text(invFeesDescription).Bold().FontColor(Colors.Red.Medium).FontSize(8f);

                                        c.Item().Text("Payment Instruction:").Bold().FontSize(8.5f);
                                        if (!string.IsNullOrWhiteSpace(company.CompanyName)) c.Item().Text(company.CompanyName).FontSize(8f);
                                        if (!string.IsNullOrWhiteSpace(company.CompanyAddress)) c.Item().Text(company.CompanyAddress).FontSize(8f);
                                        c.Item().PaddingTop(2).Table(bt =>
                                        {
                                            bt.ColumnsDefinition(cols => { cols.ConstantColumn(105); cols.RelativeColumn(); });
                                            void BankRow(string k, string? v, bool boldLabel)
                                            {
                                                var lbl = bt.Cell().PaddingVertical(1).Text(k).FontSize(8f);
                                                if (boldLabel) lbl.Bold();
                                                bt.Cell().PaddingVertical(1).Text(v ?? "").Bold().FontSize(8f);
                                            }
                                            BankRow("Bank Name :", bankName, false);
                                            BankRow("Account No :", bankAccNo, false);
                                            BankRow("Routing Number :", routingNo, false);
                                            BankRow("Swift Code :", swiftCode, true);
                                            BankRow("ZELLE Id :", zelleId, true);
                                        });
                                    });
                                }

                                col.Item().PaddingTop(14).Row(r =>
                                {
                                    r.AutoItem().Text("Signature:   ").FontSize(8.5f);
                                    r.ConstantItem(200).PaddingTop(10).LineHorizontal(0.75f).LineColor(Colors.Black);
                                });

                                if (!string.IsNullOrWhiteSpace(conditions))
                                    col.Item().PaddingTop(6).Text(conditions).FontSize(7.2f).Justify();
                            }
                        });

                        page.Footer().Row(r =>
                        {
                            RenderFooterText(r.RelativeItem().AlignLeft(), footerText, 8f);
                            r.RelativeItem().AlignRight().Text((pIdx + 1).ToString(CultureInfo.InvariantCulture)).FontSize(8f);
                        });
                    });
                }
            }).GeneratePdf();
        }

        /// <summary>Matches React ParcelSaleUsaFormat2.js — DEFAULT SALE INVOICE PRINT FORMAT PARCEL = Parcel Sale InvoiceUSA_Format2.</summary>
        private static byte[] BuildMixSaleParcelUsaFormat2Pdf(
            MixSalePrintViewDto data,
            List<MixSalePrintItemDto> items,
            CompanyEmailSettings company,
            byte[]? logoBytes)
        {
            const int pageSize = 15;
            var pages = PaginateFixed(items, pageSize);
            int dec = company.AmountDecimals;
            var (_, amountHeader, totalAmount, finalTotal) = ResolveSaleTotals(data, items);

            int totalQty = items.Sum(i => i.Pcs > 0 ? i.Pcs : i.Qty);
            double totalWeight = items.Sum(i => i.Carats > 0 ? i.Carats : i.Weight);
            string trnDate = FormatDateSlash(data.TrnDate);
            string printedOn = FormatDateSlash(!string.IsNullOrWhiteSpace(data.RoundDate) ? data.RoundDate : DateTime.Now.ToString("MM/dd/yyyy", CultureInfo.InvariantCulture));
            string information = company.Information ?? string.Empty;
            string conditions = !string.IsNullOrWhiteSpace(company.SaleConditions) ? company.SaleConditions : FallbackMemoConditions;
            string footerText = string.IsNullOrWhiteSpace(company.CompanyFooter) ? "Powered by SoftOnCloud" : company.CompanyFooter;

            void RenderAddressBox(IContainer box, string legend)
            {
                box.Border(0.75f).BorderColor(Colors.Black).CornerRadius(8).Padding(8).MinHeight(68).Column(c =>
                {
                    c.Item().Text(legend).Bold().FontSize(8.5f);
                    c.Item().PaddingTop(3).Text(data.PartyName ?? "").FontSize(8.5f);
                    if (!string.IsNullOrWhiteSpace(data.AddressLine1)) c.Item().Text(data.AddressLine1).FontSize(7.8f);
                    if (!string.IsNullOrWhiteSpace(data.AddressLine2)) c.Item().Text(data.AddressLine2).FontSize(7.8f);
                    if (!string.IsNullOrWhiteSpace(data.AddressLine3)) c.Item().Text(data.AddressLine3).FontSize(7.8f);
                });
            }

            return Document.Create(container =>
            {
                for (int pageIdx = 0; pageIdx < pages.Count; pageIdx++)
                {
                    int idx = pageIdx;
                    var pageItems = pages[idx];
                    bool isLastPage = idx == pages.Count - 1;
                    int srNo = idx * pageSize;

                    container.Page(page =>
                    {
                        page.Size(PageSizes.Letter);
                        page.MarginHorizontal(20);
                        page.MarginVertical(18);
                        page.DefaultTextStyle(x => x.FontSize(8.2f).FontFamily("Lato"));

                        page.Content().Column(col =>
                        {
                            // Header: Logo + Company | INVOICE + Date/Memo#/Printed On
                            col.Item().Row(row =>
                            {
                                if (logoBytes != null && logoBytes.Length > 0)
                                    row.ConstantItem(66).PaddingRight(8).AlignTop().Image(logoBytes).FitArea();

                                row.RelativeItem(5).Column(c =>
                                {
                                    if (!string.IsNullOrWhiteSpace(company.CompanyName)) c.Item().Text(company.CompanyName).Bold().FontSize(11f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyAddress)) c.Item().Text(company.CompanyAddress).FontSize(8f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyAddress1)) c.Item().Text(company.CompanyAddress1).FontSize(8f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyAddress2)) c.Item().Text(company.CompanyAddress2).FontSize(8f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyPhone)) c.Item().PaddingTop(2).Text($"Tel:  {company.CompanyPhone}").FontSize(8f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyEmail)) c.Item().Text($"Email:  {company.CompanyEmail}").FontSize(8f);
                                });

                                row.RelativeItem(3.5f).Column(c =>
                                {
                                    c.Item().Text("INVOICE").Bold().FontSize(16);
                                    c.Item().PaddingTop(4).Table(t =>
                                    {
                                        t.ColumnsDefinition(cols => { cols.ConstantColumn(62); cols.RelativeColumn(); });
                                        t.Cell().PaddingVertical(1).Text("Date :").Bold().FontSize(8.2f);
                                        t.Cell().PaddingVertical(1).Text(trnDate).FontSize(8.2f);
                                        t.Cell().PaddingVertical(1).Text("Memo # :").Bold().FontSize(8.2f);
                                        t.Cell().PaddingVertical(1).Text(data.InvNo ?? "").FontSize(8.2f);
                                        t.Cell().PaddingVertical(1).Text("Printed On :").Bold().FontSize(8.2f);
                                        t.Cell().PaddingVertical(1).Text(printedOn).FontSize(8.2f);
                                    });
                                });
                            });

                            // Consigned To / Ship To
                            col.Item().PaddingTop(6).Row(row =>
                            {
                                row.RelativeItem().Element(e => RenderAddressBox(e, "Consigned To:"));
                                row.ConstantItem(14);
                                row.RelativeItem().Element(e => RenderAddressBox(e, "Ship To:"));
                            });

                            if (!string.IsNullOrWhiteSpace(information))
                                col.Item().PaddingVertical(5).Text(information).FontSize(7.2f).Justify();

                            // 5-col Meta table matching ParcelSaleUsaFormat2.js
                            col.Item().PaddingTop(3).PaddingBottom(5).Table(t =>
                            {
                                t.ColumnsDefinition(cols => { for (int i = 0; i < 5; i++) cols.RelativeColumn(); });
                                IContainer MTh(IContainer c) => c.Background("#BFBFBF").Border(0.75f).BorderColor(Colors.Black).Padding(3).AlignCenter();
                                IContainer MTd(IContainer c) => c.Border(0.75f).BorderColor(Colors.Black).Padding(3).MinHeight(14).AlignCenter();

                                foreach (var h in new[] { "CONTACT", "SALES PERSON", "CUST ORDER #", "SHIP VIA", "TRACKING #" })
                                    t.Cell().Element(MTh).Text(h).Bold().FontSize(7.2f);

                                t.Cell().Element(MTd).Text("");
                                t.Cell().Element(MTd).Text(data.SalesPersons ?? "").FontSize(7.5f);
                                t.Cell().Element(MTd).Text("");
                                t.Cell().Element(MTd).Text(data.ShipVia ?? "").FontSize(7.5f);
                                t.Cell().Element(MTd).Text(data.Tracking ?? "").FontSize(7.5f);
                            });

                            // 8-col Items Table matching ParcelSaleUsaFormat2.js
                            col.Item().Table(table =>
                            {
                                table.ColumnsDefinition(cols =>
                                {
                                    cols.RelativeColumn(5);   // Sr No
                                    cols.RelativeColumn(9);   // MemoNo
                                    cols.RelativeColumn(10);  // Stock #
                                    cols.RelativeColumn(7);   // QTY
                                    cols.RelativeColumn(10);  // WT.
                                    cols.RelativeColumn(28);  // DESCRIPTION
                                    cols.RelativeColumn(14);  // Price/Carat
                                    cols.RelativeColumn(17);  // Amount
                                });

                                IContainer Th(IContainer c) => c.Background("#BFBFBF").Border(0.75f).BorderColor(Colors.Black).Padding(3).AlignCenter().AlignMiddle();
                                IContainer Td(IContainer c) => c.Border(0.75f).BorderColor(Colors.Black).PaddingHorizontal(3).PaddingVertical(2.5f).MinHeight(15).AlignMiddle();
                                IContainer EmptyTd(IContainer c) => c.BorderLeft(0.75f).BorderRight(0.75f).BorderColor(Colors.Black).MinHeight(14);

                                table.Header(h =>
                                {
                                    foreach (var hdr in new[] { "Sr No", "MemoNo", "Stock #", "QTY", "WT.", "DESCRIPTION", "Price/Carat", amountHeader })
                                        h.Cell().Element(Th).Text(hdr).Bold().FontSize(7.5f);
                                });

                                foreach (var item in pageItems)
                                {
                                    srNo++;
                                    int pcs = item.Pcs > 0 ? item.Pcs : item.Qty;
                                    double wt = item.Carats > 0 ? item.Carats : item.Weight;
                                    double rate = item.Rate > 0 ? item.Rate : item.PricePerCarat;
                                    double amt = item.Amount > 0 ? item.Amount : item.MasterCurrencyAmount;

                                    table.Cell().Element(Td).AlignCenter().Text(srNo.ToString(CultureInfo.InvariantCulture)).FontSize(7.8f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.MemoNo ?? "").FontSize(7.8f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.Lotno ?? item.StockNo ?? "").FontSize(7.8f);
                                    table.Cell().Element(Td).AlignCenter().Text(pcs.ToString(CultureInfo.InvariantCulture)).FontSize(7.8f);
                                    table.Cell().Element(Td).AlignRight().Text(FormatCarat(wt, company.ParcelCaratFormat)).FontSize(7.8f);
                                    table.Cell().Element(Td).AlignLeft().Text(!string.IsNullOrWhiteSpace(item.ItemName) ? item.ItemName : (item.Description ?? "")).FontSize(7.8f);
                                    table.Cell().Element(Td).AlignRight().Text(FormatMoney(rate, dec)).FontSize(7.8f);
                                    table.Cell().Element(Td).AlignRight().Text(FormatMoney(amt, dec)).FontSize(7.8f);
                                }

                                int fillTo = isLastPage ? Math.Max(pageItems.Count, 10) : pageSize;
                                for (int i = pageItems.Count; i < fillTo; i++)
                                {
                                    for (int c = 0; c < 8; c++)
                                        table.Cell().Element(EmptyTd).Text("");
                                }

                                if (!isLastPage)
                                {
                                    table.Cell().ColumnSpan(8).BorderTop(0.75f).BorderColor(Colors.Black).Text("");
                                }
                                else
                                {
                                    table.Cell().Element(Td).Text("");
                                    table.Cell().Element(Td).Text("");
                                    table.Cell().Element(Td).Text("");
                                    table.Cell().Element(Td).AlignCenter().Text(totalQty.ToString(CultureInfo.InvariantCulture)).FontSize(8f);
                                    table.Cell().Element(Td).AlignRight().Text(FormatCarat(totalWeight, company.ParcelCaratFormat)).FontSize(8f);
                                    table.Cell().Element(Td).AlignLeft().Text("Terms: Due upon receipt").Bold().FontSize(7.8f);
                                    table.Cell().Element(Td).AlignLeft().Column(sc =>
                                    {
                                        sc.Item().Text("Sub Total").FontSize(7.8f);
                                        sc.Item().PaddingTop(2).Text("Charges").FontSize(7.8f);
                                        sc.Item().PaddingTop(2).Text("Discount").FontSize(7.8f);
                                        sc.Item().PaddingTop(3).Text("TOTAL").Bold().FontSize(9f);
                                    });
                                    table.Cell().Element(Td).AlignRight().Column(vc =>
                                    {
                                        vc.Item().AlignRight().Text(FormatMoney(totalAmount, dec)).FontSize(8f);
                                        vc.Item().PaddingTop(2).AlignRight().Text(data.Charges > 0 ? FormatMoney(data.Charges, dec) : " ").FontSize(8f);
                                        vc.Item().PaddingTop(2).AlignRight().Text(data.Discount > 0 ? FormatMoney(data.Discount, dec) : " ").FontSize(8f);
                                        vc.Item().PaddingTop(3).AlignRight().Text(FormatMoney(finalTotal, dec)).Bold().FontSize(9f);
                                    });
                                }
                            });

                            if (isLastPage)
                            {
                                bool hasBank = !string.IsNullOrWhiteSpace(data.bnm) || !string.IsNullOrWhiteSpace(data.BankAccNo)
                                               || !string.IsNullOrWhiteSpace(data.ABARoutingNumber) || !string.IsNullOrWhiteSpace(data.SwiftCode)
                                               || !string.IsNullOrWhiteSpace(data.ZelleID);
                                if (hasBank)
                                {
                                    col.Item().PaddingTop(8).Column(c =>
                                    {
                                        c.Item().Text("Payment Instruction:").Bold().FontSize(8.5f);
                                        if (!string.IsNullOrWhiteSpace(company.CompanyName)) c.Item().Text(company.CompanyName).FontSize(8f);
                                        if (!string.IsNullOrWhiteSpace(company.CompanyAddress)) c.Item().Text(company.CompanyAddress).FontSize(8f);
                                        c.Item().PaddingTop(3).Table(bt =>
                                        {
                                            bt.ColumnsDefinition(cols => { cols.ConstantColumn(105); cols.RelativeColumn(); });
                                            void BankRow(string k, string? v)
                                            {
                                                if (string.IsNullOrWhiteSpace(v)) return;
                                                bt.Cell().PaddingVertical(1).Text(k).Bold().FontSize(8f);
                                                bt.Cell().PaddingVertical(1).Text(v).Bold().FontSize(8f);
                                            }
                                            BankRow("Bank Name :", data.bnm);
                                            BankRow("Account No :", data.BankAccNo);
                                            BankRow("Routing Number :", data.ABARoutingNumber);
                                            BankRow("Swift Code :", data.SwiftCode);
                                            BankRow("ZELLE Id :", data.ZelleID);
                                        });
                                    });
                                }

                                col.Item().PaddingTop(12).Row(r =>
                                {
                                    r.AutoItem().Text("Signature:   ").FontSize(8.5f);
                                    r.ConstantItem(200).PaddingTop(10).LineHorizontal(0.75f).LineColor(Colors.Black);
                                });

                                if (!string.IsNullOrWhiteSpace(conditions))
                                    col.Item().PaddingTop(8).Text(conditions).FontSize(7.2f).Justify();
                            }
                        });

                        page.Footer().Row(r =>
                        {
                            RenderFooterText(r.RelativeItem().AlignLeft(), footerText, 8f);
                            r.RelativeItem().AlignRight().Text($"{idx + 1}").FontSize(8f);
                        });
                    });
                }
            }).GeneratePdf();
        }

        /// <summary>Matches React ParcelSaleUsaFormat.js — DEFAULT SALE INVOICE PRINT FORMAT PARCEL = Parcel Sale InvoiceUSA_Format / Format2.</summary>
        private static byte[] BuildMixSaleParcelUsaPdf(
            MixSalePrintViewDto data,
            List<MixSalePrintItemDto> items,
            CompanyEmailSettings company,
            byte[]? logoBytes)
        {
            const int pageSize = 22;
            var pages = PaginateFixed(items, pageSize);
            int dec = company.AmountDecimals;
            var (curSym, amountHeader, totalAmount, finalTotal) = ResolveSaleTotals(data, items);
            double totalWeight = items.Sum(i => i.Carats > 0 ? i.Carats : i.Weight);
            double adjAmt = data.Charges - data.Discount;

            string trnDate = FormatDateMmm(data.TrnDate);
            string dueDate = FormatDateMmm(data.DueDate);
            string printedOn = FormatDateMmm(!string.IsNullOrWhiteSpace(data.RoundDate) ? data.RoundDate : DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            string conditions = !string.IsNullOrWhiteSpace(company.SaleConditions) ? company.SaleConditions : company.MemoConditions;
            string footerText = string.IsNullOrWhiteSpace(company.CompanyFooter) ? "Powered by SoftOnCloud" : company.CompanyFooter;

            void RenderPartyBox(IContainer box, string title)
            {
                box.Border(1f).BorderColor("#A2A1A1").Column(c =>
                {
                    c.Item().Background("#BFBFBF").BorderBottom(0.75f).BorderColor("#A2A1A1").Padding(3).AlignCenter().Text(title).Bold().FontSize(9f);
                    c.Item().Padding(6).MinHeight(62).Column(p =>
                    {
                        p.Item().PaddingBottom(3).Text(data.PartyName ?? "-").Bold().FontSize(9.5f);
                        if (!string.IsNullOrWhiteSpace(data.AddressLine1)) p.Item().Text(data.AddressLine1).FontSize(8f);
                        if (!string.IsNullOrWhiteSpace(data.AddressLine2)) p.Item().Text(data.AddressLine2).FontSize(8f);
                        if (!string.IsNullOrWhiteSpace(data.AddressLine3)) p.Item().Text(data.AddressLine3).FontSize(8f);
                    });
                });
            }

            return Document.Create(container =>
            {
                for (int pageIdx = 0; pageIdx < pages.Count; pageIdx++)
                {
                    int idx = pageIdx;
                    var pageItems = pages[idx];
                    bool isLastPage = idx == pages.Count - 1;
                    int srNo = idx * pageSize;

                    container.Page(page =>
                    {
                        page.Size(PageSizes.Letter);
                        page.MarginHorizontal(22);
                        page.MarginVertical(18);
                        page.DefaultTextStyle(x => x.FontSize(8.5f).FontFamily("Lato"));

                        page.Content().Column(col =>
                        {
                            // Header: Logo + Company on left; INVOICE + bordered Date/Invoice#/Printed on table on right
                            col.Item().Row(row =>
                            {
                                row.RelativeItem(5.5f).Column(c =>
                                {
                                    if (logoBytes != null && logoBytes.Length > 0)
                                        c.Item().Width(80).MaxHeight(55).PaddingBottom(4).Image(logoBytes).FitArea();
                                    if (!string.IsNullOrWhiteSpace(company.CompanyName))
                                        c.Item().Text(company.CompanyName).Bold().FontSize(11f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyAddress))
                                        c.Item().Text(company.CompanyAddress).FontSize(8f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyAddress1))
                                        c.Item().Text(company.CompanyAddress1).FontSize(8f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyAddress2))
                                        c.Item().Text(company.CompanyAddress2).FontSize(8f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyPhone))
                                        c.Item().Text(t => { t.Span("Phone : ").Bold().FontSize(8f); t.Span(company.CompanyPhone).FontSize(8f); });
                                    if (!string.IsNullOrWhiteSpace(company.CompanyEmail))
                                        c.Item().Text(t => { t.Span("E-Mail : ").Bold().FontSize(8f); t.Span(company.CompanyEmail).FontSize(8f); });
                                });

                                row.RelativeItem(4.5f).AlignRight().Column(c =>
                                {
                                    c.Item().AlignRight().Text("INVOICE").Bold().FontSize(16);
                                    c.Item().PaddingTop(4).Table(t =>
                                    {
                                        t.ColumnsDefinition(cols => { cols.RelativeColumn(4.5f); cols.RelativeColumn(5.5f); });
                                        IContainer Lbl(IContainer x) => x.Border(1f).BorderColor("#A2A1A1").PaddingHorizontal(8).PaddingVertical(3.5f).AlignLeft();
                                        IContainer Val(IContainer x) => x.Border(1f).BorderColor("#A2A1A1").PaddingHorizontal(6).PaddingVertical(3.5f).AlignCenter();

                                        t.Cell().Element(Lbl).Text("Date").Bold().FontSize(8.5f);
                                        t.Cell().Element(Val).Text(trnDate).FontSize(8.5f);
                                        t.Cell().Element(Lbl).Text("Invoice #").Bold().FontSize(8.5f);
                                        t.Cell().Element(Val).Text(data.InvNo ?? "-").FontSize(8.5f);
                                        t.Cell().Element(Lbl).Text("Printed on").Bold().FontSize(8.5f);
                                        t.Cell().Element(Val).Text(printedOn).FontSize(8.5f);
                                    });
                                });
                            });

                            // Bill To / Ship To
                            col.Item().PaddingTop(8).Row(row =>
                            {
                                row.RelativeItem().Element(e => RenderPartyBox(e, "Bill To"));
                                row.ConstantItem(24);
                                row.RelativeItem().Element(e => RenderPartyBox(e, "Ship To"));
                            });

                            // 6-column Meta Table
                            col.Item().PaddingTop(8).Table(t =>
                            {
                                t.ColumnsDefinition(cols => { for (int i = 0; i < 6; i++) cols.RelativeColumn(); });
                                IContainer MTh(IContainer c) => c.Background("#BFBFBF").Border(1f).BorderColor("#A2A1A1").Padding(3).AlignCenter();
                                IContainer MTd(IContainer c) => c.Border(1f).BorderColor("#A2A1A1").Padding(3).MinHeight(18).AlignCenter().AlignMiddle();

                                foreach (var h in new[] { "Sales Person", "Terms", "Due Date", "Ship Via", "Ship Date", "Tracking No" })
                                    t.Cell().Element(MTh).Text(h).Bold().FontSize(7.5f);

                                t.Cell().Element(MTd).Text(data.SalesPersons ?? "").FontSize(7.8f);
                                t.Cell().Element(MTd).Text(data.DueDays > 0 ? $"{data.DueDays} Days" : "0").FontSize(7.8f);
                                t.Cell().Element(MTd).Text(dueDate).FontSize(7.8f);
                                t.Cell().Element(MTd).Text(data.ShipVia ?? "").FontSize(7.8f);
                                t.Cell().Element(MTd).Text("").FontSize(7.8f);
                                t.Cell().Element(MTd).Text(data.Tracking ?? "").FontSize(7.8f);
                            });

                            // 7-column Items Table matching ParcelSaleUsaFormat.js
                            col.Item().PaddingTop(6).Table(table =>
                            {
                                table.ColumnsDefinition(cols =>
                                {
                                    cols.ConstantColumn(32);    // Sr No
                                    cols.ConstantColumn(58);    // Memo No
                                    cols.RelativeColumn(3);     // ItemName
                                    cols.ConstantColumn(40);    // PCS
                                    cols.ConstantColumn(68);    // Carats/Qty
                                    cols.ConstantColumn(74);    // Price/Carat
                                    cols.ConstantColumn(86);    // Amount
                                });

                                IContainer Th(IContainer c) => c.Background("#D9D9D9").Border(0.75f).BorderColor("#999999").Padding(4).AlignCenter().AlignMiddle();
                                IContainer Td(IContainer c) => c.Border(0.6f).BorderColor("#999999").Padding(3.5f).MinHeight(16).AlignMiddle();

                                table.Header(h =>
                                {
                                    h.Cell().Element(Th).Text("Sr No").Bold().FontSize(7.8f);
                                    h.Cell().Element(Th).Text("Memo No").Bold().FontSize(7.8f);
                                    h.Cell().Element(Th).Text("ItemName").Bold().FontSize(7.8f);
                                    h.Cell().Element(Th).Text("PCS").Bold().FontSize(7.8f);
                                    h.Cell().Element(Th).Text("Carats/Qty").Bold().FontSize(7.8f);
                                    h.Cell().Element(Th).Text("Price/Carat").Bold().FontSize(7.8f);
                                    h.Cell().Element(Th).Text(amountHeader).Bold().FontSize(7.8f);
                                });

                                foreach (var item in pageItems)
                                {
                                    srNo++;
                                    int pcs = item.Pcs > 0 ? item.Pcs : item.Qty;
                                    double wt = item.Carats > 0 ? item.Carats : item.Weight;
                                    double rate = item.Rate > 0 ? item.Rate : item.PricePerCarat;
                                    double amt = item.Amount > 0 ? item.Amount : item.MasterCurrencyAmount;
                                    string desc = !string.IsNullOrWhiteSpace(item.ItemName) ? item.ItemName : (item.Description ?? item.Lotno ?? "-");

                                    table.Cell().Element(Td).AlignCenter().Text(srNo.ToString(CultureInfo.InvariantCulture)).FontSize(8f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.MemoNo ?? "").FontSize(8f);
                                    table.Cell().Element(Td).AlignLeft().Text(desc).FontSize(8f);
                                    table.Cell().Element(Td).AlignCenter().Text(pcs == 0 ? "-" : pcs.ToString(CultureInfo.InvariantCulture)).FontSize(8f);
                                    table.Cell().Element(Td).AlignRight().Text(FormatCarat(wt, company.ParcelCaratFormat)).FontSize(8f);
                                    table.Cell().Element(Td).AlignRight().Text(FormatMoney(rate, dec)).FontSize(8f);
                                    table.Cell().Element(Td).AlignRight().Text(FormatMoney(amt, dec)).FontSize(8f);
                                }

                                if (isLastPage)
                                {
                                    table.Cell().ColumnSpan(4).Element(Td).AlignLeft().PaddingLeft(6).Text("Total Carats :").Bold().FontSize(8.5f);
                                    table.Cell().Element(Td).AlignRight().Text(FormatCarat(totalWeight, company.ParcelCaratFormat)).Bold().FontSize(9f);
                                    table.Cell().Element(Td).AlignCenter().Text($"{(string.IsNullOrWhiteSpace(curSym) ? "Total" : curSym)} :").Bold().FontSize(8f);
                                    table.Cell().Element(Td).AlignRight().Text(FormatMoney(totalAmount, dec)).Bold().FontSize(9f);

                                    table.Cell().ColumnSpan(6).Element(Td).Text("");
                                    table.Cell().Element(Td).Row(r =>
                                    {
                                        r.RelativeItem().AlignLeft().Text("+/- Amt").Bold().FontSize(7.2f);
                                        r.RelativeItem().AlignRight().Text(FormatMoney(adjAmt, dec)).Bold().FontSize(8f);
                                    });

                                    table.Cell().ColumnSpan(6).Element(Td).Text("");
                                    table.Cell().Element(Td).AlignRight().Text(FormatMoney(finalTotal, dec)).Bold().FontSize(9.5f);
                                }
                            });

                            if (isLastPage)
                            {
                                // Payment Instruction + Signature
                                col.Item().PaddingTop(18).Row(r =>
                                {
                                    r.RelativeItem(6).Column(c =>
                                    {
                                        bool hasBank = !string.IsNullOrWhiteSpace(data.bnm) || !string.IsNullOrWhiteSpace(data.BankAccNo)
                                                       || !string.IsNullOrWhiteSpace(data.ABARoutingNumber) || !string.IsNullOrWhiteSpace(data.SwiftCode)
                                                       || !string.IsNullOrWhiteSpace(data.ZelleID);
                                        if (hasBank)
                                        {
                                            c.Item().PaddingBottom(4).Text("Payment Instruction:").Bold().FontSize(9.5f);
                                            c.Item().Table(bt =>
                                            {
                                                bt.ColumnsDefinition(cols => { cols.ConstantColumn(115); cols.RelativeColumn(); });
                                                void BankRow(string k, string? v)
                                                {
                                                    if (string.IsNullOrWhiteSpace(v)) return;
                                                    bt.Cell().PaddingVertical(1).Text(k).Bold().FontSize(8f);
                                                    bt.Cell().PaddingVertical(1).Text(v).FontSize(8f);
                                                }
                                                BankRow("Bank Name :", data.bnm);
                                                BankRow("Account No :", data.BankAccNo);
                                                BankRow("ABA Routing Number :", data.ABARoutingNumber);
                                                BankRow("Swift Code :", data.SwiftCode);
                                                BankRow("ZELLE Id :", data.ZelleID);
                                            });
                                        }
                                    });

                                    r.RelativeItem(4).AlignBottom().AlignRight().Column(c =>
                                    {
                                        c.Item().AlignRight().Text("Signature   ______________________").Bold().FontSize(9.5f);
                                    });
                                });

                                if (!string.IsNullOrWhiteSpace(conditions))
                                    col.Item().PaddingTop(12).Text(conditions).FontSize(7.2f).Justify();
                            }
                        });

                        page.Footer().Row(r =>
                        {
                            RenderFooterText(r.RelativeItem().AlignLeft(), footerText, 8f);
                            r.RelativeItem().AlignRight().Text($"{idx + 1} / {pages.Count}").FontSize(8.5f);
                        });
                    });
                }
            }).GeneratePdf();
        }

        /// <summary>Matches React MixSalePrintUsaFormat.js — GENERAL INVOICE (or Mix Sale Dubai Single Fomat when includeSizeColumn=true).</summary>
        private static byte[] BuildMixSaleGeneralUsaPdf(
            MixSalePrintViewDto data,
            List<MixSalePrintItemDto> items,
            CompanyEmailSettings company,
            byte[]? logoBytes,
            bool includeSizeColumn = false)
        {
            const int pageSize = 20;
            var pages = PaginateFixed(items, pageSize);
            int dec = company.AmountDecimals;
            var (_, amountHeader, totalAmount, finalTotal) = ResolveSaleTotals(data, items);

            int totalQty = items.Sum(i => i.Pcs > 0 ? i.Pcs : i.Qty);
            double totalWeight = items.Sum(i => i.Carats > 0 ? i.Carats : i.Weight);
            double totalTdc = items.Sum(i => i.TotalDiamondCarat ?? 0);
            double avgPrice = totalWeight > 0 ? totalAmount / totalWeight : 0;

            string trnDate = FormatDateSlash(data.TrnDate);
            string printedOn = FormatDateSlash(!string.IsNullOrWhiteSpace(data.RoundDate) ? data.RoundDate : DateTime.Now.ToString("MM/dd/yyyy", CultureInfo.InvariantCulture));
            string conditions = !string.IsNullOrWhiteSpace(company.SaleConditions) ? company.SaleConditions : company.MemoConditions;
            string footerText = string.IsNullOrWhiteSpace(company.CompanyFooter) ? "Powered by SoftOnCloud" : company.CompanyFooter;

            void RenderAddressBox(IContainer box, string legend)
            {
                box.Border(0.75f).BorderColor(Colors.Black).CornerRadius(8).Padding(8).MinHeight(68).Column(c =>
                {
                    c.Item().Text(legend).Bold().FontSize(8.5f);
                    c.Item().PaddingTop(3).Text(data.PartyName ?? "").FontSize(8.5f);
                    if (!string.IsNullOrWhiteSpace(data.AddressLine1)) c.Item().Text(data.AddressLine1).FontSize(7.8f);
                    if (!string.IsNullOrWhiteSpace(data.AddressLine2)) c.Item().Text(data.AddressLine2).FontSize(7.8f);
                    if (!string.IsNullOrWhiteSpace(data.AddressLine3)) c.Item().Text(data.AddressLine3).FontSize(7.8f);
                });
            }

            return Document.Create(container =>
            {
                for (int pageIdx = 0; pageIdx < pages.Count; pageIdx++)
                {
                    int idx = pageIdx;
                    var pageItems = pages[idx];
                    bool isLastPage = idx == pages.Count - 1;
                    int srNo = idx * pageSize;

                    container.Page(page =>
                    {
                        page.Size(PageSizes.Letter);
                        page.MarginHorizontal(20);
                        page.MarginVertical(18);
                        page.DefaultTextStyle(x => x.FontSize(8.2f).FontFamily("Lato"));

                        page.Content().Column(col =>
                        {
                            col.Item().Row(row =>
                            {
                                if (logoBytes != null && logoBytes.Length > 0)
                                    row.ConstantItem(66).PaddingRight(8).AlignTop().Image(logoBytes).FitArea();

                                row.RelativeItem(5).Column(c =>
                                {
                                    if (!string.IsNullOrWhiteSpace(company.CompanyName)) c.Item().Text(company.CompanyName).Bold().FontSize(11f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyAddress)) c.Item().Text(company.CompanyAddress).FontSize(8f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyAddress1)) c.Item().Text(company.CompanyAddress1).FontSize(8f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyAddress2)) c.Item().Text(company.CompanyAddress2).FontSize(8f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyPhone)) c.Item().PaddingTop(2).Text($"Tel:  {company.CompanyPhone}").FontSize(8f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyEmail)) c.Item().Text($"Email:  {company.CompanyEmail}").FontSize(8f);
                                });

                                row.RelativeItem(3.5f).Column(c =>
                                {
                                    c.Item().Text(includeSizeColumn ? "INVOICE" : "GENERAL INVOICE").Bold().FontSize(15);
                                    c.Item().PaddingTop(4).Table(t =>
                                    {
                                        t.ColumnsDefinition(cols => { cols.ConstantColumn(62); cols.RelativeColumn(); });
                                        t.Cell().PaddingVertical(1).Text("Date :").Bold().FontSize(8.2f);
                                        t.Cell().PaddingVertical(1).Text(trnDate).FontSize(8.2f);
                                        t.Cell().PaddingVertical(1).Text("Memo # :").Bold().FontSize(8.2f);
                                        t.Cell().PaddingVertical(1).Text(data.InvNo ?? "").FontSize(8.2f);
                                        t.Cell().PaddingVertical(1).Text("Printed On :").Bold().FontSize(8.2f);
                                        t.Cell().PaddingVertical(1).Text(printedOn).FontSize(8.2f);
                                    });
                                });
                            });

                            col.Item().PaddingTop(6).Row(row =>
                            {
                                row.RelativeItem().Element(e => RenderAddressBox(e, "Bill To:"));
                                row.ConstantItem(14);
                                row.RelativeItem().Element(e => RenderAddressBox(e, "Ship To:"));
                            });

                            if (!string.IsNullOrWhiteSpace(company.Information))
                                col.Item().PaddingVertical(4).Text(company.Information).FontSize(7f).Justify();

                            // 5-col Meta table
                            col.Item().PaddingTop(3).PaddingBottom(5).Table(t =>
                            {
                                t.ColumnsDefinition(cols => { for (int i = 0; i < 5; i++) cols.RelativeColumn(); });
                                IContainer MTh(IContainer c) => c.Background("#BFBFBF").Border(0.75f).BorderColor(Colors.Black).Padding(3).AlignCenter();
                                IContainer MTd(IContainer c) => c.Border(0.75f).BorderColor(Colors.Black).Padding(3).MinHeight(14).AlignCenter();

                                foreach (var h in new[] { "DESC", "SALES PERSON", "CUST ORDER #", "SHIP VIA", "TRACKING #" })
                                    t.Cell().Element(MTh).Text(h).Bold().FontSize(7.2f);

                                t.Cell().Element(MTd).AlignLeft().Text(data.InvDisc ?? "").FontSize(7.5f);
                                t.Cell().Element(MTd).Text(data.SalesPersons ?? "").FontSize(7.5f);
                                t.Cell().Element(MTd).Text("");
                                t.Cell().Element(MTd).Text(data.ShipVia ?? "").FontSize(7.5f);
                                t.Cell().Element(MTd).Text(data.Tracking ?? "").FontSize(7.5f);
                            });

                            // Items Table matching MixSalePrintUsaFormat.js (10-col standard, 7-col when includeSizeColumn=true)
                            col.Item().Table(table =>
                            {
                                table.ColumnsDefinition(cols =>
                                {
                                    if (includeSizeColumn)
                                    {
                                        cols.RelativeColumn(6f);   // Sr No
                                        cols.RelativeColumn(32f);  // Description
                                        cols.RelativeColumn(14f);  // Size
                                        cols.RelativeColumn(8f);   // Pcs
                                        cols.RelativeColumn(12f);  // Carats
                                        cols.RelativeColumn(12f);  // Rate
                                        cols.RelativeColumn(16f);  // Amount ($)
                                    }
                                    else
                                    {
                                        cols.RelativeColumn(5.5f);  // Sr No
                                        cols.RelativeColumn(5.5f);  // ITEM
                                        cols.RelativeColumn(8f);    // MemoNo
                                        cols.RelativeColumn(17.5f); // Stock #
                                        cols.RelativeColumn(4.5f);  // QTY
                                        cols.RelativeColumn(7.5f);  // WT.
                                        cols.RelativeColumn(5.5f);  // TDC
                                        cols.RelativeColumn(22f);   // DESCRIPTION
                                        cols.RelativeColumn(11.5f); // Price/Carat
                                        cols.RelativeColumn(12.5f); // Amount
                                    }
                                });

                                IContainer Th(IContainer c) => c.Background("#BFBFBF").Border(0.75f).BorderColor(Colors.Black).Padding(3.5f).AlignCenter().AlignMiddle();
                                IContainer Td(IContainer c) => c.BorderLeft(0.75f).BorderRight(0.75f).BorderColor(Colors.Black).PaddingHorizontal(3).PaddingVertical(4).MinHeight(30).AlignMiddle();
                                IContainer TdFull(IContainer c) => c.Border(0.75f).BorderColor(Colors.Black).PaddingHorizontal(3).PaddingVertical(3).AlignTop();

                                table.Header(h =>
                                {
                                    var hdrs = includeSizeColumn
                                        ? new[] { "SR NO", "DESCRIPTION", "SIZE", "PCS", "CARATS", "RATE", amountHeader }
                                        : new[] { "Sr No", "ITEM", "MemoNo", "Stock #", "QTY", "WT.", "TDC", "DESCRIPTION", "Price/Carat", amountHeader };
                                    foreach (var hdr in hdrs)
                                        h.Cell().Element(Th).Text(hdr).Bold().FontSize(7.4f);
                                });

                                foreach (var item in pageItems)
                                {
                                    srNo++;
                                    int pcs = item.Pcs > 0 ? item.Pcs : item.Qty;
                                    double wt = item.Carats > 0 ? item.Carats : item.Weight;
                                    double rate = item.PricePerCarat > 0 ? item.PricePerCarat : item.Rate;
                                    double amt = item.Amount > 0 ? item.Amount : item.MasterCurrencyAmount;

                                    if (includeSizeColumn)
                                    {
                                        table.Cell().Element(Td).AlignCenter().Text(srNo.ToString(CultureInfo.InvariantCulture)).FontSize(7.6f);
                                        table.Cell().Element(Td).AlignLeft().Text(!string.IsNullOrWhiteSpace(item.ItemName) ? item.ItemName : (item.Description ?? "")).FontSize(7.6f);
                                        table.Cell().Element(Td).AlignCenter().Text(Dia_CoreAPI.Utilities.MixPrintSizeHelper.FirstNonEmpty(item.Size, item.SizeId, item.SieveId) ?? "").FontSize(7.6f);
                                        table.Cell().Element(Td).AlignCenter().Text(pcs.ToString(CultureInfo.InvariantCulture)).FontSize(7.6f);
                                        table.Cell().Element(Td).AlignRight().Text(FormatCarat(wt, company.ParcelCaratFormat)).FontSize(7.6f);
                                        table.Cell().Element(Td).AlignRight().Text(FormatMoney(rate, dec)).FontSize(7.6f);
                                        table.Cell().Element(Td).AlignRight().Text(FormatMoney(amt, dec)).FontSize(7.6f);
                                    }
                                    else
                                    {
                                        table.Cell().Element(Td).AlignCenter().Text(srNo.ToString(CultureInfo.InvariantCulture)).FontSize(7.6f);
                                        table.Cell().Element(Td).AlignCenter().Element(imgCell =>
                                        {
                                            if (item.ImageFullPath != null && item.ImageFullPath.Length > 0)
                                            {
                                                try { imgCell.MaxWidth(36).MaxHeight(26).Image(item.ImageFullPath).FitArea(); }
                                                catch { imgCell.Text(""); }
                                            }
                                            else
                                            {
                                                imgCell.Text("");
                                            }
                                        });
                                        table.Cell().Element(Td).AlignCenter().Text(item.MemoNo ?? "").FontSize(7.6f);
                                        table.Cell().Element(Td).AlignLeft().Text(item.Lotno ?? item.StockNo ?? "").FontSize(7.6f);
                                        table.Cell().Element(Td).AlignCenter().Text(pcs.ToString(CultureInfo.InvariantCulture)).FontSize(7.6f);
                                        table.Cell().Element(Td).AlignRight().Text(FormatCarat(wt, company.ParcelCaratFormat)).FontSize(7.6f);
                                        table.Cell().Element(Td).AlignRight().Text(item.TotalDiamondCarat.HasValue ? FormatCarat(item.TotalDiamondCarat.Value, company.ParcelCaratFormat) : "").FontSize(7.6f);
                                        table.Cell().Element(Td).AlignLeft().Text(!string.IsNullOrWhiteSpace(item.ItemName) ? item.ItemName : (item.Description ?? "")).FontSize(7.6f);
                                        table.Cell().Element(Td).AlignRight().Text(FormatMoney(rate, dec)).FontSize(7.6f);
                                        table.Cell().Element(Td).AlignRight().Text(FormatMoney(amt, dec)).FontSize(7.6f);
                                    }
                                }

                                if (!isLastPage)
                                {
                                    table.Cell().ColumnSpan((uint)(includeSizeColumn ? 7 : 10)).BorderTop(0.75f).BorderColor(Colors.Black).Text("");
                                }
                                else if (includeSizeColumn)
                                {
                                    table.Cell().ColumnSpan(3).Element(TdFull).AlignCenter().Text("TOTAL").Bold().FontSize(8f);
                                    table.Cell().Element(TdFull).AlignCenter().Text(totalQty.ToString(CultureInfo.InvariantCulture)).Bold().FontSize(8f);
                                    table.Cell().Element(TdFull).AlignRight().Text(FormatCarat(totalWeight, company.ParcelCaratFormat)).Bold().FontSize(8f);
                                    table.Cell().Element(TdFull).AlignRight().Text(FormatMoney(avgPrice, dec)).Bold().FontSize(8f);
                                    table.Cell().Element(TdFull).AlignRight().Text(FormatMoney(totalAmount, dec)).Bold().FontSize(8f);

                                    if (data.Charges > 0 || data.Discount > 0)
                                    {
                                        table.Cell().ColumnSpan(5).Element(TdFull).AlignLeft().Text("Terms: Due upon receipt").Bold().FontSize(7.8f);
                                        table.Cell().Element(TdFull).AlignRight().Column(sc =>
                                        {
                                            sc.Item().AlignRight().Text("Sub Total").FontSize(7.8f);
                                            sc.Item().PaddingTop(2).AlignRight().Text("Charges").FontSize(7.8f);
                                            sc.Item().PaddingTop(2).AlignRight().Text("Discount").FontSize(7.8f);
                                            sc.Item().PaddingTop(3).AlignRight().Text("TOTAL").Bold().FontSize(8.8f);
                                        });
                                        table.Cell().Element(TdFull).AlignRight().Column(vc =>
                                        {
                                            vc.Item().AlignRight().Text(FormatMoney(totalAmount, dec)).FontSize(8f);
                                            vc.Item().PaddingTop(2).AlignRight().Text(data.Charges > 0 ? FormatMoney(data.Charges, dec) : " ").FontSize(8f);
                                            vc.Item().PaddingTop(2).AlignRight().Text(data.Discount > 0 ? FormatMoney(data.Discount, dec) : " ").FontSize(8f);
                                            vc.Item().PaddingTop(3).AlignRight().Text(FormatMoney(finalTotal, dec)).Bold().FontSize(8.8f);
                                        });
                                    }
                                }
                                else
                                {
                                    table.Cell().Element(TdFull).Text("");
                                    table.Cell().Element(TdFull).Text("");
                                    table.Cell().Element(TdFull).Text("");
                                    table.Cell().Element(TdFull).Text("");
                                    table.Cell().Element(TdFull).AlignRight().Text(totalQty.ToString(CultureInfo.InvariantCulture)).FontSize(8f);
                                    table.Cell().Element(TdFull).AlignRight().Text(FormatCarat(totalWeight, company.ParcelCaratFormat)).FontSize(8f);
                                    table.Cell().Element(TdFull).AlignRight().Text(FormatCarat(totalTdc, company.ParcelCaratFormat)).FontSize(8f);
                                    table.Cell().Element(TdFull).AlignLeft().Column(tc =>
                                    {
                                        tc.Item().Text("Terms: Due upon receipt").Bold().FontSize(7.8f);
                                        tc.Item().PaddingTop(3).Text($"Avg Price : {FormatMoney(avgPrice, dec)} per Carat").Bold().FontSize(7.8f);
                                    });
                                    table.Cell().Element(TdFull).AlignRight().Column(sc =>
                                    {
                                        sc.Item().AlignRight().Text("Sub Total").FontSize(7.8f);
                                        sc.Item().PaddingTop(2).AlignRight().Text("Charges").FontSize(7.8f);
                                        sc.Item().PaddingTop(2).AlignRight().Text("Discount").FontSize(7.8f);
                                        sc.Item().PaddingTop(3).AlignRight().Text("TOTAL").Bold().FontSize(9f);
                                    });
                                    table.Cell().Element(TdFull).AlignRight().Column(vc =>
                                    {
                                        vc.Item().AlignRight().Text(FormatMoney(totalAmount, dec)).FontSize(8f);
                                        vc.Item().PaddingTop(2).AlignRight().Text(data.Charges > 0 ? FormatMoney(data.Charges, dec) : " ").FontSize(8f);
                                        vc.Item().PaddingTop(2).AlignRight().Text(data.Discount > 0 ? FormatMoney(data.Discount, dec) : " ").FontSize(8f);
                                        vc.Item().PaddingTop(3).AlignRight().Text(FormatMoney(finalTotal, dec)).Bold().FontSize(9f);
                                    });
                                }
                            });

                            if (isLastPage)
                            {
                                col.Item().PaddingTop(10).Column(c =>
                                {
                                    if (!string.IsNullOrWhiteSpace(data.InvFeesDescription))
                                        c.Item().PaddingBottom(4).Text(data.InvFeesDescription).Bold().FontColor(Colors.Red.Medium).FontSize(8f);

                                    bool hasBank = !string.IsNullOrWhiteSpace(data.bnm) || !string.IsNullOrWhiteSpace(data.BankAccNo)
                                                   || !string.IsNullOrWhiteSpace(data.ABARoutingNumber) || !string.IsNullOrWhiteSpace(data.SwiftCode)
                                                   || !string.IsNullOrWhiteSpace(data.ZelleID);
                                    if (hasBank)
                                    {
                                        c.Item().Text("Payment Instruction:").Bold().FontSize(8.5f);
                                        if (!string.IsNullOrWhiteSpace(company.CompanyName)) c.Item().Text(company.CompanyName).FontSize(8f);
                                        if (!string.IsNullOrWhiteSpace(company.CompanyAddress)) c.Item().Text(company.CompanyAddress).FontSize(8f);
                                        c.Item().PaddingTop(3).Table(bt =>
                                        {
                                            bt.ColumnsDefinition(cols => { cols.ConstantColumn(105); cols.RelativeColumn(); });
                                            void BankRow(string k, string? v)
                                            {
                                                if (string.IsNullOrWhiteSpace(v)) return;
                                                bt.Cell().PaddingVertical(1).Text(k).Bold().FontSize(8f);
                                                bt.Cell().PaddingVertical(1).Text(v).Bold().FontSize(8f);
                                            }
                                            BankRow("Bank Name :", data.bnm);
                                            BankRow("Account No :", data.BankAccNo);
                                            BankRow("Routing Number :", data.ABARoutingNumber);
                                            BankRow("Swift Code :", data.SwiftCode);
                                            BankRow("ZELLE Id :", data.ZelleID);
                                        });
                                    }
                                });

                                col.Item().PaddingTop(14).Row(r =>
                                {
                                    r.AutoItem().Text("Signature:   ").FontSize(8.5f);
                                    r.ConstantItem(200).PaddingTop(10).LineHorizontal(0.75f).LineColor(Colors.Black);
                                });

                                if (!string.IsNullOrWhiteSpace(conditions))
                                    col.Item().PaddingTop(8).Text(conditions).FontSize(7.2f).Justify();
                            }
                        });

                        page.Footer().Row(r =>
                        {
                            RenderFooterText(r.RelativeItem().AlignLeft(), footerText, 8f);
                            r.RelativeItem().AlignRight().Text($"{idx + 1} / {pages.Count}").FontSize(8f);
                        });
                    });
                }
            }).GeneratePdf();
        }

        /// <summary>Matches React ParcelSaleDubaiLocalFormat.js — TAX INVOICE.</summary>
        private static byte[] BuildMixSaleDubaiPdf(
            MixSalePrintViewDto data,
            List<MixSalePrintItemDto> items,
            CompanyEmailSettings company,
            byte[]? logoBytes)
        {
            const int pageSize = 20;
            var pages = PaginateFixed(items, pageSize);
            int dec = company.AmountDecimals;
            var (_, amountHeader, totalAmount, finalTotal) = ResolveSaleTotals(data, items);
            double totalWeight = items.Sum(i => i.Carats > 0 ? i.Carats : i.Weight);
            int totalQty = items.Sum(i => i.Pcs > 0 ? i.Pcs : i.Qty);
            string conditions = !string.IsNullOrWhiteSpace(company.SaleConditions) ? company.SaleConditions : FallbackMemoConditions;
            string footerText = string.IsNullOrWhiteSpace(company.CompanyFooter) ? "Powered by SoftOnCloud" : company.CompanyFooter;

            return Document.Create(container =>
            {
                for (int pageIdx = 0; pageIdx < pages.Count; pageIdx++)
                {
                    int idx = pageIdx;
                    var pageItems = pages[idx];
                    bool isLastPage = idx == pages.Count - 1;
                    int srNo = idx * pageSize;

                    container.Page(page =>
                    {
                        page.Size(PageSizes.Letter);
                        page.MarginHorizontal(22);
                        page.MarginVertical(18);
                        page.DefaultTextStyle(x => x.FontSize(8.5f).FontFamily("Lato"));

                        page.Content().Column(col =>
                        {
                            col.Item().Row(row =>
                            {
                                if (logoBytes != null && logoBytes.Length > 0)
                                    row.ConstantItem(78).PaddingRight(8).AlignMiddle().Image(logoBytes).FitArea();

                                row.RelativeItem(5).Column(c =>
                                {
                                    if (!string.IsNullOrWhiteSpace(company.CompanyName)) c.Item().Text(company.CompanyName).Bold().FontSize(14);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyAddress)) c.Item().Text(company.CompanyAddress).FontSize(8.2f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyAddress1)) c.Item().Text(company.CompanyAddress1).FontSize(8.2f);
                                });

                                row.RelativeItem(3.5f).Column(c =>
                                {
                                    if (!string.IsNullOrWhiteSpace(company.CompanyPhone)) c.Item().Text($"Tel : {company.CompanyPhone}").Bold().FontSize(8f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyEmail)) c.Item().Text($"Email : {company.CompanyEmail}").Bold().FontSize(8f);
                                });
                            });

                            col.Item().PaddingVertical(6).Background(Colors.Black).PaddingVertical(3).AlignCenter()
                                .Text("Diamond & Diamond Studded Jewellery Exporters, Importers & Manufacturers")
                                .Bold().FontSize(8.5f).FontColor(Colors.White);

                            col.Item().AlignCenter().PaddingBottom(4).Text("TAX INVOICE").Bold().FontSize(11);

                            col.Item().PaddingBottom(6).Row(row =>
                            {
                                row.RelativeItem(6).Column(c =>
                                {
                                    c.Item().Text(t => { t.Span("Invoice No : ").FontSize(8.2f); t.Span(data.InvNo ?? "-").Bold().FontSize(8.2f); });
                                    c.Item().Text(t => { t.Span("To : ").FontSize(8.2f); t.Span(data.PartyName ?? "-").Bold().FontSize(8.2f); });
                                    var addr = string.Join(", ", new[] { data.AddressLine1, data.AddressLine2, data.AddressLine3 }.Where(s => !string.IsNullOrWhiteSpace(s)));
                                    if (!string.IsNullOrWhiteSpace(addr))
                                        c.Item().Text(t => { t.Span("Address : ").FontSize(8.2f); t.Span(addr).Bold().FontSize(8.2f); });
                                });
                                row.RelativeItem(4).Column(c =>
                                {
                                    c.Item().Text(t => { t.Span("Invoice Date : ").FontSize(8.2f); t.Span(FormatDateMmm(data.TrnDate)).Bold().FontSize(8.2f); });
                                    c.Item().Text(t => { t.Span("Terms : ").FontSize(8.2f); t.Span(data.DueDays > 0 ? $"{data.DueDays} Days" : "0").Bold().FontSize(8.2f); });
                                    c.Item().Text(t => { t.Span("Due Date : ").FontSize(8.2f); t.Span(FormatDateMmm(data.DueDate)).Bold().FontSize(8.2f); });
                                });
                            });

                            col.Item().Table(table =>
                            {
                                table.ColumnsDefinition(cols =>
                                {
                                    cols.ConstantColumn(30);
                                    cols.ConstantColumn(75);
                                    cols.RelativeColumn(3);
                                    cols.ConstantColumn(42);
                                    cols.ConstantColumn(65);
                                    cols.ConstantColumn(75);
                                    cols.ConstantColumn(85);
                                });

                                IContainer Th(IContainer c) => c.Background("#C0C0C0").Border(1f).BorderColor("#454545").Padding(3.5f).AlignCenter().AlignMiddle();
                                IContainer Td(IContainer c) => c.Border(0.75f).BorderColor("#454545").Padding(3.5f).AlignMiddle();

                                table.Header(h =>
                                {
                                    foreach (var hdr in new[] { "Sr", "Lot No", "Description", "Pcs", "Carats", "Rate", amountHeader })
                                        h.Cell().Element(Th).Text(hdr).Bold().FontSize(8f);
                                });

                                foreach (var item in pageItems)
                                {
                                    srNo++;
                                    int pcs = item.Pcs > 0 ? item.Pcs : item.Qty;
                                    double wt = item.Carats > 0 ? item.Carats : item.Weight;
                                    double rate = item.Rate > 0 ? item.Rate : item.PricePerCarat;
                                    double amt = item.Amount > 0 ? item.Amount : item.MasterCurrencyAmount;

                                    table.Cell().Element(Td).AlignCenter().Text(srNo.ToString(CultureInfo.InvariantCulture)).FontSize(8f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.Lotno ?? item.StockNo ?? "-").FontSize(8f);
                                    table.Cell().Element(Td).AlignLeft().Text(!string.IsNullOrWhiteSpace(item.Description) ? item.Description : (item.ItemName ?? "-")).FontSize(8f);
                                    table.Cell().Element(Td).AlignRight().Text(pcs.ToString(CultureInfo.InvariantCulture)).FontSize(8f);
                                    table.Cell().Element(Td).AlignRight().Text(FormatCarat(wt, company.ParcelCaratFormat)).FontSize(8f);
                                    table.Cell().Element(Td).AlignRight().Text(FormatMoney(rate, dec)).FontSize(8f);
                                    table.Cell().Element(Td).AlignRight().Text(FormatMoney(amt, dec)).FontSize(8f);
                                }

                                if (isLastPage)
                                {
                                    table.Cell().ColumnSpan(3).Element(Td).AlignRight().Text("TOTAL").Bold().FontSize(8.5f);
                                    table.Cell().Element(Td).AlignRight().Text(totalQty.ToString(CultureInfo.InvariantCulture)).Bold().FontSize(8.5f);
                                    table.Cell().Element(Td).AlignRight().Text(FormatCarat(totalWeight, company.ParcelCaratFormat)).Bold().FontSize(8.5f);
                                    table.Cell().Element(Td).AlignRight().Text(totalWeight > 0 ? FormatMoney(totalAmount / totalWeight, dec) : "0.00").Bold().FontSize(8.5f);
                                    table.Cell().Element(Td).AlignRight().Text(FormatMoney(finalTotal, dec)).Bold().FontSize(8.5f);
                                }
                            });

                            if (isLastPage)
                            {
                                col.Item().PaddingTop(10).Text(conditions).FontSize(7.2f).Justify();
                                col.Item().PaddingTop(24).Row(r =>
                                {
                                    r.RelativeItem().Column(c =>
                                    {
                                        c.Item().Width(160).LineHorizontal(0.75f).LineColor(Colors.Black);
                                        c.Item().PaddingTop(3).Text("Receiver's Signature").FontSize(8f);
                                    });
                                    r.RelativeItem().AlignRight().Column(c =>
                                    {
                                        c.Item().AlignRight().Width(160).LineHorizontal(0.75f).LineColor(Colors.Black);
                                        c.Item().PaddingTop(3).AlignRight().Text($"For {company.CompanyName}").Bold().FontSize(8f);
                                    });
                                });
                            }
                        });

                        page.Footer().Row(r =>
                        {
                            RenderFooterText(r.RelativeItem().AlignLeft(), footerText, 8f);
                            r.RelativeItem().AlignRight().Text($"{idx + 1} / {pages.Count}").FontSize(8f);
                        });
                    });
                }
            }).GeneratePdf();
        }

        // =========================================================================
        // SOLITAIRE HELPERS
        // =========================================================================
        private static string FormatFixed(double value, int decimals) =>
            value.ToString($"F{Math.Clamp(decimals, 0, 4)}", CultureInfo.InvariantCulture);

        private static string CalcDueDate(string? trnDate, short dueDays, Func<string?, string> formatter)
        {
            if (string.IsNullOrWhiteSpace(trnDate)) return string.Empty;
            if (DateTime.TryParse(trnDate, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt)
                || DateTime.TryParse(trnDate, out dt))
            {
                return formatter(dt.AddDays(dueDays).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            }
            return string.Empty;
        }

        private static string FormatBack(string? back)
        {
            if (string.IsNullOrWhiteSpace(back)) return "0.00";
            if (double.TryParse(back.Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out var val))
                return val.ToString("N2", CultureInfo.InvariantCulture);
            return back.Trim();
        }

        private static string BuildSolitaireDescription(
            string? description,
            string? stockNo,
            string? shape,
            string? color,
            string? clarity,
            string? cut,
            string? polish,
            string? sym,
            string? fl,
            string? lab,
            string? certNo)
        {
            if (!string.IsNullOrWhiteSpace(description))
                return description.Trim();

            var parts = new[] { shape, color, clarity, cut, polish, sym, fl, lab, certNo }
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Select(p => p!.Trim())
                .ToList();

            if (parts.Count > 0)
                return string.Join(" ", parts);

            return !string.IsNullOrWhiteSpace(stockNo) ? stockNo.Trim() : "-";
        }

        // =========================================================================
        // SOLITAIRE MEMO OUT — resolves DEFAULT MEMO PRINT FORMAT SOLITAIRE (registry.js rules)
        // =========================================================================
        private static byte[] BuildSolitaireMemoPdf(
            SolitaireMemoOutPrintViewDto data,
            CompanyEmailSettings company,
            byte[]? logoBytes)
        {
            var items = data.Items ?? new List<SolitaireMemoOutPrintItemDto>();
            var rawFmt = !string.IsNullOrWhiteSpace(company.SolitaireMemoPrintFormat)
                ? company.SolitaireMemoPrintFormat
                : "Solitaire Memo India_Single Format";

            var key = CollapseKey(rawFmt);

            if (key.Contains("sidebysidedual") || key.Contains("indiadual"))
                return BuildSolitaireMemoIndiaDualPdf(data, items, company, logoBytes);

            if (key.Contains("usasiglepage") || key.Contains("usasinglepage") || key.Contains("usasingle"))
                return BuildSolitaireMemoUsaSinglePdf(data, items, company, logoBytes);

            if (key == "solitairememo" || key == "solitairememosinglepage")
            {
                // Match registry.js lines 115-119: "Solitaire Memo" + rows >= 11 -> SinglePage, else Classic Dual
                return items.Count >= 11 || key == "solitairememosinglepage"
                    ? BuildSolitaireMemoClassicSinglePdf(data, items, company, logoBytes)
                    : BuildSolitaireMemoClassicDualPdf(data, items, company, logoBytes);
            }

            // Default: Solitaire Memo India_Single Format
            return BuildSolitaireMemoIndiaSinglePdf(data, items, company, logoBytes);
        }

        /// <summary>Matches React solitaireMemo/IndiaSingleFormat.js (Portrait Letter, 25 rows/page).</summary>
        private static byte[] BuildSolitaireMemoIndiaSinglePdf(
            SolitaireMemoOutPrintViewDto data,
            List<SolitaireMemoOutPrintItemDto> items,
            CompanyEmailSettings company,
            byte[]? logoBytes)
        {
            const int pageSize = 25;
            var pages = PaginateFixed(items, pageSize);
            int dec = company.AmountDecimals;
            string ctFmt = company.SolitaireCaratFormat;

            double totalWeight = items.Sum(i => i.Weight);
            double totalAmount = items.Sum(i => i.Amount > 0 ? i.Amount : i.MasterCurrencyAmount);
            string dateStr = FormatDateSlash(data.TrnDate);
            string conditions = !string.IsNullOrWhiteSpace(company.MemoConditions) ? company.MemoConditions : FallbackMemoConditions;
            string footerText = string.IsNullOrWhiteSpace(company.CompanyFooter) ? "Powered by SoftOnCloud" : company.CompanyFooter;

            return Document.Create(doc =>
            {
                for (int idx = 0; idx < pages.Count; idx++)
                {
                    var pageItems = pages[idx];
                    bool isFirstPage = idx == 0;
                    bool isLastPage = idx == pages.Count - 1;
                    int srNo = idx * pageSize;

                    doc.Page(page =>
                    {
                        page.Size(PageSizes.Letter);
                        page.MarginHorizontal(24);
                        page.MarginVertical(20);
                        page.DefaultTextStyle(x => x.FontSize(8.2f).FontFamily("Arial"));

                        page.Content().Column(col =>
                        {
                            if (isFirstPage)
                            {
                                col.Item().Border(1.2f).BorderColor("#585858").Column(hdr =>
                                {
                                    hdr.Item().Padding(6).Row(row =>
                                    {
                                        if (logoBytes != null && logoBytes.Length > 0)
                                            row.ConstantItem(72).AlignMiddle().Image(logoBytes).FitArea();

                                        row.RelativeItem(5).AlignCenter().Column(c =>
                                        {
                                            if (!string.IsNullOrWhiteSpace(company.CompanyName))
                                                c.Item().AlignCenter().Text(company.CompanyName).Bold().FontSize(14f);
                                            c.Item().AlignCenter().PaddingTop(2).Text("TRUST AND QUALITY IS OUR IDENTITY").Bold().FontSize(7.5f);
                                            if (!string.IsNullOrWhiteSpace(company.CompanyAddress))
                                                c.Item().AlignCenter().PaddingTop(2).Text(company.CompanyAddress).Bold().FontSize(8f);

                                            var contactParts = new List<string>();
                                            if (!string.IsNullOrWhiteSpace(company.CompanyPhone)) contactParts.Add($"Ph : {company.CompanyPhone}");
                                            if (!string.IsNullOrWhiteSpace(company.CompanyEmail)) contactParts.Add($"Email : {company.CompanyEmail}");
                                            if (contactParts.Count > 0)
                                                c.Item().AlignCenter().PaddingTop(4).Text(string.Join("    ", contactParts)).Bold().FontSize(8f);
                                        });

                                        row.RelativeItem(2.2f).AlignTop().Column(c =>
                                        {
                                            c.Item().Text(t => { t.Span("GST No : ").FontSize(7.5f); t.Span(company.CompanyGSTNo).Bold().FontSize(7.5f); });
                                            c.Item().PaddingTop(2).Text(t => { t.Span("HSN CODE : ").FontSize(7.5f); t.Span(company.CompanyHSNCode).Bold().FontSize(7.5f); });
                                        });
                                    });

                                    hdr.Item().BorderTop(1.2f).BorderColor("#585858").PaddingVertical(3).AlignCenter()
                                        .Text("MEMO OUT").Bold().FontSize(15f);
                                });
                            }

                            // Party & Memo Meta box (matches IndiaSingleFormat.js)
                            col.Item().PaddingTop(isFirstPage ? 6 : 0).Border(1.2f).BorderColor("#585858").Padding(6).Row(row =>
                            {
                                row.RelativeItem(6).Column(c =>
                                {
                                    c.Item().Text(t => { t.Span("M/S : ").Bold().FontSize(9f); t.Span(data.PartyName ?? "-").FontSize(9f); });
                                    c.Item().PaddingTop(3).Text(t => { t.Span("GST No : ").Bold().FontSize(9f); t.Span(company.CompanyGSTNo).FontSize(9f); });
                                    c.Item().PaddingTop(3).Text(t => { t.Span("Broker : ").Bold().FontSize(9f); t.Span(data.BrokerName ?? "").FontSize(9f); });
                                });

                                row.RelativeItem(4).Column(c =>
                                {
                                    c.Item().Text(t => { t.Span("Issue Date : ").Bold().FontSize(9f); t.Span(string.IsNullOrWhiteSpace(dateStr) ? "-" : dateStr).FontSize(9f); });
                                    c.Item().PaddingTop(3).Text(t => { t.Span("No : ").Bold().FontSize(9f); t.Span(data.InvNo ?? "-").FontSize(9f); });
                                });
                            });

                            // Items Table (15 columns matching IndiaSingleFormat.js)
                            col.Item().Border(1.2f).BorderColor("#585858").Table(table =>
                            {
                                table.ColumnsDefinition(cols =>
                                {
                                    cols.RelativeColumn(0.6f); // No
                                    cols.RelativeColumn(1.4f); // Stone Id
                                    cols.RelativeColumn(0.9f); // Shp
                                    cols.RelativeColumn(0.9f); // Cts
                                    cols.RelativeColumn(0.8f); // Col
                                    cols.RelativeColumn(0.8f); // Cla
                                    cols.RelativeColumn(0.7f); // Cu
                                    cols.RelativeColumn(0.7f); // Po
                                    cols.RelativeColumn(0.7f); // Sy
                                    cols.RelativeColumn(0.7f); // Fl
                                    cols.RelativeColumn(0.8f); // Lab
                                    cols.RelativeColumn(1.2f); // Rate
                                    cols.RelativeColumn(1.6f); // Certi No
                                    cols.RelativeColumn(0.9f); // Disc
                                    cols.RelativeColumn(1.4f); // Amt
                                });

                                static IContainer Th(IContainer c) => c.Background("#EAEAEA").Border(0.6f).BorderColor("#585858").Padding(2.5f).AlignCenter().AlignMiddle();
                                static IContainer Td(IContainer c) => c.BorderLeft(0.6f).BorderRight(0.6f).BorderBottom(0.3f).BorderColor("#A0A0A0").Padding(2.2f).AlignMiddle();

                                table.Header(h =>
                                {
                                    foreach (var title in new[] { "No", "Stone Id", "Shp", "Cts", "Col", "Cla", "Cu", "Po", "Sy", "Fl", "Lab", "Rate", "Certi No", "Disc", "Amt" })
                                        h.Cell().Element(Th).Text(title).Bold().FontSize(7.2f);
                                });

                                foreach (var item in pageItems)
                                {
                                    srNo++;
                                    double rate = item.Rate > 0 ? item.Rate : item.PricePerCarat;
                                    double amt = item.Amount > 0 ? item.Amount : item.MasterCurrencyAmount;

                                    table.Cell().Element(Td).AlignCenter().Text(srNo.ToString(CultureInfo.InvariantCulture)).FontSize(7.2f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.StockNo ?? "-").Bold().FontSize(7.2f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.ShapeId ?? "").FontSize(7.2f);
                                    table.Cell().Element(Td).AlignRight().Text(FormatCarat(item.Weight, ctFmt)).FontSize(7.2f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.ColorId ?? "").FontSize(7.2f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.ClarityId ?? "").FontSize(7.2f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.PropId ?? "").FontSize(7.2f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.PolishId ?? "").FontSize(7.2f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.SymId ?? "").FontSize(7.2f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.FLId ?? "").FontSize(7.2f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.CertId ?? "").FontSize(7.2f);
                                    table.Cell().Element(Td).AlignRight().Text(FormatMoney(rate, dec)).FontSize(7.2f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.CertificateNo ?? "").FontSize(7f);
                                    table.Cell().Element(Td).AlignRight().Text(FormatBack(item.Back)).FontSize(7.2f);
                                    table.Cell().Element(Td).AlignRight().Text(FormatMoney(amt, dec)).FontSize(7.2f);
                                }

                                if (isLastPage)
                                {
                                    static IContainer Tot(IContainer c) => c.Border(1.0f).BorderColor("#585858").Padding(3.5f).AlignMiddle();
                                    table.Cell().ColumnSpan(3).Element(Tot).AlignCenter().Text("Total :").Bold().FontSize(8.5f);
                                    table.Cell().ColumnSpan(9).Element(Tot).AlignLeft().PaddingLeft(6).Text(FormatCarat(totalWeight, ctFmt)).Bold().FontSize(8.5f);
                                    table.Cell().ColumnSpan(3).Element(Tot).AlignRight().PaddingRight(6).Text(FormatMoney(totalAmount, dec)).Bold().FontSize(8.5f);
                                }
                            });

                            if (isLastPage)
                            {
                                col.Item().PaddingTop(2).Border(1.2f).BorderColor("#585858").PaddingVertical(10).PaddingHorizontal(10)
                                    .Text("ACKNOWLEDGEMENT OF ENTRUSTMENT").Bold().Underline().FontSize(8f);
                                col.Item().PaddingTop(8).Text(conditions).FontSize(7.5f).Justify();
                                col.Item().PaddingTop(36).Row(r =>
                                {
                                    r.RelativeItem().Column(c =>
                                    {
                                        c.Item().Width(150).LineHorizontal(1.0f).LineColor("#585858");
                                        c.Item().Width(150).PaddingTop(3).AlignCenter().Text("Receiver's Sign").FontSize(8.2f);
                                    });
                                    r.RelativeItem().AlignRight().Column(c =>
                                    {
                                        c.Item().AlignRight().Width(150).LineHorizontal(1.0f).LineColor("#585858");
                                        c.Item().AlignRight().Width(150).PaddingTop(3).AlignCenter().Text(company.CompanyName).FontSize(8.2f);
                                    });
                                });
                            }
                        });

                        page.Footer().AlignRight().Text($"{idx + 1} / {pages.Count}").FontSize(8f);
                    });
                }
            }).GeneratePdf();
        }

        /// <summary>Matches React solitaireMemo/IndiaDualFormat.js (Landscape A4, left + right side-by-side copy, 30 rows/page).</summary>
        private static byte[] BuildSolitaireMemoIndiaDualPdf(
            SolitaireMemoOutPrintViewDto data,
            List<SolitaireMemoOutPrintItemDto> items,
            CompanyEmailSettings company,
            byte[]? logoBytes)
        {
            const int pageSize = 30;
            var pages = PaginateFixed(items, pageSize);
            int dec = company.AmountDecimals;
            string ctFmt = company.SolitaireCaratFormat;

            double totalWeight = items.Sum(i => i.Weight);
            double totalAmount = items.Sum(i => i.Amount > 0 ? i.Amount : i.MasterCurrencyAmount);
            string dateStr = FormatDateSlash(data.TrnDate);
            string conditions = !string.IsNullOrWhiteSpace(company.MemoConditions) ? company.MemoConditions : FallbackMemoConditions;

            void RenderHalf(IContainer container, List<SolitaireMemoOutPrintItemDto> pageItems, int startSr, bool isLastPage)
            {
                int srNo = startSr;
                container.Border(0.8f).BorderColor("#333333").Padding(5).Column(col =>
                {
                    // Header: Left meta | Center Company + Logo | Right Address/Ph/GST
                    col.Item().Row(row =>
                    {
                        row.RelativeItem(3.2f).AlignBottom().Column(c =>
                        {
                            if (!string.IsNullOrWhiteSpace(company.RapUsername))
                                c.Item().Text($"Rapnet Id: {company.RapUsername}").FontSize(6.2f);
                            if (!string.IsNullOrWhiteSpace(company.CompanySkype))
                                c.Item().Text($"Skype Id: {company.CompanySkype}").FontSize(6.2f);
                            if (!string.IsNullOrWhiteSpace(company.CompanyEmail))
                                c.Item().Text($"Email: {company.CompanyEmail}").FontSize(6.2f);
                        });

                        row.RelativeItem(3.6f).AlignCenter().Column(c =>
                        {
                            if (!string.IsNullOrWhiteSpace(company.CompanyName))
                                c.Item().AlignCenter().Text(company.CompanyName).Bold().FontSize(9f);
                            if (logoBytes != null && logoBytes.Length > 0)
                                c.Item().AlignCenter().MaxHeight(28).Image(logoBytes).FitArea();
                        });

                        row.RelativeItem(3.2f).AlignTop().Column(c =>
                        {
                            if (!string.IsNullOrWhiteSpace(company.CompanyAddress))
                                c.Item().Text($"Add: {company.CompanyAddress}").FontSize(6.2f);
                            if (!string.IsNullOrWhiteSpace(company.CompanyPhone))
                                c.Item().Text($"Ph: {company.CompanyPhone}").FontSize(6.2f);
                            if (!string.IsNullOrWhiteSpace(company.CompanyGSTNo))
                                c.Item().Text($"GST No: {company.CompanyGSTNo}").FontSize(6.2f);
                        });
                    });

                    // Party box
                    col.Item().PaddingTop(4).Border(0.6f).BorderColor("#444444").Padding(3).Row(row =>
                    {
                        row.RelativeItem(6).Column(c =>
                        {
                            c.Item().Text(t =>
                            {
                                t.Span("M/S : ").Bold().FontSize(7f);
                                t.Span(data.PartyName ?? "-").FontSize(7f);
                            });
                            c.Item().Text(t =>
                            {
                                t.Span("Broker : ").Bold().FontSize(7f);
                                t.Span(!string.IsNullOrWhiteSpace(data.BrokerName) ? data.BrokerName : "DIRECT").FontSize(7f);
                            });
                        });
                        row.RelativeItem(4).Column(c =>
                        {
                            c.Item().Text(t =>
                            {
                                t.Span("Issue Date : ").Bold().FontSize(7f);
                                t.Span(string.IsNullOrWhiteSpace(dateStr) ? "-" : dateStr).FontSize(7f);
                            });
                            c.Item().Text(t =>
                            {
                                t.Span("No : ").Bold().FontSize(7f);
                                t.Span(data.InvNo ?? "-").FontSize(7f);
                            });
                        });
                    });

                    // 15-col table
                    col.Item().PaddingTop(3).Table(table =>
                    {
                        table.ColumnsDefinition(cols =>
                        {
                            cols.RelativeColumn(0.55f); // No
                            cols.RelativeColumn(1.25f); // Stone Id
                            cols.RelativeColumn(0.8f);  // Shp
                            cols.RelativeColumn(0.85f); // Cts
                            cols.RelativeColumn(0.7f);  // Col
                            cols.RelativeColumn(0.75f); // Cla
                            cols.RelativeColumn(0.6f);  // Cu
                            cols.RelativeColumn(0.6f);  // Po
                            cols.RelativeColumn(0.6f);  // Sym
                            cols.RelativeColumn(0.6f);  // FL
                            cols.RelativeColumn(0.7f);  // Lab
                            cols.RelativeColumn(1.1f);  // Rate
                            cols.RelativeColumn(1.35f); // Certi No
                            cols.RelativeColumn(0.8f);  // Disc
                            cols.RelativeColumn(1.2f);  // Amt
                        });

                        static IContainer Th(IContainer c) => c.Background("#DDDDDD").Border(0.5f).BorderColor("#000000").Padding(1.5f).AlignCenter().AlignMiddle();
                        static IContainer Td(IContainer c) => c.Border(0.4f).BorderColor("#333333").Padding(1.4f).AlignMiddle();

                        table.Header(h =>
                        {
                            foreach (var title in new[] { "No", "Stone Id", "Shp", "Cts", "Col", "Cla", "Cu", "Po", "Sym", "FL", "Lab", "Rate", "Certi No", "Disc", "Amt" })
                                h.Cell().Element(Th).Text(title).Bold().FontSize(5.5f);
                        });

                        foreach (var item in pageItems)
                        {
                            srNo++;
                            double rate = item.Rate > 0 ? item.Rate : item.PricePerCarat;
                            double amt = item.Amount > 0 ? item.Amount : item.MasterCurrencyAmount;

                            table.Cell().Element(Td).AlignCenter().Text(srNo.ToString(CultureInfo.InvariantCulture)).FontSize(5.5f);
                            table.Cell().Element(Td).AlignCenter().Text(item.StockNo ?? "-").Bold().FontSize(5.5f);
                            table.Cell().Element(Td).AlignCenter().Text(item.ShapeId ?? "").FontSize(5.5f);
                            table.Cell().Element(Td).AlignRight().Text(FormatCarat(item.Weight, ctFmt)).FontSize(5.5f);
                            table.Cell().Element(Td).AlignCenter().Text(item.ColorId ?? "").FontSize(5.5f);
                            table.Cell().Element(Td).AlignCenter().Text(item.ClarityId ?? "").FontSize(5.5f);
                            table.Cell().Element(Td).AlignCenter().Text(item.PropId ?? "").FontSize(5.5f);
                            table.Cell().Element(Td).AlignCenter().Text(item.PolishId ?? "").FontSize(5.5f);
                            table.Cell().Element(Td).AlignCenter().Text(item.SymId ?? "").FontSize(5.5f);
                            table.Cell().Element(Td).AlignCenter().Text(item.FLId ?? "").FontSize(5.5f);
                            table.Cell().Element(Td).AlignCenter().Text(item.CertId ?? "").FontSize(5.5f);
                            table.Cell().Element(Td).AlignRight().Text(FormatMoney(rate, dec)).FontSize(5.5f);
                            table.Cell().Element(Td).AlignCenter().Text(item.CertificateNo ?? "").FontSize(5.3f);
                            table.Cell().Element(Td).AlignRight().Text(FormatBack(item.Back)).FontSize(5.5f);
                            table.Cell().Element(Td).AlignRight().Text(FormatMoney(amt, dec)).Bold().FontSize(5.5f);
                        }

                        if (isLastPage)
                        {
                            table.Cell().ColumnSpan(2).Element(Td).AlignLeft().Text("Total:").Bold().FontSize(6.2f);
                            table.Cell().ColumnSpan(2).Element(Td).AlignRight().Text(FormatCarat(totalWeight, ctFmt)).Bold().FontSize(6.2f);
                            table.Cell().ColumnSpan(8).Element(Td).Text("");
                            table.Cell().ColumnSpan(3).Element(Td).AlignRight().Text(FormatMoney(totalAmount, dec)).Bold().FontSize(6.2f);
                        }
                    });

                    // Disclaimer + Signatures
                    col.Item().PaddingTop(4).Text(conditions).FontSize(5.5f).Justify();
                    col.Item().PaddingTop(14).Row(r =>
                    {
                        r.RelativeItem().Column(c =>
                        {
                            c.Item().Width(90).LineHorizontal(0.6f).LineColor(Colors.Black);
                            c.Item().PaddingTop(2).Text("Receiver's Sign").FontSize(6.2f);
                        });
                        r.RelativeItem().AlignRight().Column(c =>
                        {
                            c.Item().AlignRight().Width(100).LineHorizontal(0.6f).LineColor(Colors.Black);
                            c.Item().PaddingTop(2).AlignRight().Text($"For, {company.CompanyName}").Bold().FontSize(6.2f);
                        });
                    });
                });
            }

            return Document.Create(doc =>
            {
                for (int idx = 0; idx < pages.Count; idx++)
                {
                    var pageItems = pages[idx];
                    bool isLastPage = idx == pages.Count - 1;
                    int startSr = idx * pageSize;

                    doc.Page(page =>
                    {
                        page.Size(PageSizes.A4.Landscape());
                        page.MarginHorizontal(14);
                        page.MarginVertical(14);
                        page.DefaultTextStyle(x => x.FontSize(6.5f).FontFamily("Arial"));

                        page.Content().Row(row =>
                        {
                            row.RelativeItem().Element(c => RenderHalf(c, pageItems, startSr, isLastPage));
                            row.ConstantItem(12).AlignCenter().LineVertical(0.6f).LineColor("#999999");
                            row.RelativeItem().Element(c => RenderHalf(c, pageItems, startSr, isLastPage));
                        });
                    });
                }
            }).GeneratePdf();
        }

        /// <summary>Matches React solitaireMemo/UsaSingleFormat.js (Portrait Letter, 25 rows/page).</summary>
        private static byte[] BuildSolitaireMemoUsaSinglePdf(
            SolitaireMemoOutPrintViewDto data,
            List<SolitaireMemoOutPrintItemDto> items,
            CompanyEmailSettings company,
            byte[]? logoBytes)
        {
            const int pageSize = 25;
            var pages = PaginateFixed(items, pageSize);
            int dec = company.AmountDecimals;
            string ctFmt = company.SolitaireCaratFormat;

            int totalQty = items.Sum(i => i.Qty > 0 ? i.Qty : 1);
            double totalWeight = items.Sum(i => i.Weight);
            double totalAmount = items.Sum(i => i.MasterCurrencyAmount > 0 ? i.MasterCurrencyAmount : i.Amount);
            string dateStr = FormatDateSlash(data.TrnDate);
            string todayStr = DateTime.Now.ToString("MM/dd/yyyy", CultureInfo.InvariantCulture);
            string information = !string.IsNullOrWhiteSpace(company.Information) ? company.Information : FallbackMemoInformation;
            string conditions = !string.IsNullOrWhiteSpace(company.MemoConditions) ? company.MemoConditions : FallbackMemoConditions;
            string footerText = string.IsNullOrWhiteSpace(company.CompanyFooter) ? "Powered by SoftOnCloud" : company.CompanyFooter;

            return Document.Create(doc =>
            {
                for (int idx = 0; idx < pages.Count; idx++)
                {
                    var pageItems = pages[idx];
                    bool isLastPage = idx == pages.Count - 1;
                    int srNo = idx * pageSize;

                    doc.Page(page =>
                    {
                        page.Size(PageSizes.Letter);
                        page.MarginHorizontal(26);
                        page.MarginVertical(20);
                        page.DefaultTextStyle(x => x.FontSize(8.2f).FontFamily("Arial"));

                        page.Content().Column(col =>
                        {
                            // Header
                            col.Item().Row(row =>
                            {
                                if (logoBytes != null && logoBytes.Length > 0)
                                    row.ConstantItem(66).PaddingRight(8).AlignTop().Image(logoBytes).FitArea();

                                row.RelativeItem(5.5f).Column(c =>
                                {
                                    if (!string.IsNullOrWhiteSpace(company.CompanyName))
                                        c.Item().Text(company.CompanyName).Bold().FontSize(11f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyAddress))
                                        c.Item().Text(company.CompanyAddress).FontSize(8f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyAddress1))
                                        c.Item().Text(company.CompanyAddress1).FontSize(8f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyAddress2))
                                        c.Item().Text(company.CompanyAddress2).FontSize(8f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyPhone))
                                        c.Item().PaddingTop(2).Text($"Tel: {company.CompanyPhone}").FontSize(8f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyEmail))
                                        c.Item().Text($"Email: {company.CompanyEmail}").FontSize(8f);
                                });

                                row.RelativeItem(3.5f).Column(c =>
                                {
                                    c.Item().Text("MEMORANDUM").Bold().FontSize(16f);
                                    c.Item().PaddingTop(4).Text(t => { t.Span("Date : ").Bold().FontSize(8.5f); t.Span(string.IsNullOrWhiteSpace(dateStr) ? "-" : dateStr).FontSize(8.5f); });
                                    c.Item().PaddingTop(2).Text(t => { t.Span("Memo # : ").Bold().FontSize(8.5f); t.Span(data.InvNo ?? "-").FontSize(8.5f); });
                                    c.Item().PaddingTop(2).Text(t => { t.Span("Printed On : ").Bold().FontSize(8.5f); t.Span(todayStr).FontSize(8.5f); });
                                });
                            });

                            // Consigned To & Ship To
                            col.Item().PaddingTop(8).Row(row =>
                            {
                                void RenderPartyBox(IContainer box, string heading)
                                {
                                    box.Border(0.8f).BorderColor(Colors.Black).Padding(6).Column(c =>
                                    {
                                        c.Item().Text(heading).Bold().FontSize(8.5f);
                                        c.Item().PaddingTop(2).Text(data.PartyName ?? "-").Bold().FontSize(8.5f);
                                        if (!string.IsNullOrWhiteSpace(data.AddressLine1)) c.Item().Text(data.AddressLine1).FontSize(7.8f);
                                        if (!string.IsNullOrWhiteSpace(data.AddressLine2)) c.Item().Text(data.AddressLine2).FontSize(7.8f);
                                        if (!string.IsNullOrWhiteSpace(data.AddressLine3)) c.Item().Text(data.AddressLine3).FontSize(7.8f);
                                    });
                                }

                                row.RelativeItem().Element(c => RenderPartyBox(c, "Consigned To:"));
                                row.ConstantItem(12);
                                row.RelativeItem().Element(c => RenderPartyBox(c, "Ship To:"));
                            });

                            // Legal Information
                            col.Item().PaddingTop(6).Text(information).FontSize(7f).Justify();

                            // Meta Strip (6 columns matching UsaSingleFormat.js)
                            col.Item().PaddingTop(6).Table(meta =>
                            {
                                meta.ColumnsDefinition(cols => { for (int i = 0; i < 6; i++) cols.RelativeColumn(); });
                                static IContainer MTh(IContainer c) => c.Background("#BFBFBF").Border(0.6f).BorderColor(Colors.Black).Padding(2.5f).AlignCenter();
                                static IContainer MTd(IContainer c) => c.Border(0.6f).BorderColor(Colors.Black).Padding(2.5f).MinHeight(14).AlignCenter();

                                foreach (var h in new[] { "CONTACT", "SALES PERSON", "CUST ORDER #", "SHIP VIA", "TRACKING #", "REPORT BY" })
                                    meta.Cell().Element(MTh).Text(h).Bold().FontSize(7f);

                                meta.Cell().Element(MTd).Text("").FontSize(7.5f);
                                meta.Cell().Element(MTd).Text(data.SalesPersons ?? "").FontSize(7.5f);
                                meta.Cell().Element(MTd).Text("").FontSize(7.5f);
                                meta.Cell().Element(MTd).Text(data.ShipVia ?? "").FontSize(7.5f);
                                meta.Cell().Element(MTd).Text(data.Tracking ?? "").FontSize(7.5f);
                                meta.Cell().Element(MTd).Text("").FontSize(7.5f);
                            });

                            // Items table
                            col.Item().PaddingTop(6).Table(table =>
                            {
                                table.ColumnsDefinition(cols =>
                                {
                                    cols.RelativeColumn(0.7f); // Sr No
                                    cols.RelativeColumn(1.4f); // Stock #
                                    cols.RelativeColumn(0.7f); // Qty
                                    cols.RelativeColumn(1.0f); // Wt
                                    cols.RelativeColumn(3.6f); // Description
                                    cols.RelativeColumn(1.3f); // Price/Ct
                                    cols.RelativeColumn(1.4f); // Amount
                                });

                                static IContainer Th(IContainer c) => c.Background("#BFBFBF").Border(0.6f).BorderColor(Colors.Black).Padding(3).AlignCenter().AlignMiddle();
                                static IContainer Td(IContainer c) => c.BorderLeft(0.6f).BorderRight(0.6f).BorderBottom(0.3f).BorderColor("#BDBDBD").Padding(2.5f).AlignMiddle();

                                table.Header(h =>
                                {
                                    h.Cell().Element(Th).Text("Sr No").Bold().FontSize(7.5f);
                                    h.Cell().Element(Th).Text("Stock #").Bold().FontSize(7.5f);
                                    h.Cell().Element(Th).Text("QTY").Bold().FontSize(7.5f);
                                    h.Cell().Element(Th).Text("WT.").Bold().FontSize(7.5f);
                                    h.Cell().Element(Th).Text("DESCRIPTION").Bold().FontSize(7.5f);
                                    h.Cell().Element(Th).Text("Price/Carat").Bold().FontSize(7.5f);
                                    h.Cell().Element(Th).Text("Amount US $").Bold().FontSize(7.5f);
                                });

                                foreach (var item in pageItems)
                                {
                                    srNo++;
                                    int qty = item.Qty > 0 ? item.Qty : 1;
                                    double rate = item.PricePerCarat > 0 ? item.PricePerCarat : item.Rate;
                                    double amt = item.MasterCurrencyAmount > 0 ? item.MasterCurrencyAmount : item.Amount;
                                    string desc = BuildSolitaireDescription(item.Description, item.StockNo, item.ShapeId, item.ColorId, item.ClarityId, item.PropId, item.PolishId, item.SymId, item.FLId, item.CertId, item.CertificateNo);

                                    table.Cell().Element(Td).AlignCenter().Text(srNo.ToString(CultureInfo.InvariantCulture)).FontSize(7.5f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.StockNo ?? "-").FontSize(7.5f);
                                    table.Cell().Element(Td).AlignCenter().Text(qty.ToString(CultureInfo.InvariantCulture)).FontSize(7.5f);
                                    table.Cell().Element(Td).AlignRight().Text(FormatCarat(item.Weight, ctFmt)).FontSize(7.5f);
                                    table.Cell().Element(Td).AlignLeft().Text(desc).FontSize(7.3f);
                                    table.Cell().Element(Td).AlignRight().Text(FormatMoney(rate, dec)).FontSize(7.5f);
                                    table.Cell().Element(Td).AlignRight().Text(FormatMoney(amt, dec)).FontSize(7.5f);
                                }

                                if (isLastPage)
                                {
                                    static IContainer Tot(IContainer c) => c.Border(0.7f).BorderColor(Colors.Black).Padding(3).AlignTop();
                                    table.Cell().ColumnSpan(2).Element(Tot).Text("");
                                    table.Cell().Element(Tot).AlignRight().Text(totalQty.ToString(CultureInfo.InvariantCulture)).FontSize(8.2f);
                                    table.Cell().Element(Tot).AlignRight().Text(FormatCarat(totalWeight, ctFmt)).FontSize(8.2f);
                                    table.Cell().Element(Tot).Text("");
                                    table.Cell().Element(Tot).AlignLeft().Column(sc =>
                                    {
                                        sc.Item().Text("Sub Total").FontSize(7.8f);
                                        sc.Item().PaddingTop(2).Text("Charges").FontSize(7.8f);
                                        sc.Item().PaddingTop(2).Text("Discount").FontSize(7.8f);
                                        sc.Item().PaddingTop(3).Text("TOTAL").Bold().FontSize(9f);
                                    });
                                    table.Cell().Element(Tot).AlignRight().Column(vc =>
                                    {
                                        vc.Item().AlignRight().Text(FormatMoney(totalAmount, dec)).FontSize(8f);
                                        vc.Item().PaddingTop(2).AlignRight().Text(" ").FontSize(8f);
                                        vc.Item().PaddingTop(2).AlignRight().Text(" ").FontSize(8f);
                                        vc.Item().PaddingTop(3).AlignRight().Text(FormatMoney(totalAmount, dec)).Bold().FontSize(8.5f);
                                    });
                                }
                            });

                            if (isLastPage)
                            {
                                col.Item().PaddingTop(14).Row(r =>
                                {
                                    r.AutoItem().Text("Signature:   ").FontSize(8.5f);
                                    r.ConstantItem(200).AlignBottom().PaddingBottom(2).LineHorizontal(0.7f).LineColor(Colors.Black);
                                });
                                col.Item().PaddingTop(8).Text(conditions).FontSize(7f).Justify();
                            }
                        });

                        page.Footer().Row(r =>
                        {
                            RenderFooterText(r.RelativeItem().AlignLeft(), footerText, 7.8f);
                            r.RelativeItem().AlignRight().Text($"{idx + 1}").FontSize(7.8f);
                        });
                    });
                }
            }).GeneratePdf();
        }

        /// <summary>Matches React solitaireMemo/ClassicFormat.js (OFFICE COPY + CUSTOMER COPY stacked, 10 rows/page).</summary>
        private static byte[] BuildSolitaireMemoClassicDualPdf(
            SolitaireMemoOutPrintViewDto data,
            List<SolitaireMemoOutPrintItemDto> items,
            CompanyEmailSettings company,
            byte[]? logoBytes)
        {
            const int pageSize = 10;
            var pages = PaginateFixed(items, pageSize);
            int dec = company.AmountDecimals;
            string ctFmt = company.SolitaireCaratFormat;

            double totalWeight = items.Sum(i => i.Weight);
            double totalAmount = items.Sum(i => i.MasterCurrencyAmount > 0 ? i.MasterCurrencyAmount : i.Amount);
            double plusMinus = data.PlusMinusAmount * (data.BaseRate > 0 ? data.BaseRate : 1);
            double finalAmount = data.FinalAmount > 0 ? data.FinalAmount : (totalAmount + plusMinus);
            string dateStr = FormatDateLong(data.TrnDate);
            string footerText = string.IsNullOrWhiteSpace(company.CompanyFooter) ? "Powered by SoftOnCloud" : company.CompanyFooter;

            void RenderCopy(ColumnDescriptor parent, string copyTitle, List<SolitaireMemoOutPrintItemDto> pageItems, int pageIdx, bool isLastPage, bool isOffice)
            {
                int srNo = pageIdx * pageSize;

                parent.Item().PaddingBottom(isOffice ? 14 : 0).Column(copy =>
                {
                    // Header
                    copy.Item().Row(row =>
                    {
                        if (logoBytes != null && logoBytes.Length > 0)
                            row.ConstantItem(62).PaddingRight(6).AlignTop().Image(logoBytes).FitArea();

                        row.RelativeItem(5).Column(c =>
                        {
                            if (!string.IsNullOrWhiteSpace(company.CompanyName)) c.Item().Text(company.CompanyName).Bold().FontSize(10f);
                            if (!string.IsNullOrWhiteSpace(company.CompanyAddress)) c.Item().Text(company.CompanyAddress).FontSize(7.5f);
                            if (!string.IsNullOrWhiteSpace(company.CompanyAddress1)) c.Item().Text(company.CompanyAddress1).FontSize(7.5f);
                            if (!string.IsNullOrWhiteSpace(company.CompanyAddress2)) c.Item().Text(company.CompanyAddress2).FontSize(7.5f);
                            if (!string.IsNullOrWhiteSpace(company.CompanyPhone)) c.Item().Text(company.CompanyPhone).FontSize(7.5f);
                            if (!string.IsNullOrWhiteSpace(company.CompanyEmail)) c.Item().Text(company.CompanyEmail).FontSize(7.5f);
                        });

                        row.RelativeItem(4).AlignRight().Column(c =>
                        {
                            c.Item().AlignRight().Text(copyTitle).Bold().FontSize(13.5f);
                            c.Item().PaddingTop(2).Table(t =>
                            {
                                t.ColumnsDefinition(cols => { cols.RelativeColumn(); cols.RelativeColumn(); });
                                t.Cell().Background("#CCCCCC").Border(0.6f).BorderColor("#A2A1A1").Padding(2).AlignCenter().Text("Date").Bold().FontSize(7.5f);
                                t.Cell().Background("#CCCCCC").Border(0.6f).BorderColor("#A2A1A1").Padding(2).AlignCenter().Text("Memo #").Bold().FontSize(7.5f);
                                t.Cell().Border(0.6f).BorderColor("#A2A1A1").Padding(2).AlignCenter().Text(string.IsNullOrWhiteSpace(dateStr) ? "-" : dateStr).FontSize(7.8f);
                                t.Cell().Border(0.6f).BorderColor("#A2A1A1").Padding(2).AlignCenter().Text(data.InvNo ?? "-").FontSize(7.8f);
                            });
                        });
                    });

                    // Memo To + Ship Via/Tracking
                    copy.Item().PaddingTop(3).Row(row =>
                    {
                        row.RelativeItem(5).Border(0.6f).BorderColor("#A2A1A1").Column(c =>
                        {
                            c.Item().Background("#C0C0C0").BorderBottom(0.6f).BorderColor("#A2A1A1").Padding(2).AlignCenter().Text("Memo To").Bold().FontSize(7.8f);
                            c.Item().PaddingHorizontal(5).PaddingVertical(3).Column(p =>
                            {
                                p.Item().Text(data.PartyName ?? "-").Bold().FontSize(8.2f);
                                if (!string.IsNullOrWhiteSpace(data.AddressLine1)) p.Item().Text(data.AddressLine1).FontSize(7.2f);
                                if (!string.IsNullOrWhiteSpace(data.AddressLine2)) p.Item().Text(data.AddressLine2).FontSize(7.2f);
                                if (!string.IsNullOrWhiteSpace(data.AddressLine3)) p.Item().Text(data.AddressLine3).FontSize(7.2f);
                            });
                        });

                        row.ConstantItem(12);

                        row.RelativeItem(4).AlignTop().Table(t =>
                        {
                            t.ColumnsDefinition(cols => { cols.RelativeColumn(); cols.RelativeColumn(); });
                            t.Cell().Background("#CCCCCC").Border(0.6f).BorderColor("#A2A1A1").Padding(2).AlignCenter().Text("Ship Via").Bold().FontSize(7.5f);
                            t.Cell().Background("#CCCCCC").Border(0.6f).BorderColor("#A2A1A1").Padding(2).AlignCenter().Text("Tracking No").Bold().FontSize(7.5f);
                            t.Cell().Border(0.6f).BorderColor("#A2A1A1").Padding(2).AlignCenter().Text(data.ShipVia ?? "").FontSize(7.5f);
                            t.Cell().Border(0.6f).BorderColor("#A2A1A1").Padding(2).AlignCenter().Text(data.Tracking ?? "").FontSize(7.5f);
                        });
                    });

                    // Stone items table
                    copy.Item().PaddingTop(3).Table(table =>
                    {
                        table.ColumnsDefinition(cols =>
                        {
                            cols.RelativeColumn(0.55f); // Sr
                            cols.RelativeColumn(1.25f); // StoneID
                            cols.RelativeColumn(0.75f); // Lab
                            cols.RelativeColumn(1.45f); // CertNo
                            cols.RelativeColumn(0.75f); // Shp
                            cols.RelativeColumn(0.7f);  // Col
                            cols.RelativeColumn(0.75f); // Cla
                            cols.RelativeColumn(0.65f); // Cut
                            cols.RelativeColumn(0.65f); // Pol
                            cols.RelativeColumn(0.65f); // Sym
                            cols.RelativeColumn(0.65f); // FL
                            cols.RelativeColumn(0.85f); // Cts
                            cols.RelativeColumn(1.1f);  // Rate
                            cols.RelativeColumn(0.8f);  // Back
                            cols.RelativeColumn(1.25f); // Amt
                        });

                        static IContainer Th(IContainer c) => c.Background("#C0C0C0").Border(0.5f).BorderColor("#999999").Padding(1.8f).AlignCenter().AlignMiddle();
                        static IContainer Td(IContainer c) => c.Border(0.5f).BorderColor("#999999").Padding(1.6f).AlignMiddle();

                        table.Header(h =>
                        {
                            foreach (var title in new[] { "Sr", "StoneID", "Lab", "CertNo", "Shp", "Col", "Cla", "Cut", "Pol", "Sym", "FL", "Cts", "Rate", "Back", "Amt" })
                                h.Cell().Element(Th).Text(title).Bold().FontSize(6.2f);
                        });

                        foreach (var item in pageItems)
                        {
                            srNo++;
                            double rate = item.PricePerCarat > 0 ? item.PricePerCarat : item.Rate;
                            double amt = item.MasterCurrencyAmount > 0 ? item.MasterCurrencyAmount : item.Amount;

                            table.Cell().Element(Td).AlignCenter().Text(srNo.ToString(CultureInfo.InvariantCulture)).FontSize(6.2f);
                            table.Cell().Element(Td).AlignCenter().Text(item.StockNo ?? "-").FontSize(6.2f);
                            table.Cell().Element(Td).AlignCenter().Text(item.CertId ?? "").FontSize(6.2f);
                            table.Cell().Element(Td).AlignLeft().Text(item.CertificateNo ?? "").FontSize(6f);
                            table.Cell().Element(Td).AlignCenter().Text(item.ShapeId ?? "").FontSize(6.2f);
                            table.Cell().Element(Td).AlignCenter().Text(item.ColorId ?? "").FontSize(6.2f);
                            table.Cell().Element(Td).AlignCenter().Text(item.ClarityId ?? "").FontSize(6.2f);
                            table.Cell().Element(Td).AlignCenter().Text(item.PropId ?? "").FontSize(6.2f);
                            table.Cell().Element(Td).AlignCenter().Text(item.PolishId ?? "").FontSize(6.2f);
                            table.Cell().Element(Td).AlignCenter().Text(item.SymId ?? "").FontSize(6.2f);
                            table.Cell().Element(Td).AlignCenter().Text(item.FLId ?? "").FontSize(6.2f);
                            table.Cell().Element(Td).AlignRight().Text(FormatCarat(item.Weight, ctFmt)).FontSize(6.2f);
                            table.Cell().Element(Td).AlignRight().Text(FormatMoney(rate, dec)).FontSize(6.2f);
                            table.Cell().Element(Td).AlignRight().Text(FormatBack(item.Back)).FontSize(6.2f);
                            table.Cell().Element(Td).AlignRight().Text(FormatMoney(amt, dec)).FontSize(6.2f);
                        }

                        if (isLastPage)
                        {
                            table.Cell().ColumnSpan(11).Element(Td).AlignLeft().PaddingLeft(10).Text("Total Carats :").Bold().FontSize(6.8f);
                            table.Cell().Element(Td).AlignRight().Text(FormatCarat(totalWeight, ctFmt)).Bold().FontSize(6.8f);
                            table.Cell().ColumnSpan(2).Element(Td).AlignRight().PaddingRight(6).Text("US $ :").Bold().FontSize(6.8f);
                            table.Cell().Element(Td).AlignRight().Text(FormatMoney(totalAmount, dec)).Bold().FontSize(6.8f);

                            table.Cell().ColumnSpan(14).Text("");
                            table.Cell().Element(Td).Row(r =>
                            {
                                r.RelativeItem().AlignLeft().Text("+/- Amt").FontSize(6.2f);
                                r.RelativeItem().AlignRight().Text(FormatMoney(plusMinus, dec)).Bold().FontSize(6.5f);
                            });

                            table.Cell().ColumnSpan(14).Text("");
                            table.Cell().Element(Td).AlignRight().Text(FormatMoney(finalAmount, dec)).Bold().FontSize(7f);
                        }
                    });

                    copy.Item().PaddingTop(8).Row(r =>
                    {
                        RenderFooterText(r.RelativeItem().AlignCenter(), footerText, 6.8f, "#666666");
                        r.RelativeItem().AlignRight().Text("Signature   _______________________").Bold().FontSize(8f);
                    });
                });
            }

            return Document.Create(doc =>
            {
                for (int idx = 0; idx < pages.Count; idx++)
                {
                    var pageItems = pages[idx];
                    bool isLastPage = idx == pages.Count - 1;

                    doc.Page(page =>
                    {
                        page.Size(PageSizes.Letter);
                        page.MarginHorizontal(20);
                        page.MarginVertical(16);
                        page.DefaultTextStyle(x => x.FontSize(7.5f).FontFamily("Arial"));

                        page.Content().Column(col =>
                        {
                            RenderCopy(col, "OFFICE COPY", pageItems, idx, isLastPage, isOffice: true);
                            col.Item().PaddingVertical(4).LineHorizontal(0.6f).LineColor("#999999");
                            RenderCopy(col, "CUSTOMER COPY", pageItems, idx, isLastPage, isOffice: false);
                        });
                    });
                }
            }).GeneratePdf();
        }

        /// <summary>Matches React solitaireMemo/SinglePageFormat.js (when "Solitaire Memo" has >= 11 items).</summary>
        private static byte[] BuildSolitaireMemoClassicSinglePdf(
            SolitaireMemoOutPrintViewDto data,
            List<SolitaireMemoOutPrintItemDto> items,
            CompanyEmailSettings company,
            byte[]? logoBytes)
        {
            const int pageSize = 25;
            var pages = PaginateFixed(items, pageSize);
            int dec = company.AmountDecimals;
            string ctFmt = company.SolitaireCaratFormat;

            double totalWeight = items.Sum(i => i.Weight);
            double totalAmount = items.Sum(i => i.MasterCurrencyAmount > 0 ? i.MasterCurrencyAmount : i.Amount);
            double plusMinus = data.PlusMinusAmount * (data.BaseRate > 0 ? data.BaseRate : 1);
            double finalAmount = data.FinalAmount > 0 ? data.FinalAmount : (totalAmount + plusMinus);
            string dateStr = FormatDateLong(data.TrnDate);
            string conditions = !string.IsNullOrWhiteSpace(company.MemoConditions) ? company.MemoConditions : FallbackMemoConditions;
            string footerText = string.IsNullOrWhiteSpace(company.CompanyFooter) ? "Powered by SoftOnCloud" : company.CompanyFooter;

            return Document.Create(doc =>
            {
                for (int idx = 0; idx < pages.Count; idx++)
                {
                    var pageItems = pages[idx];
                    bool isLastPage = idx == pages.Count - 1;
                    int srNo = idx * pageSize;

                    doc.Page(page =>
                    {
                        page.Size(PageSizes.Letter);
                        page.MarginHorizontal(22);
                        page.MarginVertical(20);
                        page.DefaultTextStyle(x => x.FontSize(8f).FontFamily("Arial"));

                        page.Content().Column(col =>
                        {
                            // Header
                            col.Item().Row(row =>
                            {
                                if (logoBytes != null && logoBytes.Length > 0)
                                    row.ConstantItem(68).PaddingRight(8).AlignTop().Image(logoBytes).FitArea();

                                row.RelativeItem(5).Column(c =>
                                {
                                    if (!string.IsNullOrWhiteSpace(company.CompanyName)) c.Item().Text(company.CompanyName).Bold().FontSize(11f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyAddress)) c.Item().Text(company.CompanyAddress).FontSize(8f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyAddress1)) c.Item().Text(company.CompanyAddress1).FontSize(8f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyAddress2)) c.Item().Text(company.CompanyAddress2).FontSize(8f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyPhone)) c.Item().Text(company.CompanyPhone).FontSize(8f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyEmail)) c.Item().Text(company.CompanyEmail).FontSize(8f);
                                });

                                row.RelativeItem(4).AlignRight().Column(c =>
                                {
                                    c.Item().AlignRight().Text("MEMO OUT").Bold().FontSize(15f);
                                    c.Item().PaddingTop(3).Table(t =>
                                    {
                                        t.ColumnsDefinition(cols => { cols.RelativeColumn(); cols.RelativeColumn(); });
                                        t.Cell().Background("#CCCCCC").Border(0.6f).BorderColor("#A2A1A1").Padding(2.5f).AlignCenter().Text("Date").Bold().FontSize(7.8f);
                                        t.Cell().Background("#CCCCCC").Border(0.6f).BorderColor("#A2A1A1").Padding(2.5f).AlignCenter().Text("Memo #").Bold().FontSize(7.8f);
                                        t.Cell().Border(0.6f).BorderColor("#A2A1A1").Padding(2.5f).AlignCenter().Text(string.IsNullOrWhiteSpace(dateStr) ? "-" : dateStr).FontSize(8f);
                                        t.Cell().Border(0.6f).BorderColor("#A2A1A1").Padding(2.5f).AlignCenter().Text(data.InvNo ?? "-").FontSize(8f);
                                    });
                                });
                            });

                            // Memo To + Ship Via/Tracking
                            col.Item().PaddingTop(6).Row(row =>
                            {
                                row.RelativeItem(5).Border(0.6f).BorderColor("#A2A1A1").Column(c =>
                                {
                                    c.Item().Background("#C0C0C0").BorderBottom(0.6f).BorderColor("#A2A1A1").Padding(2.5f).AlignCenter().Text("Memo To").Bold().FontSize(8f);
                                    c.Item().Padding(5).Column(p =>
                                    {
                                        p.Item().Text(data.PartyName ?? "-").Bold().FontSize(8.8f);
                                        if (!string.IsNullOrWhiteSpace(data.AddressLine1)) p.Item().Text(data.AddressLine1).FontSize(7.6f);
                                        if (!string.IsNullOrWhiteSpace(data.AddressLine2)) p.Item().Text(data.AddressLine2).FontSize(7.6f);
                                        if (!string.IsNullOrWhiteSpace(data.AddressLine3)) p.Item().Text(data.AddressLine3).FontSize(7.6f);
                                    });
                                });

                                row.ConstantItem(14);

                                row.RelativeItem(4).AlignTop().Table(t =>
                                {
                                    t.ColumnsDefinition(cols => { cols.RelativeColumn(); cols.RelativeColumn(); });
                                    t.Cell().Background("#CCCCCC").Border(0.6f).BorderColor("#A2A1A1").Padding(2.5f).AlignCenter().Text("Ship Via").Bold().FontSize(7.8f);
                                    t.Cell().Background("#CCCCCC").Border(0.6f).BorderColor("#A2A1A1").Padding(2.5f).AlignCenter().Text("Tracking No").Bold().FontSize(7.8f);
                                    t.Cell().Border(0.6f).BorderColor("#A2A1A1").Padding(2.5f).AlignCenter().Text(data.ShipVia ?? "").FontSize(8f);
                                    t.Cell().Border(0.6f).BorderColor("#A2A1A1").Padding(2.5f).AlignCenter().Text(data.Tracking ?? "").FontSize(8f);
                                });
                            });

                            // Stone items table
                            col.Item().PaddingTop(6).Table(table =>
                            {
                                table.ColumnsDefinition(cols =>
                                {
                                    cols.RelativeColumn(0.55f); // Sr
                                    cols.RelativeColumn(1.3f);  // StoneID
                                    cols.RelativeColumn(0.75f); // Lab
                                    cols.RelativeColumn(1.5f);  // CertNo
                                    cols.RelativeColumn(0.75f); // Shp
                                    cols.RelativeColumn(0.7f);  // Col
                                    cols.RelativeColumn(0.75f); // Cla
                                    cols.RelativeColumn(0.65f); // Cut
                                    cols.RelativeColumn(0.65f); // Pol
                                    cols.RelativeColumn(0.65f); // Sym
                                    cols.RelativeColumn(0.65f); // FL
                                    cols.RelativeColumn(0.9f);  // Cts
                                    cols.RelativeColumn(1.1f);  // Rate
                                    cols.RelativeColumn(0.8f);  // Back
                                    cols.RelativeColumn(1.3f);  // Amt
                                });

                                static IContainer Th(IContainer c) => c.Background("#C0C0C0").Border(0.5f).BorderColor("#999999").Padding(2.2f).AlignCenter().AlignMiddle();
                                static IContainer Td(IContainer c) => c.Border(0.5f).BorderColor("#999999").Padding(2f).AlignMiddle();

                                table.Header(h =>
                                {
                                    foreach (var title in new[] { "Sr", "StoneID", "Lab", "CertNo", "Shp", "Col", "Cla", "Cut", "Pol", "Sym", "FL", "Cts", "Rate", "Back", "Amt" })
                                        h.Cell().Element(Th).Text(title).Bold().FontSize(6.8f);
                                });

                                foreach (var item in pageItems)
                                {
                                    srNo++;
                                    double rate = item.PricePerCarat > 0 ? item.PricePerCarat : item.Rate;
                                    double amt = item.MasterCurrencyAmount > 0 ? item.MasterCurrencyAmount : item.Amount;

                                    table.Cell().Element(Td).AlignCenter().Text(srNo.ToString(CultureInfo.InvariantCulture)).FontSize(6.8f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.StockNo ?? "-").FontSize(6.8f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.CertId ?? "").FontSize(6.8f);
                                    table.Cell().Element(Td).AlignLeft().Text(item.CertificateNo ?? "").FontSize(6.6f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.ShapeId ?? "").FontSize(6.8f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.ColorId ?? "").FontSize(6.8f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.ClarityId ?? "").FontSize(6.8f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.PropId ?? "").FontSize(6.8f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.PolishId ?? "").FontSize(6.8f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.SymId ?? "").FontSize(6.8f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.FLId ?? "").FontSize(6.8f);
                                    table.Cell().Element(Td).AlignRight().Text(FormatCarat(item.Weight, ctFmt)).FontSize(6.8f);
                                    table.Cell().Element(Td).AlignRight().Text(FormatMoney(rate, dec)).FontSize(6.8f);
                                    table.Cell().Element(Td).AlignRight().Text(FormatBack(item.Back)).FontSize(6.8f);
                                    table.Cell().Element(Td).AlignRight().Text(FormatMoney(amt, dec)).FontSize(6.8f);
                                }

                                if (isLastPage)
                                {
                                    table.Cell().ColumnSpan(11).Element(Td).AlignLeft().PaddingLeft(10).Text("Total Carats :").Bold().FontSize(7.5f);
                                    table.Cell().Element(Td).AlignRight().Text(FormatCarat(totalWeight, ctFmt)).Bold().FontSize(7.5f);
                                    table.Cell().ColumnSpan(2).Element(Td).AlignRight().PaddingRight(6).Text("US $ :").Bold().FontSize(7.5f);
                                    table.Cell().Element(Td).AlignRight().Text(FormatMoney(totalAmount, dec)).Bold().FontSize(7.5f);

                                    table.Cell().ColumnSpan(14).Text("");
                                    table.Cell().Element(Td).Row(r =>
                                    {
                                        r.RelativeItem().AlignLeft().Text("+/- Amt").FontSize(6.8f);
                                        r.RelativeItem().AlignRight().Text(FormatMoney(plusMinus, dec)).Bold().FontSize(7.2f);
                                    });

                                    table.Cell().ColumnSpan(14).Text("");
                                    table.Cell().Element(Td).AlignRight().Text(FormatMoney(finalAmount, dec)).Bold().FontSize(7.8f);
                                }
                            });

                            if (isLastPage)
                            {
                                col.Item().PaddingTop(24).Row(r =>
                                {
                                    RenderFooterText(r.RelativeItem().AlignCenter(), footerText, 7.5f, "#666666");
                                    r.RelativeItem().AlignRight().Text("Signature   _______________________").Bold().FontSize(9.5f);
                                });
                            }
                        });

                        page.Footer().AlignRight().Text($"{idx + 1} / {pages.Count}").FontSize(7.8f);
                    });
                }
            }).GeneratePdf();
        }

        // =========================================================================
        // SOLITAIRE SALE — resolves DEFAULT SALE INVOICE PRINT FORMAT SOLITAIRE (registry.js rules)
        // =========================================================================
        private static byte[] BuildSolitaireSalePdf(
            SolitaireSalePrintViewDto data,
            CompanyEmailSettings company,
            byte[]? logoBytes)
        {
            var items = data.Items ?? new List<SolitaireSalePrintItemDto>();
            var rawFmt = !string.IsNullOrWhiteSpace(company.SolitaireSalePrintFormat)
                ? company.SolitaireSalePrintFormat
                : "Solitaire Sale Invoice USA_Format1";

            var key = CollapseKey(rawFmt);

            if (key.Contains("dubai"))
                return BuildSolitaireSaleDubaiPdf(data, items, company, logoBytes, key);

            if (key.Contains("india"))
                return BuildSolitaireSaleIndiaPdf(data, items, company, logoBytes);

            if (key.Contains("format2"))
                return BuildSolitaireSaleUsaFormat2Pdf(data, items, company, logoBytes);

            if (key == "solitairesaleinvoiceusa")
                return BuildSolitaireSaleUsaClassicPdf(data, items, company, logoBytes);

            // Default: Solitaire Sale Invoice USA_Format1
            return BuildSolitaireSaleUsaFormat1Pdf(data, items, company, logoBytes);
        }

        /// <summary>Matches React solitaireSale/SaleUsaFormat1.js (Portrait Letter, 30 rows/page, 16-col stone table).</summary>
        private static byte[] BuildSolitaireSaleUsaFormat1Pdf(
            SolitaireSalePrintViewDto data,
            List<SolitaireSalePrintItemDto> items,
            CompanyEmailSettings company,
            byte[]? logoBytes)
        {
            const int pageSize = 30;
            var pages = PaginateFixed(items, pageSize);
            int dec = company.AmountDecimals;
            string ctFmt = company.SolitaireCaratFormat;

            double totalWeight = items.Sum(i => i.Weight);
            double totalAmount = items.Sum(i => i.Amount > 0 ? i.Amount : i.MasterCurrencyAmount);
            string dateStr = FormatDateSlash(data.TrnDate);
            string dueStr = CalcDueDate(data.TrnDate, data.DueDays, FormatDateSlash);
            string conditions = !string.IsNullOrWhiteSpace(company.SaleConditions) ? company.SaleConditions : FallbackMemoConditions;
            string footerText = string.IsNullOrWhiteSpace(company.CompanyFooter) ? "Powered by SoftOnCloud" : company.CompanyFooter;

            return Document.Create(doc =>
            {
                for (int idx = 0; idx < pages.Count; idx++)
                {
                    var pageItems = pages[idx];
                    bool isLastPage = idx == pages.Count - 1;
                    int srNo = idx * pageSize;

                    doc.Page(page =>
                    {
                        page.Size(PageSizes.Letter);
                        page.MarginHorizontal(20);
                        page.MarginVertical(18);
                        page.DefaultTextStyle(x => x.FontSize(7.8f).FontFamily("Arial"));

                        page.Content().Column(col =>
                        {
                            // Top Title Box
                            col.Item().Border(1.2f).BorderColor("#484848").Row(row =>
                            {
                                row.ConstantItem(78).BorderRight(1.2f).BorderColor("#484848").Padding(4).AlignCenter().AlignMiddle().Element(c =>
                                {
                                    if (logoBytes != null && logoBytes.Length > 0)
                                        c.MaxHeight(52).Image(logoBytes).FitArea();
                                });
                                row.RelativeItem().Column(c =>
                                {
                                    c.Item().PaddingVertical(6).AlignCenter().Text(company.CompanyName).Bold().FontSize(14f);
                                    c.Item().BorderTop(1.2f).BorderColor("#484848").PaddingVertical(4).AlignCenter()
                                        .Text("INVOICE").Bold().Underline().FontSize(11.5f);
                                });
                            });

                            // Party + Invoice Meta Box
                            col.Item().BorderLeft(1.2f).BorderRight(1.2f).BorderBottom(1.2f).BorderColor("#484848").Padding(6).Row(row =>
                            {
                                row.RelativeItem(5.8f).Column(c =>
                                {
                                    c.Item().Text(t => { t.Span("Party : ").Bold(); t.Span(data.PartyName ?? "-"); });
                                    var addrLines = new[] { data.AddressLine1, data.AddressLine2, data.AddressLine3 }
                                        .Where(s => !string.IsNullOrWhiteSpace(s))
                                        .Select(s => s!.Trim())
                                        .ToList();
                                    if (addrLines.Count == 0)
                                        addrLines = new[] { company.CompanyAddress, company.CompanyAddress1, company.CompanyAddress2 }
                                            .Where(s => !string.IsNullOrWhiteSpace(s))
                                            .Select(s => s.Trim())
                                            .ToList();
                                    if (addrLines.Count > 0)
                                        c.Item().PaddingTop(2).Text(t => { t.Span("Address : ").Bold(); t.Span(string.Join(", ", addrLines)); });
                                    if (!string.IsNullOrWhiteSpace(data.ShipVia))
                                        c.Item().PaddingTop(2).Text(t => { t.Span("Ship Via : ").Bold(); t.Span(data.ShipVia); });
                                });

                                row.RelativeItem(4.2f).Column(c =>
                                {
                                    c.Item().Text(t => { t.Span("Date : ").Bold(); t.Span(string.IsNullOrWhiteSpace(dateStr) ? "-" : dateStr); });
                                    c.Item().PaddingTop(2).Text(t => { t.Span("Due : ").Bold(); t.Span(string.IsNullOrWhiteSpace(dueStr) ? "-" : dueStr); });
                                    c.Item().PaddingTop(2).Text(t => { t.Span("Invoice No : ").Bold(); t.Span(data.InvNo ?? "-"); });
                                    if (!string.IsNullOrWhiteSpace(company.CompanyPhone) || !string.IsNullOrWhiteSpace(company.CompanyFax))
                                        c.Item().PaddingTop(2).Text(t => { t.Span("Tel/Fax : ").Bold(); t.Span(!string.IsNullOrWhiteSpace(company.CompanyFax) ? company.CompanyFax : company.CompanyPhone); });
                                });
                            });

                            // 16-col Stone Table
                            col.Item().Table(table =>
                            {
                                table.ColumnsDefinition(cols =>
                                {
                                    cols.RelativeColumn(0.55f); // Sr No
                                    cols.RelativeColumn(1.25f); // Item
                                    cols.RelativeColumn(0.75f); // Shp
                                    cols.RelativeColumn(0.85f); // Cts
                                    cols.RelativeColumn(0.65f); // Col
                                    cols.RelativeColumn(0.7f);  // Cla
                                    cols.RelativeColumn(0.6f);  // Cut
                                    cols.RelativeColumn(0.6f);  // Pol
                                    cols.RelativeColumn(0.6f);  // Sym
                                    cols.RelativeColumn(0.6f);  // FL
                                    cols.RelativeColumn(0.95f); // Rapa
                                    cols.RelativeColumn(0.75f); // Back
                                    cols.RelativeColumn(1.0f);  // Rate
                                    cols.RelativeColumn(1.15f); // Amt
                                    cols.RelativeColumn(0.65f); // Lab
                                    cols.RelativeColumn(1.35f); // CertificateNo
                                });

                                static IContainer Th(IContainer c) => c.Background("#D8D8D8").Border(0.6f).BorderColor("#484848").Padding(2).AlignCenter().AlignMiddle();
                                static IContainer Td(IContainer c) => c.Border(0.5f).BorderColor("#484848").Padding(1.8f).AlignMiddle();

                                table.Header(h =>
                                {
                                    foreach (var title in new[] { "Sr", "Item", "Shp", "Cts", "Col", "Cla", "Cut", "Pol", "Sym", "FL", "Rapa", "Back", "Rate", "Amt", "Lab", "CertificateNo" })
                                        h.Cell().Element(Th).Text(title).Bold().FontSize(6.2f);
                                });

                                foreach (var item in pageItems)
                                {
                                    srNo++;
                                    double rap = item.MRP > 0 ? item.MRP : item.Rate;
                                    double pricePerCt = item.PricePerCarat > 0 ? item.PricePerCarat : item.Rate;
                                    double amt = item.Amount > 0 ? item.Amount : item.MasterCurrencyAmount;

                                    table.Cell().Element(Td).AlignCenter().Text(srNo.ToString(CultureInfo.InvariantCulture)).FontSize(6.2f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.StockNo ?? "-").FontSize(6.2f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.ShapeId ?? "").FontSize(6.2f);
                                    table.Cell().Element(Td).AlignRight().Text(FormatCarat(item.Weight, ctFmt)).FontSize(6.2f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.ColorId ?? "").FontSize(6.2f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.ClarityId ?? "").FontSize(6.2f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.PropId ?? "").FontSize(6.2f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.PolishId ?? "").FontSize(6.2f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.SymId ?? "").FontSize(6.2f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.FLId ?? "").FontSize(6.2f);
                                    table.Cell().Element(Td).AlignRight().Text(FormatMoney(rap, dec)).FontSize(6.2f);
                                    table.Cell().Element(Td).AlignRight().Text(FormatBack(item.Back)).FontSize(6.2f);
                                    table.Cell().Element(Td).AlignRight().Text(FormatMoney(pricePerCt, dec)).FontSize(6.2f);
                                    table.Cell().Element(Td).AlignRight().Text(FormatMoney(amt, dec)).FontSize(6.2f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.CertId ?? "").FontSize(6.2f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.CertificateNo ?? "").FontSize(6f);
                                }

                                if (isLastPage)
                                {
                                    static IContainer Tot(IContainer c) => c.Border(0.8f).BorderColor("#484848").Padding(2.5f).AlignMiddle();
                                    table.Cell().ColumnSpan(3).Element(Tot).AlignCenter().Text("Total :").Bold().FontSize(7.5f);
                                    table.Cell().Element(Tot).AlignCenter().Text(FormatCarat(totalWeight, ctFmt)).FontSize(7.5f);
                                    table.Cell().ColumnSpan(9).Element(Tot).Text("");
                                    table.Cell().Element(Tot).AlignCenter().Text(FormatMoney(totalAmount, dec)).FontSize(7.5f);
                                    table.Cell().ColumnSpan(2).Element(Tot).Text("");
                                }
                            });

                            if (isLastPage)
                            {
                                col.Item().PaddingTop(6).LineHorizontal(1.2f).LineColor(Colors.Black);
                                col.Item().PaddingTop(4).Text("GOODS SOLD & DELIVERED IN HONG KONG , GOODS ONCE SOLD ARE NOT RETURNABLE").Bold().FontSize(7.8f);
                                col.Item().PaddingTop(6).Table(bt =>
                                {
                                    bt.ColumnsDefinition(cols => { cols.ConstantColumn(105); cols.RelativeColumn(); });
                                    bt.Cell().ColumnSpan(2).PaddingBottom(2).Text("PAYMENT INFORMATION:").Bold().FontSize(8.5f);
                                    void RowItem(string label, string? val)
                                    {
                                        bt.Cell().PaddingVertical(1).Text(label).FontSize(8.2f);
                                        bt.Cell().PaddingVertical(1).Text(val ?? "").FontSize(8.2f);
                                    }
                                    RowItem("Company Name :", company.CompanyName);
                                    RowItem("Account Number :", data.BankAccNo);
                                    RowItem("Bank Name :", data.bnm);
                                    RowItem("Bank Address :", data.BankAddress1);
                                });
                                col.Item().PaddingTop(8).Text(conditions).Bold().FontSize(6.8f).Justify();
                                col.Item().PaddingTop(14).Row(r =>
                                {
                                    r.RelativeItem().AlignCenter().Column(c =>
                                    {
                                        c.Item().AlignCenter().Text("Buyer's Confirmation").Bold().FontSize(8.5f);
                                        c.Item().PaddingTop(20).AlignCenter().Text("(Chop & Signature)").Bold().FontSize(8f);
                                    });
                                    r.RelativeItem().AlignCenter().Column(c =>
                                    {
                                        c.Item().AlignCenter().Text(company.CompanyName).Bold().FontSize(8.5f);
                                        c.Item().PaddingTop(20).AlignCenter().Text("Authorized Signature(s)").Bold().FontSize(8f);
                                    });
                                });
                                col.Item().PaddingTop(6).LineHorizontal(1.2f).LineColor(Colors.Black);
                            }
                        });

                        page.Footer().AlignRight().Text($"{idx + 1} / {pages.Count}").FontSize(7.5f);
                    });
                }
            }).GeneratePdf();
        }

        /// <summary>Matches React solitaireSale/SaleUsaFormat2.js (Portrait Letter, 25 rows/page, description layout).</summary>
        private static byte[] BuildSolitaireSaleUsaFormat2Pdf(
            SolitaireSalePrintViewDto data,
            List<SolitaireSalePrintItemDto> items,
            CompanyEmailSettings company,
            byte[]? logoBytes)
        {
            const int pageSize = 25;
            var pages = PaginateFixed(items, pageSize);
            int dec = company.AmountDecimals;
            string ctFmt = company.SolitaireCaratFormat;

            int totalQty = items.Sum(i => i.Qty > 0 ? i.Qty : 1);
            double totalWeight = items.Sum(i => i.Weight);
            double totalAmount = items.Sum(i => i.MasterCurrencyAmount > 0 ? i.MasterCurrencyAmount : i.Amount);
            string dateStr = FormatDateSlash(data.TrnDate);
            string dueStr = CalcDueDate(data.TrnDate, data.DueDays, FormatDateSlash);
            string conditions = !string.IsNullOrWhiteSpace(company.SaleConditions) ? company.SaleConditions : FallbackMemoConditions;
            string footerText = string.IsNullOrWhiteSpace(company.CompanyFooter) ? "Powered by SoftOnCloud" : company.CompanyFooter;

            return Document.Create(doc =>
            {
                for (int idx = 0; idx < pages.Count; idx++)
                {
                    var pageItems = pages[idx];
                    bool isLastPage = idx == pages.Count - 1;
                    int srNo = idx * pageSize;

                    doc.Page(page =>
                    {
                        page.Size(PageSizes.Letter);
                        page.MarginHorizontal(26);
                        page.MarginVertical(20);
                        page.DefaultTextStyle(x => x.FontSize(8.2f).FontFamily("Arial"));

                        page.Content().Column(col =>
                        {
                            // Header
                            col.Item().Row(row =>
                            {
                                if (logoBytes != null && logoBytes.Length > 0)
                                    row.ConstantItem(66).PaddingRight(8).AlignTop().Image(logoBytes).FitArea();

                                row.RelativeItem(5.5f).Column(c =>
                                {
                                    if (!string.IsNullOrWhiteSpace(company.CompanyName)) c.Item().Text(company.CompanyName).Bold().FontSize(11.5f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyAddress)) c.Item().Text(company.CompanyAddress).FontSize(8f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyAddress1)) c.Item().Text(company.CompanyAddress1).FontSize(8f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyAddress2)) c.Item().Text(company.CompanyAddress2).FontSize(8f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyPhone)) c.Item().PaddingTop(2).Text($"Tel: {company.CompanyPhone}").FontSize(8f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyEmail)) c.Item().Text($"Email: {company.CompanyEmail}").FontSize(8f);
                                });

                                row.RelativeItem(3.5f).Column(c =>
                                {
                                    c.Item().Text("INVOICE").Bold().FontSize(16f);
                                    c.Item().PaddingTop(4).Text(t => { t.Span("Date : ").Bold(); t.Span(string.IsNullOrWhiteSpace(dateStr) ? "-" : dateStr); });
                                    c.Item().PaddingTop(2).Text(t => { t.Span("Invoice # : ").Bold(); t.Span(data.InvNo ?? "-"); });
                                    c.Item().PaddingTop(2).Text(t => { t.Span("Due Date : ").Bold(); t.Span(string.IsNullOrWhiteSpace(dueStr) ? "-" : dueStr); });
                                });
                            });

                            // Bill To & Ship To
                            col.Item().PaddingTop(8).Row(row =>
                            {
                                void RenderBox(IContainer box, string heading)
                                {
                                    box.Border(0.8f).BorderColor(Colors.Black).Padding(6).Column(c =>
                                    {
                                        c.Item().Text(heading).Bold().FontSize(8.5f);
                                        c.Item().PaddingTop(2).Text(data.PartyName ?? "-").Bold().FontSize(8.5f);
                                        if (!string.IsNullOrWhiteSpace(data.AddressLine1)) c.Item().Text(data.AddressLine1).FontSize(7.8f);
                                        if (!string.IsNullOrWhiteSpace(data.AddressLine2)) c.Item().Text(data.AddressLine2).FontSize(7.8f);
                                        if (!string.IsNullOrWhiteSpace(data.AddressLine3)) c.Item().Text(data.AddressLine3).FontSize(7.8f);
                                    });
                                }
                                row.RelativeItem().Element(c => RenderBox(c, "Bill To:"));
                                row.ConstantItem(12);
                                row.RelativeItem().Element(c => RenderBox(c, "Ship To:"));
                            });

                            if (!string.IsNullOrWhiteSpace(company.Information))
                                col.Item().PaddingTop(6).Text(company.Information).FontSize(7f).Justify();

                            // Meta Strip (5 columns matching SaleUsaFormat2.js)
                            col.Item().PaddingTop(6).Table(meta =>
                            {
                                meta.ColumnsDefinition(cols => { for (int i = 0; i < 5; i++) cols.RelativeColumn(); });
                                static IContainer MTh(IContainer c) => c.Background("#BFBFBF").Border(0.6f).BorderColor(Colors.Black).Padding(2.5f).AlignCenter();
                                static IContainer MTd(IContainer c) => c.Border(0.6f).BorderColor(Colors.Black).Padding(2.5f).MinHeight(14).AlignCenter();

                                foreach (var h in new[] { "CONTACT", "SALES PERSON", "CUST ORDER #", "SHIP VIA", "TRACKING #" })
                                    meta.Cell().Element(MTh).Text(h).Bold().FontSize(7.2f);

                                meta.Cell().Element(MTd).Text("").FontSize(7.5f);
                                meta.Cell().Element(MTd).Text(data.SalesPersons ?? "").FontSize(7.5f);
                                meta.Cell().Element(MTd).Text("").FontSize(7.5f);
                                meta.Cell().Element(MTd).Text(data.ShipVia ?? "").FontSize(7.5f);
                                meta.Cell().Element(MTd).Text(data.Tracking ?? "").FontSize(7.5f);
                            });

                            // 8-col Items Table matching SaleUsaFormat2.js
                            col.Item().PaddingTop(6).Table(table =>
                            {
                                table.ColumnsDefinition(cols =>
                                {
                                    cols.RelativeColumn(0.65f); // Sr No
                                    cols.RelativeColumn(1.1f);  // MemoNo
                                    cols.RelativeColumn(1.15f); // Stock #
                                    cols.RelativeColumn(0.65f); // QTY
                                    cols.RelativeColumn(0.95f); // WT.
                                    cols.RelativeColumn(2.8f);  // DESCRIPTION
                                    cols.RelativeColumn(1.25f); // Price/Carat
                                    cols.RelativeColumn(1.35f); // Amount US $
                                });

                                static IContainer Th(IContainer c) => c.Background("#BFBFBF").Border(0.6f).BorderColor(Colors.Black).Padding(3).AlignCenter().AlignMiddle();
                                static IContainer Td(IContainer c) => c.BorderLeft(0.6f).BorderRight(0.6f).BorderBottom(0.3f).BorderColor("#BDBDBD").Padding(2.5f).AlignMiddle();

                                table.Header(h =>
                                {
                                    foreach (var title in new[] { "Sr No", "MemoNo", "Stock #", "QTY", "WT.", "DESCRIPTION", "Price/Carat", "Amount US $" })
                                        h.Cell().Element(Th).Text(title).Bold().FontSize(7.2f);
                                });

                                foreach (var item in pageItems)
                                {
                                    srNo++;
                                    int qty = item.Qty > 0 ? item.Qty : 1;
                                    double rate = item.PricePerCarat > 0 ? item.PricePerCarat : item.Rate;
                                    double amt = item.MasterCurrencyAmount > 0 ? item.MasterCurrencyAmount : item.Amount;
                                    string desc = BuildSolitaireDescription(item.Description, item.StockNo, item.ShapeId, item.ColorId, item.ClarityId, item.PropId, item.PolishId, item.SymId, item.FLId, item.CertId, item.CertificateNo);

                                    table.Cell().Element(Td).AlignCenter().Text(srNo.ToString(CultureInfo.InvariantCulture)).FontSize(7.4f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.MemoNo ?? "").FontSize(7.4f);
                                    table.Cell().Element(Td).AlignLeft().PaddingLeft(4).Text(item.StockNo ?? "-").FontSize(7.4f);
                                    table.Cell().Element(Td).AlignCenter().Text(qty.ToString(CultureInfo.InvariantCulture)).FontSize(7.4f);
                                    table.Cell().Element(Td).AlignRight().Text(FormatCarat(item.Weight, ctFmt)).FontSize(7.4f);
                                    table.Cell().Element(Td).AlignLeft().Text(desc).FontSize(7.2f);
                                    table.Cell().Element(Td).AlignRight().Text(FormatMoney(rate, dec)).FontSize(7.4f);
                                    table.Cell().Element(Td).AlignRight().Text(FormatMoney(amt, dec)).FontSize(7.4f);
                                }

                                if (isLastPage)
                                {
                                    static IContainer Tot(IContainer c) => c.Border(0.7f).BorderColor(Colors.Black).Padding(3).AlignTop();
                                    table.Cell().ColumnSpan(3).Element(Tot).Text("");
                                    table.Cell().Element(Tot).AlignRight().Text(totalQty.ToString(CultureInfo.InvariantCulture)).FontSize(8f);
                                    table.Cell().Element(Tot).AlignRight().Text(FormatCarat(totalWeight, ctFmt)).FontSize(8f);
                                    table.Cell().Element(Tot).AlignLeft().Text("Terms: Due upon receipt").Bold().FontSize(7.8f);
                                    table.Cell().Element(Tot).AlignLeft().Column(sc =>
                                    {
                                        sc.Item().Text("Sub Total").FontSize(7.6f);
                                        sc.Item().PaddingTop(2).Text("Charges").FontSize(7.6f);
                                        sc.Item().PaddingTop(2).Text("Discount").FontSize(7.6f);
                                        sc.Item().PaddingTop(3).Text("TOTAL").Bold().FontSize(9f);
                                    });
                                    table.Cell().Element(Tot).AlignRight().Column(vc =>
                                    {
                                        vc.Item().AlignRight().Text(FormatMoney(totalAmount, dec)).FontSize(8f);
                                        vc.Item().PaddingTop(2).AlignRight().Text(" ").FontSize(8f);
                                        vc.Item().PaddingTop(2).AlignRight().Text(" ").FontSize(8f);
                                        vc.Item().PaddingTop(3).AlignRight().Text(FormatMoney(totalAmount, dec)).Bold().FontSize(8.5f);
                                    });
                                }
                            });

                            if (isLastPage)
                            {
                                col.Item().PaddingTop(8).Column(c =>
                                {
                                    c.Item().Text("Payment Instruction:").Bold().FontSize(8.5f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyName)) c.Item().Text(company.CompanyName).FontSize(8f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyAddress)) c.Item().Text(company.CompanyAddress).FontSize(8f);
                                    c.Item().PaddingTop(3).Table(bt =>
                                    {
                                        bt.ColumnsDefinition(cols => { cols.ConstantColumn(110); cols.RelativeColumn(); });
                                        void BankRow(string k, string? v, bool boldKey = false)
                                        {
                                            var keyCell = bt.Cell().PaddingVertical(1).Text(k).FontSize(8f);
                                            if (boldKey) keyCell.Bold();
                                            bt.Cell().PaddingVertical(1).Text(v ?? "").Bold().FontSize(8f);
                                        }
                                        BankRow("Bank Name :", data.bnm);
                                        BankRow("Account No :", data.BankAccNo);
                                        BankRow("Routing Number :", data.ABARoutingNumber);
                                        BankRow("Swift Code :", data.SwiftCode, boldKey: true);
                                        BankRow("ZELLE Id :", data.ZelleID, boldKey: true);
                                    });
                                });

                                col.Item().PaddingTop(8).Row(r =>
                                {
                                    r.AutoItem().Text("Signature:   ").FontSize(8.5f);
                                    r.ConstantItem(200).AlignBottom().PaddingBottom(2).LineHorizontal(0.75f).LineColor(Colors.Black);
                                });
                                col.Item().PaddingTop(6).Text(conditions).FontSize(7f).Justify();
                            }
                        });

                        page.Footer().Row(r =>
                        {
                            RenderFooterText(r.RelativeItem().AlignLeft(), footerText, 7.8f);
                            r.RelativeItem().AlignRight().Text($"{idx + 1}").FontSize(7.8f);
                        });
                    });
                }
            }).GeneratePdf();
        }

        /// <summary>Matches React solitaireSale/SaleUsaFormat.js (Portrait Letter, 20 rows/page, 16-col stone table + Payment Instruction).</summary>
        private static byte[] BuildSolitaireSaleUsaClassicPdf(
            SolitaireSalePrintViewDto data,
            List<SolitaireSalePrintItemDto> items,
            CompanyEmailSettings company,
            byte[]? logoBytes)
        {
            const int pageSize = 20;
            var pages = PaginateFixed(items, pageSize);
            int dec = company.AmountDecimals;
            string ctFmt = company.SolitaireCaratFormat;

            double totalWeight = items.Sum(i => i.Weight);
            double totalAmount = items.Sum(i => i.MasterCurrencyAmount > 0 ? i.MasterCurrencyAmount : i.Amount);
            double plusMinus = data.PlusMinusAmount * (data.BaseRate > 0 ? data.BaseRate : 1);
            double finalAmount = data.FinalAmount > 0 ? data.FinalAmount : (totalAmount + plusMinus);
            string dateStr = FormatDateMmm(data.TrnDate);
            string dueStr = FormatDateMmm(data.DueDate);
            string printedStr = FormatDateMmm(!string.IsNullOrWhiteSpace(data.RoundDate) ? data.RoundDate : DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

            return Document.Create(doc =>
            {
                for (int idx = 0; idx < pages.Count; idx++)
                {
                    var pageItems = pages[idx];
                    bool isLastPage = idx == pages.Count - 1;
                    int srNo = idx * pageSize;

                    doc.Page(page =>
                    {
                        page.Size(PageSizes.Letter);
                        page.MarginHorizontal(22);
                        page.MarginVertical(18);
                        page.DefaultTextStyle(x => x.FontSize(8.2f).FontFamily("Verdana"));

                        page.Content().Column(col =>
                        {
                            // Header
                            col.Item().Row(row =>
                            {
                                row.RelativeItem(5.5f).Column(c =>
                                {
                                    if (logoBytes != null && logoBytes.Length > 0)
                                        c.Item().Width(72).MaxHeight(58).Image(logoBytes).FitArea();
                                    if (!string.IsNullOrWhiteSpace(company.CompanyName))
                                        c.Item().PaddingTop(4).Text(company.CompanyName).Bold().FontSize(10f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyAddress))
                                        c.Item().Text(company.CompanyAddress).FontSize(8f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyAddress1))
                                        c.Item().Text(company.CompanyAddress1).FontSize(8f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyAddress2))
                                        c.Item().Text(company.CompanyAddress2).FontSize(8f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyPhone))
                                        c.Item().Text(t => { t.Span("Phone : ").Bold().FontSize(8f); t.Span(company.CompanyPhone).FontSize(8f); });
                                    if (!string.IsNullOrWhiteSpace(company.CompanyEmail))
                                        c.Item().Text(t => { t.Span("E-Mail : ").Bold().FontSize(8f); t.Span(company.CompanyEmail).FontSize(8f); });
                                });

                                row.RelativeItem(4.5f).AlignRight().Column(c =>
                                {
                                    c.Item().AlignRight().Text("INVOICE").Bold().FontSize(15f);
                                    c.Item().PaddingTop(4).Table(t =>
                                    {
                                        t.ColumnsDefinition(cols => { cols.RelativeColumn(5); cols.RelativeColumn(5); });
                                        static IContainer KCell(IContainer x) => x.Border(0.9f).BorderColor("#A2A1A1").PaddingLeft(14).PaddingVertical(3.5f).AlignLeft();
                                        static IContainer VCell(IContainer x) => x.Border(0.9f).BorderColor("#A2A1A1").PaddingHorizontal(6).PaddingVertical(3.5f).AlignCenter();

                                        t.Cell().Element(KCell).Text("Date").Bold().FontSize(9f);
                                        t.Cell().Element(VCell).Text(string.IsNullOrWhiteSpace(dateStr) ? "-" : dateStr).FontSize(9f);
                                        t.Cell().Element(KCell).Text("Invoice #").Bold().FontSize(9f);
                                        t.Cell().Element(VCell).Text(data.InvNo ?? "-").FontSize(9f);
                                        t.Cell().Element(KCell).Text("Printed on").Bold().FontSize(9f);
                                        t.Cell().Element(VCell).Text(printedStr).FontSize(9f);
                                    });
                                });
                            });

                            // Bill To & Ship To
                            col.Item().PaddingTop(8).Row(row =>
                            {
                                void RenderParty(IContainer box, string heading)
                                {
                                    box.Border(0.9f).BorderColor("#A2A1A1").Column(c =>
                                    {
                                        c.Item().Background("#BFBFBF").BorderBottom(0.9f).BorderColor("#8F8F8F").Padding(3.5f).AlignCenter().Text(heading).Bold().FontSize(9f);
                                        c.Item().Padding(6).MinHeight(64).Column(p =>
                                        {
                                            p.Item().PaddingBottom(2).Text(data.PartyName ?? "-").Bold().FontSize(9.5f);
                                            if (!string.IsNullOrWhiteSpace(data.AddressLine1)) p.Item().Text(data.AddressLine1).FontSize(8f);
                                            if (!string.IsNullOrWhiteSpace(data.AddressLine2)) p.Item().Text(data.AddressLine2).FontSize(8f);
                                            if (!string.IsNullOrWhiteSpace(data.AddressLine3)) p.Item().Text(data.AddressLine3).FontSize(8f);
                                        });
                                    });
                                }
                                row.RelativeItem(4.4f).Element(c => RenderParty(c, "Bill To"));
                                row.RelativeItem(1.2f);
                                row.RelativeItem(4.4f).Element(c => RenderParty(c, "Ship To"));
                            });

                            // 6-col Meta Strip
                            col.Item().PaddingTop(8).Table(meta =>
                            {
                                meta.ColumnsDefinition(cols => { for (int i = 0; i < 6; i++) cols.RelativeColumn(); });
                                static IContainer MTh(IContainer c) => c.Background("#BFBFBF").Border(0.9f).BorderColor("#A2A1A1").Padding(3.5f).AlignCenter();
                                static IContainer MTd(IContainer c) => c.Border(0.9f).BorderColor("#A2A1A1").Padding(3.5f).MinHeight(18).AlignCenter().AlignMiddle();

                                foreach (var h in new[] { "Sales Person", "Terms", "Due Date", "Ship Via", "Ship Date", "Tracking No" })
                                    meta.Cell().Element(MTh).Text(h).Bold().FontSize(7.2f);

                                meta.Cell().Element(MTd).Text(data.SalesPersons ?? "").FontSize(7.5f);
                                meta.Cell().Element(MTd).Text(data.DueDays.ToString(CultureInfo.InvariantCulture)).FontSize(7.5f);
                                meta.Cell().Element(MTd).Text(dueStr).FontSize(7.5f);
                                meta.Cell().Element(MTd).Text(data.ShipVia ?? "").FontSize(7.5f);
                                meta.Cell().Element(MTd).Text("").FontSize(7.5f);
                                meta.Cell().Element(MTd).Text(data.Tracking ?? "").FontSize(7.5f);
                            });

                            // 16-col Stone Table matching SaleUsaFormat.js
                            col.Item().PaddingTop(6).Table(table =>
                            {
                                table.ColumnsDefinition(cols =>
                                {
                                    cols.RelativeColumn(0.6f);  // Sr No
                                    cols.RelativeColumn(1.1f);  // StoneID
                                    cols.RelativeColumn(1.0f);  // MemoNo
                                    cols.RelativeColumn(0.7f);  // Lab
                                    cols.RelativeColumn(1.3f);  // CertNo
                                    cols.RelativeColumn(0.7f);  // Shp
                                    cols.RelativeColumn(0.65f); // Col
                                    cols.RelativeColumn(0.7f);  // Cla
                                    cols.RelativeColumn(0.6f);  // Cut
                                    cols.RelativeColumn(0.6f);  // Pol
                                    cols.RelativeColumn(0.6f);  // Sym
                                    cols.RelativeColumn(0.55f); // FL
                                    cols.RelativeColumn(0.85f); // Cts
                                    cols.RelativeColumn(1.0f);  // Rate
                                    cols.RelativeColumn(0.75f); // Back
                                    cols.RelativeColumn(1.25f); // Amt
                                });

                                static IContainer Th(IContainer c) => c.Background("#BFBFBF").Border(0.9f).BorderColor("#A2A1A1").Padding(2.5f).AlignCenter().AlignMiddle();
                                static IContainer Td(IContainer c) => c.Border(0.8f).BorderColor("#A2A1A1").Padding(2.2f).AlignMiddle();

                                table.Header(h =>
                                {
                                    foreach (var title in new[] { "Sr No", "StoneID", "MemoNo", "Lab", "CertNo", "Shp", "Col", "Cla", "Cut", "Pol", "Sym", "FL", "Cts", "Rate", "Back", "Amt" })
                                        h.Cell().Element(Th).Text(title).Bold().FontSize(6.2f);
                                });

                                foreach (var item in pageItems)
                                {
                                    srNo++;
                                    double rate = item.Rate > 0 ? item.Rate : item.PricePerCarat;
                                    double amt = item.MasterCurrencyAmount > 0 ? item.MasterCurrencyAmount : item.Amount;

                                    table.Cell().Element(Td).AlignCenter().Text(srNo.ToString(CultureInfo.InvariantCulture)).FontSize(6.4f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.StockNo ?? "").FontSize(6.4f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.MemoNo ?? "").FontSize(6.4f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.CertId ?? "").FontSize(6.4f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.CertificateNo ?? "").FontSize(6.2f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.ShapeId ?? "").FontSize(6.4f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.ColorId ?? "").FontSize(6.4f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.ClarityId ?? "").FontSize(6.4f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.PropId ?? "").FontSize(6.4f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.PolishId ?? "").FontSize(6.4f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.SymId ?? "").FontSize(6.4f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.FLId ?? "").FontSize(6.4f);
                                    table.Cell().Element(Td).AlignCenter().Text(FormatCarat(item.Weight, ctFmt)).FontSize(6.4f);
                                    table.Cell().Element(Td).AlignCenter().Text(FormatMoney(rate, dec)).FontSize(6.4f);
                                    table.Cell().Element(Td).AlignCenter().Text(FormatBack(item.Back)).FontSize(6.4f);
                                    table.Cell().Element(Td).AlignCenter().Text(FormatMoney(amt, dec)).FontSize(6.4f);
                                }

                                if (isLastPage)
                                {
                                    table.Cell().ColumnSpan(13).Element(Td).PaddingHorizontal(8).Row(r =>
                                    {
                                        r.RelativeItem().AlignLeft().Text("Total Carats :").Bold().FontSize(8f);
                                        r.RelativeItem().AlignRight().Text(FormatCarat(totalWeight, ctFmt)).Bold().FontSize(8.5f);
                                    });
                                    table.Cell().ColumnSpan(3).Element(Td).PaddingHorizontal(6).Row(r =>
                                    {
                                        r.RelativeItem().AlignLeft().Text("US $ :").Bold().FontSize(7.2f);
                                        r.RelativeItem().AlignRight().Text(FormatMoney(totalAmount, dec)).Bold().FontSize(8f);
                                    });

                                    table.Cell().ColumnSpan(14).Text("");
                                    table.Cell().ColumnSpan(2).Element(Td).PaddingHorizontal(4).Row(r =>
                                    {
                                        r.RelativeItem().AlignLeft().Text("+/- Amt").Bold().FontSize(6.8f);
                                        r.RelativeItem().AlignRight().Text(FormatMoney(plusMinus, dec)).Bold().FontSize(7.5f);
                                    });

                                    table.Cell().ColumnSpan(14).Text("");
                                    table.Cell().ColumnSpan(2).Element(Td).PaddingHorizontal(4).AlignRight().Text(FormatMoney(finalAmount, dec)).Bold().FontSize(8.5f);
                                }
                            });

                            if (isLastPage)
                            {
                                col.Item().PaddingTop(24).Row(r =>
                                {
                                    r.RelativeItem(6).Column(c =>
                                    {
                                        c.Item().PaddingBottom(8).Text("Payment Instruction:").Bold().FontSize(9.5f);
                                        c.Item().Table(bt =>
                                        {
                                            bt.ColumnsDefinition(cols => { cols.ConstantColumn(125); cols.RelativeColumn(); });
                                            void BankRow(string k, string? v)
                                            {
                                                bt.Cell().PaddingVertical(1.5f).Text(k).Bold().FontSize(8.2f);
                                                bt.Cell().PaddingVertical(1.5f).Text(v ?? "").FontSize(8.2f);
                                            }
                                            BankRow("Bank Name :", data.bnm);
                                            BankRow("Account No :", data.BankAccNo);
                                            BankRow("ABA Routing Number :", data.ABARoutingNumber);
                                            BankRow("Swift Code :", data.SwiftCode);
                                            BankRow("ZELLE Id :", data.ZelleID);
                                        });
                                    });

                                    r.RelativeItem(4).AlignBottom().AlignRight().Row(sr =>
                                    {
                                        sr.AutoItem().PaddingRight(8).Text("Signature").Bold().FontSize(9.5f);
                                        sr.ConstantItem(130).AlignBottom().PaddingBottom(2).LineHorizontal(0.8f).LineColor(Colors.Black);
                                    });
                                });
                            }
                        });

                        page.Footer().AlignRight().Text($"Page {idx + 1} of {pages.Count}").FontSize(9f);
                    });
                }
            }).GeneratePdf();
        }

        /// <summary>Matches React solitaireSale/SaleIndiaFormat.js (Portrait Letter, 15 rows/page, GST summary + Payment Instruction + Signature).</summary>
        private static byte[] BuildSolitaireSaleIndiaPdf(
            SolitaireSalePrintViewDto data,
            List<SolitaireSalePrintItemDto> items,
            CompanyEmailSettings company,
            byte[]? logoBytes)
        {
            const int pageSize = 15;
            var pages = PaginateFixed(items, pageSize);
            int dec = company.AmountDecimals;
            string ctFmt = company.SolitaireCaratFormat;

            double totalWeight = items.Sum(i => i.Weight);
            double totalAmount = items.Sum(i => i.MasterCurrencyAmount > 0 ? i.MasterCurrencyAmount : i.Amount);
            double plusMinus = data.PlusMinusAmount * (data.BaseRate > 0 ? data.BaseRate : 1);
            double finalAmount = data.FinalAmount > 0 ? data.FinalAmount : (totalAmount + data.CGSTAmount + data.SGSTAmount + data.IGSTAmount + plusMinus);

            string dateStr = FormatDateMmm(data.TrnDate);
            string dueStr = FormatDateMmm(data.DueDate);
            string printedStr = FormatDateMmm(!string.IsNullOrWhiteSpace(data.RoundDate) ? data.RoundDate : DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            string information = company.Information ?? string.Empty;

            return Document.Create(doc =>
            {
                for (int idx = 0; idx < pages.Count; idx++)
                {
                    var pageItems = pages[idx];
                    bool isLastPage = idx == pages.Count - 1;
                    int srNo = idx * pageSize;

                    doc.Page(page =>
                    {
                        page.Size(PageSizes.Letter);
                        page.MarginHorizontal(22);
                        page.MarginVertical(18);
                        page.DefaultTextStyle(x => x.FontSize(8.2f).FontFamily("Verdana"));

                        page.Content().Column(col =>
                        {
                            // Header: Left (Logo + Company Name + Address + Phone/Pan + E-Mail/GST) | Right (INVOICE + Date/Invoice#/Printed on)
                            col.Item().Row(row =>
                            {
                                row.RelativeItem(5.5f).Column(c =>
                                {
                                    if (logoBytes != null && logoBytes.Length > 0)
                                        c.Item().Width(72).MaxHeight(58).Image(logoBytes).FitArea();
                                    if (!string.IsNullOrWhiteSpace(company.CompanyName))
                                        c.Item().PaddingTop(8).Text(company.CompanyName).Bold().FontSize(9.5f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyAddress))
                                        c.Item().PaddingBottom(6).Text(company.CompanyAddress).Bold().FontSize(8.5f);

                                    c.Item().Table(ct =>
                                    {
                                        ct.ColumnsDefinition(cols =>
                                        {
                                            cols.ConstantColumn(44);
                                            cols.RelativeColumn(5);
                                            cols.ConstantColumn(30);
                                            cols.RelativeColumn(5);
                                        });
                                        ct.Cell().PaddingVertical(2).Text("Phone :").Bold().FontSize(8.2f);
                                        ct.Cell().PaddingVertical(2).Text(company.CompanyPhone ?? "").Bold().FontSize(8.2f);
                                        ct.Cell().PaddingVertical(2).Text("Pan :").Bold().FontSize(8.2f);
                                        ct.Cell().PaddingVertical(2).Text(company.CompanyPANNo ?? "").Bold().FontSize(8.2f);

                                        ct.Cell().PaddingVertical(2).Text("E-Mail :").Bold().FontSize(8.2f);
                                        ct.Cell().PaddingVertical(2).Text(company.CompanyEmail ?? "").Bold().FontSize(8.2f);
                                        ct.Cell().PaddingVertical(2).Text("GST :").Bold().FontSize(8.2f);
                                        ct.Cell().PaddingVertical(2).Text(company.CompanyGSTNo ?? "").Bold().FontSize(8.2f);
                                    });
                                });

                                row.RelativeItem(4.5f).AlignRight().Column(c =>
                                {
                                    c.Item().AlignRight().Text("INVOICE").Bold().FontSize(15f);
                                    c.Item().PaddingTop(4).Table(t =>
                                    {
                                        t.ColumnsDefinition(cols => { cols.RelativeColumn(5); cols.RelativeColumn(5); });
                                        static IContainer KCell(IContainer x) => x.Border(0.9f).BorderColor("#A2A1A1").PaddingLeft(18).PaddingVertical(4).AlignLeft();
                                        static IContainer VCell(IContainer x) => x.Border(0.9f).BorderColor("#A2A1A1").PaddingHorizontal(6).PaddingVertical(4).AlignCenter();

                                        t.Cell().Element(KCell).Text("Date").Bold().FontSize(9f);
                                        t.Cell().Element(VCell).Text(string.IsNullOrWhiteSpace(dateStr) ? "-" : dateStr).FontSize(9f);
                                        t.Cell().Element(KCell).Text("Invoice #").Bold().FontSize(9f);
                                        t.Cell().Element(VCell).Text(data.InvNo ?? "-").FontSize(9f);
                                        t.Cell().Element(KCell).Text("Printed on").Bold().FontSize(9f);
                                        t.Cell().Element(VCell).Text(printedStr).FontSize(9f);
                                    });
                                });
                            });

                            // Bill To & Ship To (tall boxes with PAN/GST at bottom, matching SaleIndiaFormat.js)
                            col.Item().PaddingTop(8).Row(row =>
                            {
                                void RenderBillShip(IContainer box, string heading)
                                {
                                    box.Border(0.9f).BorderColor("#A2A1A1").Column(c =>
                                    {
                                        c.Item().Background("#BFBFBF").BorderBottom(0.9f).BorderColor("#8F8F8F").Padding(4).AlignCenter().Text(heading).Bold().FontSize(9f);
                                        c.Item().Padding(5).Column(body =>
                                        {
                                            body.Item().MinHeight(48).Column(p =>
                                            {
                                                p.Item().PaddingBottom(3).Text(data.PartyName ?? "-").Bold().FontSize(9.5f);
                                                if (!string.IsNullOrWhiteSpace(data.AddressLine1)) p.Item().Text(data.AddressLine1).FontSize(8.2f);
                                                if (!string.IsNullOrWhiteSpace(data.AddressLine2)) p.Item().Text(data.AddressLine2).FontSize(8.2f);
                                                if (!string.IsNullOrWhiteSpace(data.AddressLine3)) p.Item().Text(data.AddressLine3).FontSize(8.2f);
                                            });
                                            body.Item().PaddingTop(6).Column(tax =>
                                            {
                                                tax.Item().Text($"PAN : {company.CompanyPANNo}").FontSize(7.2f);
                                                tax.Item().Text($"GST : {company.CompanyGSTNo}").FontSize(7.2f);
                                            });
                                        });
                                    });
                                }
                                row.RelativeItem(4.4f).Element(c => RenderBillShip(c, "Bill To"));
                                row.RelativeItem(1.2f);
                                row.RelativeItem(4.4f).Element(c => RenderBillShip(c, "Ship To"));
                            });

                            // 6-col Meta Strip matching SaleIndiaFormat.js
                            col.Item().PaddingTop(8).Table(meta =>
                            {
                                meta.ColumnsDefinition(cols => { for (int i = 0; i < 6; i++) cols.RelativeColumn(); });
                                static IContainer MTh(IContainer c) => c.Background("#BFBFBF").Border(0.9f).BorderColor("#A2A1A1").Padding(4).AlignCenter();
                                static IContainer MTd(IContainer c) => c.Border(0.9f).BorderColor("#A2A1A1").Padding(4).MinHeight(20).AlignCenter().AlignMiddle();

                                foreach (var h in new[] { "Sales Person", "Terms", "Due Date", "Ship Via", "Ship Date", "Tracking No" })
                                    meta.Cell().Element(MTh).Text(h).Bold().FontSize(7.2f);

                                meta.Cell().Element(MTd).Text(data.SalesPersons ?? "").FontSize(7.5f);
                                meta.Cell().Element(MTd).Text(data.DueDays.ToString(CultureInfo.InvariantCulture)).FontSize(7.5f);
                                meta.Cell().Element(MTd).Text(dueStr).FontSize(7.5f);
                                meta.Cell().Element(MTd).Text(data.ShipVia ?? "").FontSize(7.5f);
                                meta.Cell().Element(MTd).Text("").FontSize(7.5f);
                                meta.Cell().Element(MTd).Text(data.Tracking ?? "").FontSize(7.5f);
                            });

                            // 15-col Stone Table + GST Totals Block matching SaleIndiaFormat.js
                            col.Item().PaddingTop(6).Table(table =>
                            {
                                table.ColumnsDefinition(cols =>
                                {
                                    cols.RelativeColumn(0.65f); // Sr No
                                    cols.RelativeColumn(1.25f); // StoneID
                                    cols.RelativeColumn(0.75f); // Lab
                                    cols.RelativeColumn(1.45f); // CertNo
                                    cols.RelativeColumn(0.75f); // Shp
                                    cols.RelativeColumn(0.7f);  // Col
                                    cols.RelativeColumn(0.75f); // Cla
                                    cols.RelativeColumn(0.65f); // Cut
                                    cols.RelativeColumn(0.65f); // Pol
                                    cols.RelativeColumn(0.65f); // Sym
                                    cols.RelativeColumn(0.6f);  // FL
                                    cols.RelativeColumn(0.9f);  // Cts
                                    cols.RelativeColumn(1.05f); // Rate
                                    cols.RelativeColumn(0.8f);  // Back
                                    cols.RelativeColumn(1.35f); // Amt
                                });

                                static IContainer Th(IContainer c) => c.Background("#BFBFBF").Border(0.9f).BorderColor("#A2A1A1").Padding(3).AlignCenter().AlignMiddle();
                                static IContainer Td(IContainer c) => c.Border(0.9f).BorderColor("#A2A1A1").Padding(2.5f).AlignMiddle();

                                table.Header(h =>
                                {
                                    foreach (var title in new[] { "Sr No", "StoneID", "Lab", "CertNo", "Shp", "Col", "Cla", "Cut", "Pol", "Sym", "FL", "Cts", "Rate", "Back", "Amt" })
                                        h.Cell().Element(Th).Text(title).Bold().FontSize(6.6f);
                                });

                                foreach (var item in pageItems)
                                {
                                    srNo++;
                                    double rate = item.Rate > 0 ? item.Rate : item.PricePerCarat;
                                    double amt = item.MasterCurrencyAmount > 0 ? item.MasterCurrencyAmount : item.Amount;

                                    table.Cell().Element(Td).AlignCenter().Text(srNo.ToString(CultureInfo.InvariantCulture)).FontSize(6.8f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.StockNo ?? "").FontSize(6.8f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.CertId ?? "").FontSize(6.8f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.CertificateNo ?? "").FontSize(6.6f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.ShapeId ?? "").FontSize(6.8f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.ColorId ?? "").FontSize(6.8f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.ClarityId ?? "").FontSize(6.8f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.PropId ?? "").FontSize(6.8f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.PolishId ?? "").FontSize(6.8f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.SymId ?? "").FontSize(6.8f);
                                    table.Cell().Element(Td).AlignCenter().Text(item.FLId ?? "").FontSize(6.8f);
                                    table.Cell().Element(Td).AlignCenter().Text(FormatCarat(item.Weight, ctFmt)).FontSize(6.8f);
                                    table.Cell().Element(Td).AlignCenter().Text(FormatFixed(rate, dec)).FontSize(6.8f);
                                    table.Cell().Element(Td).AlignCenter().Text(FormatBack(item.Back)).FontSize(6.8f);
                                    table.Cell().Element(Td).AlignCenter().Text(FormatFixed(amt, dec)).FontSize(6.8f);
                                }

                                if (isLastPage)
                                {
                                    // Row 1: Total Carats (colSpan 11) | Amt Rs / CGST / SGST / IGST labels (colSpan 2) | Amounts (colSpan 2)
                                    table.Cell().ColumnSpan(11).Border(0.9f).BorderColor("#A2A1A1").PaddingHorizontal(8).PaddingVertical(6).AlignMiddle().Row(r =>
                                    {
                                        r.RelativeItem().AlignLeft().Text("Total Carats :").Bold().FontSize(8.8f);
                                        r.RelativeItem().AlignRight().Text(FormatCarat(totalWeight, ctFmt)).Bold().FontSize(8.8f);
                                    });

                                    table.Cell().ColumnSpan(2).Border(0.9f).BorderColor("#A2A1A1").PaddingHorizontal(6).PaddingVertical(4).Column(lc =>
                                    {
                                        lc.Item().PaddingVertical(1).Text("Amt Rs.").Bold().FontSize(7.2f);
                                        lc.Item().PaddingVertical(1).Row(r =>
                                        {
                                            r.AutoItem().Text("CGST:").Bold().FontSize(7f);
                                            r.RelativeItem().AlignRight().Text($"{FormatFixed(data.CGSTPer, 2)}%").FontSize(7f);
                                        });
                                        lc.Item().PaddingVertical(1).Row(r =>
                                        {
                                            r.AutoItem().Text("SGST:").Bold().FontSize(7f);
                                            r.RelativeItem().AlignRight().Text($"{FormatFixed(data.SGSTPer, 2)}%").FontSize(7f);
                                        });
                                        lc.Item().PaddingVertical(1).Row(r =>
                                        {
                                            r.AutoItem().Text("IGST:").Bold().FontSize(7f);
                                            r.RelativeItem().AlignRight().Text($"{FormatFixed(data.IGSTPer, 2)}%").FontSize(7f);
                                        });
                                    });

                                    table.Cell().ColumnSpan(2).Border(0.9f).BorderColor("#A2A1A1").PaddingHorizontal(6).PaddingVertical(4).Column(vc =>
                                    {
                                        vc.Item().PaddingVertical(0.5f).AlignRight().Text(FormatFixed(totalAmount, dec)).Bold().FontSize(8.2f);
                                        vc.Item().PaddingVertical(0.5f).AlignRight().Text(FormatFixed(data.CGSTAmount, dec)).Bold().FontSize(8.2f);
                                        vc.Item().PaddingVertical(0.5f).AlignRight().Text(FormatFixed(data.SGSTAmount, dec)).Bold().FontSize(8.2f);
                                        vc.Item().PaddingVertical(0.5f).AlignRight().Text(FormatFixed(data.IGSTAmount, dec)).Bold().FontSize(8.2f);
                                    });

                                    // Row 2: +/- Amt
                                    table.Cell().ColumnSpan(13).Text("");
                                    table.Cell().ColumnSpan(2).Border(0.9f).BorderColor("#A2A1A1").PaddingHorizontal(6).PaddingVertical(2.5f).Row(r =>
                                    {
                                        r.AutoItem().Text("+/- Amt").Bold().FontSize(7.2f);
                                        r.RelativeItem().AlignRight().Text(FormatFixed(plusMinus, dec)).Bold().FontSize(7.8f);
                                    });

                                    // Row 3: Final Amount
                                    table.Cell().ColumnSpan(13).Text("");
                                    table.Cell().ColumnSpan(2).Border(0.9f).BorderColor("#A2A1A1").PaddingHorizontal(6).PaddingVertical(3).AlignRight()
                                        .Text(FormatFixed(finalAmount, dec)).Bold().FontSize(9.5f);
                                }
                            });

                            if (isLastPage)
                            {
                                // Information paragraph (matches SaleIndiaFormat.js — only Information, not SaleConditions)
                                if (!string.IsNullOrWhiteSpace(information))
                                    col.Item().PaddingTop(10).Text(information).FontSize(7.8f).Justify();

                                // Payment Instruction (left 60%) + Signature (right 40%)
                                col.Item().PaddingTop(12).Row(r =>
                                {
                                    r.RelativeItem(6).Column(c =>
                                    {
                                        c.Item().PaddingBottom(8).Text("Payment Instruction:").Bold().FontSize(9.8f);
                                        c.Item().Table(bt =>
                                        {
                                            bt.ColumnsDefinition(cols => { cols.ConstantColumn(130); cols.RelativeColumn(); });
                                            void BankRow(string k, string? v)
                                            {
                                                bt.Cell().PaddingVertical(2).Text(k).Bold().FontSize(8.5f);
                                                bt.Cell().PaddingVertical(2).Text(v ?? "").FontSize(8.5f);
                                            }
                                            BankRow("Bank Name :", data.bnm);
                                            BankRow("Account No :", data.BankAccNo);
                                            BankRow("ABA Routing Number :", data.ABARoutingNumber);
                                            BankRow("Swift Code :", data.SwiftCode);
                                            BankRow("ZELLE Id :", data.ZelleID);
                                        });
                                    });

                                    r.RelativeItem(4).AlignBottom().AlignRight().PaddingBottom(4).Row(sr =>
                                    {
                                        sr.AutoItem().PaddingRight(10).Text("Signature").Bold().FontSize(9.8f);
                                        sr.ConstantItem(135).AlignBottom().PaddingBottom(2).LineHorizontal(0.85f).LineColor(Colors.Black);
                                    });
                                });
                            }
                        });

                        page.Footer().AlignRight().Text($"{idx + 1} / {pages.Count}").FontSize(9.5f);
                    });
                }
            }).GeneratePdf();
        }

        /// <summary>Matches React solitaireSale/SaleDubaiLocalFormat.js / SaleDubaiExportFormat.js / SaleDubaiNbfFormat.js.</summary>
        private static byte[] BuildSolitaireSaleDubaiPdf(
            SolitaireSalePrintViewDto data,
            List<SolitaireSalePrintItemDto> items,
            CompanyEmailSettings company,
            byte[]? logoBytes,
            string formatKey)
        {
            const int pageSize = 25;
            var pages = PaginateFixed(items, pageSize);
            int dec = company.AmountDecimals;
            string ctFmt = company.SolitaireCaratFormat;

            bool isExport = formatKey.Contains("export");
            bool isNbf = formatKey.Contains("nbf");
            bool includeLotCol = isExport || isNbf;

            double rate = data.MasterCurrencyRate > 0 ? data.MasterCurrencyRate : 1;
            double taxAmt = data.CGSTAmount + data.SGSTAmount + data.IGSTAmount;
            double finalTax = rate > 0 ? taxAmt / rate : 0;
            double totalWeight = items.Sum(i => i.Weight);
            double totalAmount = items.Sum(i => i.Amount > 0 ? i.Amount : i.MasterCurrencyAmount);
            double net = data.NetAmount > 0 ? data.NetAmount : totalAmount;
            double usdFinal = data.StockCurrencyFinalAmount > 0 ? data.StockCurrencyFinalAmount : net;
            double aedFinal = data.MasterCurrencyFinalAmount > 0 ? data.MasterCurrencyFinalAmount : (net * rate);

            string dateStr = isExport ? FormatDateLong(data.TrnDate) : FormatDateMmm(data.TrnDate);
            string dueStr = isExport ? FormatDateLong(data.DueDate) : FormatDateMmm(data.DueDate);
            string taxReg = !string.IsNullOrWhiteSpace(data.CompnyTaxRegisterNumber) ? data.CompnyTaxRegisterNumber : company.CompanyTaxRegNumber;
            string conditions = !string.IsNullOrWhiteSpace(company.SaleConditions) ? company.SaleConditions : FallbackMemoConditions;

            return Document.Create(doc =>
            {
                for (int idx = 0; idx < pages.Count; idx++)
                {
                    var pageItems = pages[idx];
                    bool isFirstPage = idx == 0;
                    bool isLastPage = idx == pages.Count - 1;
                    int srNo = idx * pageSize;

                    doc.Page(page =>
                    {
                        page.Size(PageSizes.Letter);
                        page.MarginHorizontal(22);
                        page.MarginVertical(18);
                        page.DefaultTextStyle(x => x.FontSize(8.2f).FontFamily("Verdana"));

                        page.Content().Column(col =>
                        {
                            // Dubai Header
                            col.Item().Row(row =>
                            {
                                if (logoBytes != null && logoBytes.Length > 0)
                                    row.ConstantItem(74).PaddingRight(8).AlignMiddle().Image(logoBytes).FitArea();

                                row.RelativeItem(4.8f).Column(c =>
                                {
                                    if (!string.IsNullOrWhiteSpace(company.CompanyName))
                                        c.Item().Text(company.CompanyName).Bold().FontSize(14f);
                                    if (!string.IsNullOrWhiteSpace(company.CompanyAddress))
                                        c.Item().PaddingTop(2).Text(company.CompanyAddress).FontSize(8f);
                                    c.Item().PaddingTop(6).Text($"Tax Registration Number :  {taxReg}").Bold().FontSize(7.8f);
                                });

                                row.RelativeItem(3.4f).Column(c =>
                                {
                                    c.Item().Text($"Tel : {company.CompanyPhone}").Bold().FontSize(7.8f);
                                    c.Item().Text($"Fax : {company.CompanyFax}").Bold().FontSize(7.8f);
                                    c.Item().Text($"Mobile : {(!string.IsNullOrWhiteSpace(company.CompanyMob) ? company.CompanyMob : company.CompanyPhone)}").Bold().FontSize(7.8f);
                                    c.Item().Text($"Email : {company.CompanyEmail}").Bold().FontSize(7.8f);
                                    c.Item().Text($"Website : {company.CompanyWebsite}").Bold().FontSize(7.8f);
                                });
                            });

                            // Dark tagline banner
                            col.Item().PaddingTop(6).Background(Colors.Black).PaddingVertical(3.5f).AlignCenter()
                                .Text("Diamond & Diamond Studded Jewellery Exporters, Importers & Manufacturers")
                                .FontColor(Colors.White).Bold().FontSize(8.5f);

                            if (isFirstPage)
                            {
                                col.Item().PaddingTop(5).AlignCenter().Text("TAX INVOICE").Bold().FontSize(10f);
                                col.Item().PaddingTop(4).Row(row =>
                                {
                                    row.RelativeItem(6.2f).Column(c =>
                                    {
                                        c.Item().Text(t => { t.Span("Invoice No : "); t.Span(data.InvNo ?? "").Bold(); });
                                        c.Item().PaddingTop(2).Text(t => { t.Span("To, "); t.Span(data.PartyName ?? "").Bold(); });
                                        c.Item().PaddingTop(2).Text(t => { t.Span("Address : "); t.Span(data.AddressLine1 ?? "").Bold(); });
                                        c.Item().PaddingTop(2).Text(t =>
                                        {
                                            t.Span("Contact No : "); t.Span(data.Mobile ?? "").Bold();
                                            t.Span("    Contact Person : "); t.Span(data.ContactPerson ?? "").Bold();
                                        });
                                    });
                                    row.RelativeItem(3.8f).Column(c =>
                                    {
                                        c.Item().Text(t => { t.Span("Invoice Date : "); t.Span(dateStr).Bold(); });
                                        c.Item().PaddingTop(2).Text(t => { t.Span("Terms : "); t.Span(data.DueDays.ToString(CultureInfo.InvariantCulture)).Bold(); });
                                        c.Item().PaddingTop(2).Text(t => { t.Span("Due Date : "); t.Span(dueStr).Bold(); });
                                        c.Item().PaddingTop(2).Text(t => { t.Span(isExport ? "Shipped By :- " : "Through : "); t.Span(!string.IsNullOrWhiteSpace(data.Through) ? data.Through : (data.ShipVia ?? "")).Bold(); });
                                    });
                                });
                            }
                            else
                            {
                                col.Item().PaddingTop(4).Row(r =>
                                {
                                    r.RelativeItem().Text($"Invoice No: {data.InvNo ?? "-"}").Bold().FontSize(8f);
                                    r.RelativeItem().AlignRight().Text($"Invoice Date: {dateStr}").Bold().FontSize(8f);
                                });
                            }

                            // Table matching SaleDubaiLocalFormat / Export / NBF
                            col.Item().PaddingTop(6).Table(table =>
                            {
                                table.ColumnsDefinition(cols =>
                                {
                                    cols.RelativeColumn(0.65f); // Sr.No.
                                    if (includeLotCol) cols.RelativeColumn(1.1f); // Lot No.
                                    cols.RelativeColumn(3.1f);  // Description
                                    cols.RelativeColumn(1.05f); // RapPrice
                                    cols.RelativeColumn(0.9f);  // Discount
                                    cols.RelativeColumn(0.65f); // Pkts
                                    cols.RelativeColumn(0.95f); // Carats
                                    cols.RelativeColumn(1.2f);  // Price/Cts
                                    cols.RelativeColumn(1.3f);  // Amount
                                });

                                static IContainer Th(IContainer c) => c.Background("#C0C0C0").Border(0.9f).BorderColor("#454545").Padding(3).AlignCenter().AlignMiddle();
                                static IContainer Td(IContainer c) => c.Border(0.8f).BorderColor("#454545").Padding(2.5f).AlignMiddle();

                                table.Header(h =>
                                {
                                    h.Cell().Element(Th).Text("Sr.No.").Bold().FontSize(7f);
                                    if (includeLotCol) h.Cell().Element(Th).Text("Lot No.").Bold().FontSize(7f);
                                    h.Cell().Element(Th).Text("Description").Bold().FontSize(7f);
                                    h.Cell().Element(Th).Text("RapPrice").Bold().FontSize(7f);
                                    h.Cell().Element(Th).Text("Discount").Bold().FontSize(7f);
                                    h.Cell().Element(Th).Text("Pkts").Bold().FontSize(7f);
                                    h.Cell().Element(Th).Text("Carats").Bold().FontSize(7f);
                                    h.Cell().Element(Th).Text("Price/Cts(US $)").Bold().FontSize(7f);
                                    h.Cell().Element(Th).Text("Amount(US $)").Bold().FontSize(7f);
                                });

                                foreach (var item in pageItems)
                                {
                                    srNo++;
                                    int qty = item.Qty > 0 ? item.Qty : 1;
                                    double rap = item.MRP > 0 ? item.MRP : item.Rate;
                                    double pricePerCt = item.PricePerCarat > 0 ? item.PricePerCarat : item.Rate;
                                    double amt = item.Amount > 0 ? item.Amount : item.MasterCurrencyAmount;
                                    string desc = BuildSolitaireDescription(item.Description, item.StockNo, item.ShapeId, item.ColorId, item.ClarityId, item.PropId, item.PolishId, item.SymId, item.FLId, item.CertId, item.CertificateNo);

                                    table.Cell().Element(Td).AlignCenter().Text(srNo.ToString(CultureInfo.InvariantCulture)).FontSize(7.5f);
                                    if (includeLotCol) table.Cell().Element(Td).AlignCenter().Text(item.StockNo ?? "").FontSize(7.5f);
                                    table.Cell().Element(Td).AlignLeft().Text(desc).FontSize(7.3f);
                                    table.Cell().Element(Td).AlignCenter().Text(FormatFixed(rap, dec)).FontSize(7.5f);
                                    table.Cell().Element(Td).AlignCenter().Text(FormatBack(item.Back)).FontSize(7.5f);
                                    table.Cell().Element(Td).AlignCenter().Text(qty.ToString(CultureInfo.InvariantCulture)).FontSize(7.5f);
                                    table.Cell().Element(Td).AlignCenter().Text(FormatCarat(item.Weight, ctFmt)).FontSize(7.5f);
                                    table.Cell().Element(Td).AlignRight().Text(FormatMoney(pricePerCt, dec)).FontSize(7.5f);
                                    table.Cell().Element(Td).AlignRight().Text(FormatMoney(amt, dec)).FontSize(7.5f);
                                }

                                if (isLastPage)
                                {
                                    uint leadCols = (uint)(includeLotCol ? 6 : 5);
                                    table.Cell().ColumnSpan(leadCols).BorderTop(0.9f).BorderLeft(0.9f).BorderColor("#454545").Text("");
                                    table.Cell().Element(Td).AlignCenter().Text(FormatCarat(totalWeight, ctFmt)).Bold().FontSize(7.8f);
                                    table.Cell().Element(Td).AlignCenter().Text("Total").Bold().FontSize(7.5f);
                                    table.Cell().Element(Td).AlignRight().Text(FormatMoney(totalAmount, dec)).Bold().FontSize(7.8f);

                                    table.Cell().ColumnSpan(leadCols - 2).Element(Td).Text("");
                                    table.Cell().ColumnSpan(3).Element(Td).AlignRight().Text($"1 USD = {FormatFixed(rate, 2)} AED").Bold().FontSize(7.5f);
                                    table.Cell().Element(Td).AlignCenter().Text("Total USD").Bold().FontSize(7.2f);
                                    table.Cell().Element(Td).AlignCenter().Text("Total AED").Bold().FontSize(7.2f);
                                }
                            });

                            if (isLastPage)
                            {
                                // Payment Details (left) + Gross / Tax / Total USD & AED (right)
                                col.Item().PaddingTop(6).Row(r =>
                                {
                                    r.RelativeItem(5.5f).Column(c =>
                                    {
                                        c.Item().Text("Payment Details :").Bold().FontSize(7.8f);
                                        c.Item().PaddingTop(2).Table(bt =>
                                        {
                                            bt.ColumnsDefinition(cols => { cols.ConstantColumn(92); cols.RelativeColumn(); });
                                            void PayRow(string k, string? v)
                                            {
                                                bt.Cell().PaddingVertical(1).Text(k).Bold().FontSize(7.3f);
                                                bt.Cell().PaddingVertical(1).Text($"- {v ?? ""}").Bold().FontSize(7.3f);
                                            }
                                            PayRow("Company Name", company.CompanyName);
                                            PayRow("Account Number", data.BankAccNo);
                                            PayRow("Swift Code", data.SwiftCode);
                                            PayRow("Bank Name", data.bnm);
                                            PayRow("Bank Address", data.BankAddress1);
                                            PayRow("Iban No", data.IbanNo);
                                        });
                                    });

                                    r.RelativeItem(4.5f).Table(st =>
                                    {
                                        st.ColumnsDefinition(cols => { cols.RelativeColumn(4); cols.RelativeColumn(3); cols.RelativeColumn(3); });
                                        static IContainer STd(IContainer c) => c.Border(0.8f).BorderColor("#454545").Padding(3).AlignCenter().AlignMiddle();

                                        st.Cell().Element(STd).Text("Gross Amount").Bold().FontSize(7.5f);
                                        st.Cell().Element(STd).Text(FormatMoney(net, dec)).Bold().FontSize(7.5f);
                                        st.Cell().Element(STd).Text(FormatMoney(net * rate, dec)).Bold().FontSize(7.5f);

                                        st.Cell().Element(STd).Text("Tax Amount").Bold().FontSize(7.5f);
                                        st.Cell().Element(STd).Text(FormatMoney(finalTax, dec)).Bold().FontSize(7.5f);
                                        st.Cell().Element(STd).Text(FormatMoney(finalTax * rate, dec)).Bold().FontSize(7.5f);

                                        st.Cell().Element(STd).Text("Total Amount").Bold().FontSize(7.5f);
                                        st.Cell().Element(STd).Text(FormatMoney(usdFinal, dec)).Bold().FontSize(7.5f);
                                        st.Cell().Element(STd).Text(FormatMoney(aedFinal, dec)).Bold().FontSize(7.5f);
                                    });
                                });

                                col.Item().PaddingTop(8).Text(conditions).FontSize(7f).Justify();
                                col.Item().PaddingTop(20).Row(r =>
                                {
                                    r.RelativeItem(4).Column(c =>
                                    {
                                        c.Item().LineHorizontal(1.0f).LineColor(Colors.Black);
                                        c.Item().PaddingTop(3).Text("Buyer's signature & Co. Stamp confirming the purchase of above mentioned goods as per terms set out.").Bold().FontSize(7.2f);
                                    });
                                    r.RelativeItem(2.5f).AlignCenter().Column(c =>
                                    {
                                        c.Item().AlignCenter().Text("THANK YOU").Bold().FontSize(10f);
                                        c.Item().PaddingTop(3).AlignCenter().Text("FOR DOING BUSINESS WITH US").FontSize(7.5f);
                                    });
                                    r.RelativeItem(3.5f).AlignCenter().Text($"For {company.CompanyName}").Bold().FontSize(9.5f);
                                });

                                col.Item().PaddingTop(8).Background(Colors.Black).PaddingVertical(3).AlignCenter()
                                    .Text("The right source for quality & consistency…")
                                    .FontColor(Colors.White).Bold().FontSize(8.5f);
                            }
                        });

                        page.Footer().AlignCenter().Text($"Page {idx + 1} of {pages.Count}").Bold().FontSize(8f);
                    });
                }
            }).GeneratePdf();
        }
    }
}


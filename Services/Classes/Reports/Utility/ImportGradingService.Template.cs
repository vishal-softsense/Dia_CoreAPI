using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Dia_CoreAPI.DTOs.Reports.Utility;
using OfficeOpenXml;
using OfficeOpenXml.DataValidation;
using OfficeOpenXml.Style;

namespace Dia_CoreAPI.Services.Classes.Reports.Utility
{
    public partial class ImportGradingService
    {
        private static readonly string[] ParcelHeaders =
        {
            "LotNo", "ItemName", "Category", "ProductType", "ItemGroupId", "ShapeId", "SieveId", "SizeId",
            "ColorId", "ClarityId", "Pcs", "Opening Carat", "AskingRate", "AskingAmount", "PurchaseRate",
            "PurchaseAmount", "MasterCurrencyRate", "MasterCurrencyAmount", "StockCurrencyRate",
            "StockCurrencyAmount", "ActualRate", "ActualAmount"
        };

        private static readonly object[][] ParcelSampleRows =
        {
            new object[] { "P10001", "RD WH Coll +6.5", "", "", "", "RD", "7.00 MM", "+6.5", "WH", "Coll", 101, 15.25, 750, 11437.5, 700, 10675, 82.5145, 880842.2875, 1, 10675, 725, 11056.25 },
            new object[] { "P10002", "BUG WH CA 2.00 MM", "", "", "", "BUG", "2.25 MM", "2.00 MM", "WH", "CA", 25, 5.24, 500, 2620, 450, 2358, 81.5351, 192259.7658, 1, 2358, 525, 2751 },
            new object[] { "P10003", "BUG WH CA 2.00 MM", "", "", "", "BUG", "2.25 MM", "2.00 MM", "WH", "CA", 36, 7.25, 500, 3625, 450, 3262.5, 81.5351, 266008.26375, 1, 3262.5, 525, 3806.25 }
        };

        private static readonly string[] SolitaireHeaders =
        {
            "LotNo", "ItemName", "Category", "ProductType", "ItemGroupId", "ShapeId", "SieveId", "SizeId", "ColorId", "ClarityId",
            "Pcs", "Opening Carat", "MRP", "Back", "AskingRate", "AskingAmount", "BoxName", "BoxRate", "CertId", "CertificateNo",
            "PropId", "PolishId", "SymId", "FLId", "FLColor", "HAID", "FancyColor", "FancyColorIntensity", "FancyColorOvertone", "L",
            "W", "D", "Diameter", "Measurement", "LWRatio", "TotDepth", "TablePer", "CrownHeight", "CrownAngle", "PavilionDepth",
            "PavilionHeight", "PavilionPer", "GirdleMin", "GirdleMax", "GirdleMinMS", "GirdleMaxMS", "GirdleCondition", "GirdlePer",
            "CuletId", "CuletCondition", "StrLn", "LrHalf", "KeyToSymbols", "LABComments", "Instruction", "LaserInscription",
            "LaserInscriptionText", "LABIssueDate", "LABResultDate", "LabReportDate", "BrownId", "GreenId", "MilkyId", "LusterId",
            "NattsId", "ButhId", "TableInclusion", "CrownInclusion", "OIT", "OIG", "OIC", "OIP", "EyeClean", "PolishFeatures",
            "SymFeatures", "ShadeId", "IdealImagePath", "AsetImagePath", "HeartsImagePath", "ArrowsImagePath", "B2BVideoPath",
            "B2CVideoPath", "B2BDNAPagePath", "B2CDNAPagePath", "CertificatePath", "PlottingImagePath", "PurchaseDate",
            "RateReviseDate", "NewArrivalDate", "PublicRemarks", "PrivateRemarks", "AdminRemarks", "MfgSeriesID", "MfgPacketID",
            "CertExpense", "Status", "NotShow", "SupplierLotNo", "TableBlack", "CurCode", "City", "State", "Country",
            "PurchaseCarats", "PurchaseMRP", "PurchaseBack", "PurchaseRate", "Less1", "Less2", "Less3", "PurchaseAmount",
            "PDollorRate", "MasterCurrencyRate", "MasterCurrencyAmount", "StockCurrencyRate", "StockCurrencyAmount", "AdatPer",
            "Brokerper", "ActualBack", "ActualRate", "ActualAmount", "B2BBack", "B2BRate", "B2CBack", "B2CRate",
            "BottomBack", "BottomRate", "Video", "ImagePath", "VideoPath", "DNA Page Path", "MinesId", "Rfidcode"
        };

        private static readonly object[][] SolitaireSampleRows =
        {
            new object[]
            {
                "A10001", "RD H VS1 1.00 CRT UP A10001", "", "", "", "RD", "", "1.00 CRT UP", "H", "VS1",
                1, 1.02, 22000, -30, 15400, 15708, "", "", "GIA", "56241258412",
                "EX", "EX", "EX", "None", "", "", "", "", "", 5.25,
                5.26, 3.25, 5.26, "5.25-5.26x3.25", 1.01, 62.51, 58.00, 15.5, 36.5, 41.00,
                43.00, 0, "", "", "", "", "Slightly Faceted", 4.00,
                "None", "", 0, 0, "Crystal", "Additional Feather", "", 1,
                "GIA 56241258412", "", "1/Mar/24", "10/Mar/24", "None", "None", "None", "",
                "", "", "", "", "", "", "", "", 100, "",
                "", "", "https://www.diasense.com/diamondimages/IdealImage/A10001.jpg", "https://www.diasense.com/diamondimages/AsetImage/A10001.jpg", "https://www.diasense.com/diamondimages/HeartImage/A10001.jpg", "https://www.diasense.com/diamondimages/ArrowImage/A10001.jpg", "https://www.diasense.com/diamondimages/B2BVideo/A10001.mp4",
                "https://www.diasense.com/diamondimages/B2CVideo/A10001.mp4", "https://www.diasense.com/DiamondDNAB2B/A10001.aspx", "https://www.diasense.com/DiamondDNAB2C/A10001.aspx", "https://www.diasense.com/Cert/A10001.pdf", "https://www.diasense.com/diamondimages/plotting/A10001.jpg", "1-Jan-24",
                "5-May-24", "1-Jan-24", "", "", "", "M1", 101,
                25, "S", 0, "", "", 7, "Mumbai", "Maharashtra", "India",
                1.02, 21000, -35.00, 13650, -1, 0, 0, 13783.77,
                82.5145, 82.5145, 1137360.889665, 1, 13783.77, 2,
                1, -32, 14280, 14565.6, -30, 14700, -20, 16800,
                -33, 14070, 1, "https://www.diasense.com/diamondimages/Image/A10001.jpg", "https://www.diasense.com/Video/A10001.mp4", "https://www.diasense.com/DiamondDNAB2B/A10001.aspx", "DTC", ""
            },
            new object[]
            {
                "A10002", "RD D IF 0.90 CRT UP A10002", "", "", "", "RD", "", "0.90 CRT UP", "D", "IF",
                1, 0.93, 15000, -35, 9750, 9067.5, "", "", "IGI", "12124578450",
                "EX", "EX", "EX", "None", "", "", "", "", "", 5.09,
                5.11, 3.15, 5.11, "5.09-5.11x3.15", 1.02, 62.49, 58.00, 15.5, 36.5, 41.00,
                43.00, 0, "", "", "", "", "Slightly Faceted", 4.00,
                "None", "", 0, 0, "Pinpoint", "Additional Feather", "", 1,
                "IGI 12124578450", "", "10/Mar/24", "20-Mar-24", "None", "None", "None", "",
                "", "", "", "", "", "", "", "", 100, "",
                "", "", "https://www.diasense.com/diamondimages/IdealImage/A10002.jpg", "https://www.diasense.com/diamondimages/AsetImage/A10002.jpg", "https://www.diasense.com/diamondimages/HeartImage/A10002.jpg", "https://www.diasense.com/diamondimages/ArrowImage/A10002.jpg", "https://www.diasense.com/diamondimages/B2BVideo/A10002.mp4",
                "https://www.diasense.com/diamondimages/B2CVideo/A10002.mp4", "https://www.diasense.com/DiamondDNAB2B/A10002.aspx", "https://www.diasense.com/DiamondDNAB2C/A10002.aspx", "https://www.diasense.com/Cert/A10002.pdf", "https://www.diasense.com/diamondimages/plotting/A10002.jpg", "5-Jan-24",
                "25-May-24", "5-Jan-24", "", "", "", "M2", 102,
                30, "S", 0, "", "", 7, "Mumbai", "Maharashtra", "India",
                0.93, 14000, -40.00, 8400, -1, 0, 0, 7733.88,
                81.5351, 81.5351, 630582.679188, 1, 7733.88, 2,
                1, -41, 8260, 7681.8, -35, 9100, -25, 10500,
                -42, 8120, 1, "https://www.diasense.com/diamondimages/Image/A10002.jpg", "https://www.diasense.com/Video/A10002.mp4", "https://www.diasense.com/DiamondDNAB2B/A10002.aspx", "ALROSA", ""
            }
        };

        public async Task<(bool Success, byte[]? FileBytes, string FileName, string? ErrorMessage)> DownloadStockTemplateAsync(
            string stockType,
            string companyId,
            string userTypeId,
            string contentRootPath)
        {
            int insertPerm = await CheckUserPermissionAsync(userTypeId, FormName, "insert", companyId);
            int selectPerm = insertPerm == 1 ? 1 : await CheckUserPermissionAsync(userTypeId, FormName, "select", companyId);
            if (insertPerm != 1 && selectPerm != 1)
                return (false, null, string.Empty, "You are not authorized to perform this task.");

            var normalized = (stockType ?? string.Empty).Trim().ToLowerInvariant();
            bool isParcel = normalized == "parcel";
            bool isSolitaire = normalized == "solitaire";
            if (!isParcel && !isSolitaire)
                return (false, null, string.Empty, "Invalid stock template type. Expected 'parcel' or 'solitaire'.");

            string fileName = isParcel ? "ParcelStockData.xlsx" : "SolitaireStockData.xlsx";
            var (categories, productTypes) = await _repository.GetItemClassificationMastersAsync(companyId);

            ExcelPackage.LicenseContext = LicenseContext.NonCommercial;

            var existingTemplatePath = ResolveExistingTemplatePath(contentRootPath, fileName);
            using var package = existingTemplatePath != null
                ? new ExcelPackage(new FileInfo(existingTemplatePath))
                : new ExcelPackage();

            var sheet = package.Workbook.Worksheets.FirstOrDefault() ?? package.Workbook.Worksheets.Add("Sheet1");
            int sampleRowCount;

            if (existingTemplatePath == null || sheet.Dimension == null)
            {
                var headers = isParcel ? ParcelHeaders : SolitaireHeaders;
                var samples = isParcel ? ParcelSampleRows : SolitaireSampleRows;
                PopulateBaseTemplateSheet(sheet, headers, samples);
                sampleRowCount = samples.Length;
            }
            else
            {
                sampleRowCount = Math.Max(0, (sheet.Dimension?.End.Row ?? 1) - 1);
                if (sampleRowCount == 0)
                    sampleRowCount = isParcel ? ParcelSampleRows.Length : SolitaireSampleRows.Length;
            }

            ApplyDynamicClassificationSamples(sheet, sampleRowCount, categories, productTypes);
            BuildMasterValuesReferenceSheet(package, categories, productTypes);
            ApplyHeaderNotesAndDropdownValidation(sheet, categories, productTypes);

            return (true, package.GetAsByteArray(), fileName, null);
        }

        private static string? ResolveExistingTemplatePath(string contentRootPath, string fileName)
        {
            if (string.IsNullOrWhiteSpace(contentRootPath))
                return null;

            var candidate = Path.Combine(contentRootPath, "wwwroot", "excelfolder", fileName);
            return File.Exists(candidate) ? candidate : null;
        }

        private static void PopulateBaseTemplateSheet(ExcelWorksheet sheet, string[] headers, object[][] sampleRows)
        {
            for (int col = 0; col < headers.Length; col++)
            {
                var cell = sheet.Cells[1, col + 1];
                cell.Value = headers[col];
                cell.Style.Font.Bold = true;
            }

            for (int rowIdx = 0; rowIdx < sampleRows.Length; rowIdx++)
            {
                var row = sampleRows[rowIdx];
                for (int col = 0; col < row.Length; col++)
                    sheet.Cells[rowIdx + 2, col + 1].Value = row[col];
            }

            for (int col = 1; col <= Math.Min(headers.Length, 25); col++)
                sheet.Column(col).AutoFit(12, 36);
        }

        private static void ApplyDynamicClassificationSamples(
            ExcelWorksheet sheet,
            int sampleRowCount,
            List<MasterOptionItemDto> categories,
            List<MasterOptionItemDto> productTypes)
        {
            int rowsToFill = Math.Max(sampleRowCount, 1);
            for (int i = 0; i < rowsToFill; i++)
            {
                int excelRow = i + 2;
                if (categories.Count > 0)
                    sheet.Cells[excelRow, 3].Value = categories[i % categories.Count].Id;
                if (productTypes.Count > 0)
                    sheet.Cells[excelRow, 4].Value = productTypes[i % productTypes.Count].Id;
            }
        }

        private static void BuildMasterValuesReferenceSheet(
            ExcelPackage package,
            List<MasterOptionItemDto> categories,
            List<MasterOptionItemDto> productTypes)
        {
            const string refSheetName = "MasterValues";
            var existing = package.Workbook.Worksheets[refSheetName];
            if (existing != null)
                package.Workbook.Worksheets.Delete(existing);

            var refSheet = package.Workbook.Worksheets.Add(refSheetName);

            refSheet.Cells[1, 1].Value = "Category (Enter in Col C)";
            refSheet.Cells[1, 2].Value = "Category Name";
            refSheet.Cells[1, 4].Value = "ProductType (Enter in Col D)";
            refSheet.Cells[1, 5].Value = "ProductType Name";

            foreach (var col in new[] { 1, 2, 4, 5 })
            {
                var headerCell = refSheet.Cells[1, col];
                headerCell.Style.Font.Bold = true;
                headerCell.Style.Fill.PatternType = ExcelFillStyle.Solid;
                headerCell.Style.Fill.BackgroundColor.SetColor(255, 64, 81, 137);
                headerCell.Style.Font.Color.SetColor(255, 255, 255, 255);
            }

            for (int i = 0; i < categories.Count; i++)
            {
                refSheet.Cells[i + 2, 1].Value = categories[i].Id;
                refSheet.Cells[i + 2, 2].Value = categories[i].Name;
            }

            for (int i = 0; i < productTypes.Count; i++)
            {
                refSheet.Cells[i + 2, 4].Value = productTypes[i].Id;
                refSheet.Cells[i + 2, 5].Value = productTypes[i].Name;
            }

            refSheet.Column(1).AutoFit(22, 40);
            refSheet.Column(2).AutoFit(22, 40);
            refSheet.Column(3).Width = 4;
            refSheet.Column(4).AutoFit(24, 40);
            refSheet.Column(5).AutoFit(22, 40);
        }

        private static void ApplyHeaderNotesAndDropdownValidation(
            ExcelWorksheet sheet,
            List<MasterOptionItemDto> categories,
            List<MasterOptionItemDto> productTypes)
        {
            if (categories.Count > 0)
            {
                var existingComment = sheet.Cells[1, 3].Comment;
                if (existingComment != null)
                    sheet.Comments.Remove(existingComment);

                var catComment = sheet.Cells[1, 3].AddComment(
                    "Valid DB Category values:\n" + string.Join("\n", categories.Select(c => "- " + c.Id)),
                    "DiaJew");
                catComment.AutoFit = true;

                var existingCatVal = sheet.DataValidations["C2:C1000"];
                if (existingCatVal != null)
                    sheet.DataValidations.Remove(existingCatVal);

                var catValidation = sheet.DataValidations.AddListValidation("C2:C1000");
                catValidation.Formula.ExcelFormula = $"MasterValues!$A$2:$A${categories.Count + 1}";
                catValidation.ShowErrorMessage = true;
                catValidation.ErrorStyle = ExcelDataValidationWarningStyle.warning;
                catValidation.ErrorTitle = "Invalid Category";
                catValidation.Error = "Please select a valid Category from the dropdown list (see MasterValues sheet).";
            }

            if (productTypes.Count > 0)
            {
                var existingComment = sheet.Cells[1, 4].Comment;
                if (existingComment != null)
                    sheet.Comments.Remove(existingComment);

                var ptComment = sheet.Cells[1, 4].AddComment(
                    "Valid DB ProductType values:\n" + string.Join("\n", productTypes.Select(p => "- " + p.Id)),
                    "DiaJew");
                ptComment.AutoFit = true;

                var existingPtVal = sheet.DataValidations["D2:D1000"];
                if (existingPtVal != null)
                    sheet.DataValidations.Remove(existingPtVal);

                var ptValidation = sheet.DataValidations.AddListValidation("D2:D1000");
                ptValidation.Formula.ExcelFormula = $"MasterValues!$D$2:$D${productTypes.Count + 1}";
                ptValidation.ShowErrorMessage = true;
                ptValidation.ErrorStyle = ExcelDataValidationWarningStyle.warning;
                ptValidation.ErrorTitle = "Invalid ProductType";
                ptValidation.Error = "Please select a valid ProductType from the dropdown list (see MasterValues sheet).";
            }
        }
    }
}

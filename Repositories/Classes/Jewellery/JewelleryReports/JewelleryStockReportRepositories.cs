using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Dia_CoreAPI.DataAccess;
using Dia_CoreAPI.DTOs.Jewellery.JewelleryReports;
using Dia_CoreAPI.DTOs.Masters;
using Dia_CoreAPI.DTOs.StockAccount;
using Dia_CoreAPI.Repositories.Interfaces.Jewellery.JewelleryReports;

namespace Dia_CoreAPI.Repositories.Classes.Jewellery.JewelleryReports
{
    public class JewelleryStockReportRepositories : IJewelleryStockReportRepository
    {
        private readonly ISqlDataAccess _db;

        public JewelleryStockReportRepositories(ISqlDataAccess db)
        {
            _db = db;
        }

        public async Task<IEnumerable<JewelleryStockSearchResponseDto>> GetJewelleryStockReportAsync(JewelleryStockSearchFilterDto filter, string companyId)
        {
            string dateVal = string.IsNullOrEmpty(filter.Date) ? DateTime.Now.ToString("yyyy-MM-dd") : filter.Date;
            string where = "";

            // Show Filter
            string? show = filter.Show;
            if (!string.IsNullOrEmpty(show) && show != "All")
            {
                if (show == "Sold")
                {
                    where += " And (CurStatus = ''Sold'' or Round((CONVERT(decimal(9,3),TotCarats + MemoIn )),3,1) = 0) ";
                }
                else if (show == "Unsold")
                {
                    where += " And (totcarats  + memoIn > 0.05 OR OnHandCarats > 0.05) ";
                }
            }

            // Status Filter
            string? status = filter.Status;
            if (!string.IsNullOrEmpty(status) && status != "All")
            {
                if (status == "OnHand")
                {
                    where += " And onhand>0.01 And CurStatus in (''S'') ";
                }
                else if (status == "OnMemo")
                {
                    where += " And CurStatus in (''M'',''I'',''L'',''PS'') ";
                }
                else if (status == "OnHand&Int.Memo")
                {
                    where += " And CurStatus in (''S'',''I'') ";
                }
                else if (status == "OnHand + Memo In")
                {
                    where += " And CurStatus in (''S'',''MI'') ";
                }
                else if (status == "OnHand + Party Hold")
                {
                    where += " And onhand>0.01 And CurStatus in (''S'',''PH'') ";
                }
                else if (status == "Memo In")
                {
                    where += " And CurStatus in (''MI'') ";
                }
                else if (status == "Party Hold")
                {
                    where += " And CurStatus in (''PH'') ";
                }
                else if (status == "All - Party Hold")
                {
                    where += " And CurStatus not in (''PH'') ";
                }
            }

            // Asking Rate / Amount Calculations
            float backPer = filter.BackPer;
            float backPlusMinus = filter.BackPlusMinus;
            float ratePer = filter.RatePer;
            float ratePlusMinus = filter.RatePlusMinus;

            string askingQry = "";
            if (backPer != 0)
            {
                askingQry = $" Rapa+(Rapa*({backPer})/100) AS AskingRate,(Rapa+(Rapa*({backPer})/100)) * Round((CONVERT(decimal(9,3),TotCarats + MemoIn )),3,1) AS AskingAmount,{backPer} As AskingBack ";
            }
            else if (backPlusMinus != 0)
            {
                askingQry = $" Rapa+(Rapa*(ViewStockReport.back+{backPlusMinus})/100) AS AskingRate,(Rapa+(Rapa*(ViewStockReport.back+{backPlusMinus})/100)) * Round((CONVERT(decimal(9,3),TotCarats + MemoIn )),3,1) AS AskingAmount,ViewStockReport.Back+{backPlusMinus} As AskingBack ";
            }
            else if (ratePer != 0)
            {
                askingQry = $" (ROUND(((Rate+(Rate*({ratePer})/100))/10)+.49,0))*10 AS AskingRate,(ROUND(((Rate+(Rate*({ratePer})/100))/10)+.49,0))*10 * Round((CONVERT(decimal(9,3),TotCarats + MemoIn )),3,1) AS AskingAmount,CASE WHEN Rapa = 0 OR Rapa IS NULL THEN 0 ELSE (ROUND(((Rate+(Rate*({ratePer})/100))/10)+.49,0))*10 * 100 / Rapa - 100 END AS AskingBack ";
            }
            else if (ratePlusMinus != 0)
            {
                askingQry = $" Rate+{ratePlusMinus} AS AskingRate, ((rate+{ratePlusMinus}) * Round((CONVERT(decimal(18,3),TotCarats + MemoIn )),3,1)) AS AskingAmount,CASE WHEN Rapa = 0 OR Rapa IS NULL THEN 0 ELSE ((((Rate+{ratePlusMinus} )*100) / Rapa) - 100) END As AskingBack ";
            }

            // StockId / LotNo / CertNo Filters
            if (!string.IsNullOrEmpty(filter.StockId))
            {
                string formattedStockId = filter.StockId.Replace("\r\n", ",").Replace("\n", ",").Replace(",", "'',''");
                if (filter.Filters == "LotNo")
                {
                    where += $" AND (LotNo IN (''{formattedStockId}''))";
                }
                else if (filter.Filters == "LotNo Not")
                {
                    where += $" AND (LotNo NOT IN (''{formattedStockId}''))";
                }
                else if (filter.Filters == "LotNo Like")
                {
                    where += $" AND (LotNo Like (''{formattedStockId}%''))";
                }
                else if (filter.Filters == "CertNo")
                {
                    where += $" AND ([JewelleryCerNo] IN (''{formattedStockId}''))";
                }
                else if (filter.Filters == "CertNo Not")
                {
                    where += $" AND ([JewelleryCerNo] NOT IN (''{formattedStockId}''))";
                }
            }

            // Jewellery Master Attributes
            if (!string.IsNullOrEmpty(filter.JewDesign))
            {
                where += $" And DesignName In ( ''{filter.JewDesign}'' )";
            }
            if (!string.IsNullOrEmpty(filter.JewCategory))
            {
                where += $" And Category In ( ''{filter.JewCategory}'' )";
            }
            if (!string.IsNullOrEmpty(filter.JewSubCategory))
            {
                where += $" And SubCategory In ( ''{filter.JewSubCategory}'' )";
            }
            if (filter.JewSize != 0)
            {
                where += $" And JewSize In ( ''{filter.JewSize}'' )";
            }
            if (!string.IsNullOrEmpty(filter.JewCertificate))
            {
                where += $" And LAB In ( ''{filter.JewCertificate}'' )";
            }
            if (!string.IsNullOrEmpty(filter.JewCertificateNo))
            {
                where += $" And JewelleryCerNo In ( ''{filter.JewCertificateNo}'' )";
            }
            if (!string.IsNullOrEmpty(filter.JewMetalType))
            {
                where += $" And MetalType In ( ''{filter.JewMetalType}'' )";
            }
            if (!string.IsNullOrEmpty(filter.JewColor))
            {
                where += $" And Color In ( ''{filter.JewColor}'' )";
            }
            if (!string.IsNullOrEmpty(filter.JewPurity))
            {
                where += $" And Purity In ( ''{filter.JewPurity}'' )";
            }

            // Diamond Sub-details Filters
            if (!string.IsNullOrEmpty(filter.DiamondType))
            {
                string diamondTypes = $"''{filter.DiamondType.Replace(",", "','")}''";
                where += $" AND JewCode IN ( SELECT D.JewCode FROM TabJewStockDiamondDetails D WHERE D.DiamondType IN ({diamondTypes}) )";
            }

            if (filter.DiamondShape != null && filter.DiamondShape.Count > 0)
            {
                string shapeStr = string.Join(",", filter.DiamondShape.Select(s => $"''{s.Trim()}''"));
                if (!string.IsNullOrEmpty(shapeStr))
                {
                    where += $" AND JewCode IN ( SELECT D.JewCode FROM TabJewStockDiamondDetails D WHERE D.DiamondShape IN ({shapeStr}) )";
                }
            }

            if (filter.DiamondSize != null && filter.DiamondSize.Count > 0)
            {
                string sizeStr = string.Join(",", filter.DiamondSize.Select(s => $"''{s.Trim()}''"));
                if (!string.IsNullOrEmpty(sizeStr))
                {
                    where += $" AND JewCode IN ( SELECT D.JewCode FROM TabJewStockDiamondDetails D WHERE D.DiamondSize IN ({sizeStr}) )";
                }
            }

            if (filter.DiamondColor != null && filter.DiamondColor.Count > 0)
            {
                string colorStr = string.Join(",", filter.DiamondColor.Select(s => $"''{s.Trim()}''"));
                if (!string.IsNullOrEmpty(colorStr))
                {
                    where += $" AND JewCode IN ( SELECT D.JewCode FROM TabJewStockDiamondDetails D WHERE D.DiamondColor IN ({colorStr}) )";
                }
            }

            if (filter.DiamondClarity != null && filter.DiamondClarity.Count > 0)
            {
                string clarityStr = string.Join(",", filter.DiamondClarity.Select(s => $"''{s.Trim()}''"));
                if (!string.IsNullOrEmpty(clarityStr))
                {
                    where += $" AND JewCode IN ( SELECT D.JewCode FROM TabJewStockDiamondDetails D WHERE D.DiamondClarity IN ({clarityStr}) )";
                }
            }

            string lotno = "";
            if (!string.IsNullOrWhiteSpace(filter.JewLotNo))
            {
                var lotTokens = filter.JewLotNo
                    .Replace("\r\n", "\n")
                    .Split(new[] { '\n', ',' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(x => x.Trim())
                    .Where(x => x.Length > 0)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                if (lotTokens.Count > 0)
                {
                    string lotIn = string.Join(",", lotTokens.Select(l => $"''{l.Replace("'", "''")}''"));
                    where += $" AND JewCode IN ( SELECT D.JewCode FROM TabJewStockDiamondDetails D WHERE LTRIM(RTRIM(D.DiamondLotNo)) IN ({lotIn}) )";
                }
            }
            string shape = "";
            string size = "";
            string color = "";
            string clarity = "";
            string diamondtype = "";

            string sql = $@" EXEC [GetJewelleryStockReportData] @Date = '''{dateVal}''',@AskingQry = '{askingQry}',@Where = '{where}',@ActionType = 'JewelleryStockReportNew',@LotNoFilter='{lotno}'," +
                $"@ShapeFilter = {PrepareFilter(shape)}," +
                $"@SizeFilter = {PrepareFilter(size)}," +
                $"@ColorFilter = {PrepareFilter(color)}," +
                $"@ClarityFilter = {PrepareFilter(clarity)}," +
                $"@DiamondType = {PrepareFilter(diamondtype)}";

            var reportData = (await _db.SelectRawSql<JewelleryStockReportItemDto>(sql, companyId)).ToList();

            var resultList = new List<JewelleryStockSearchResponseDto>();
            if (reportData.Count > 0)
            {
                // Optimization: Fetch all diamond details in a single query for all returned JewCodes
                var jewCodes = reportData.Select(x => x.JewCode).Distinct().ToList();
                var allDiamondDetails = new List<JewelleryStockDiamondDetailDto>();

                if (jewCodes.Count > 0)
                {
                    string jewCodeInClause = string.Join(",", jewCodes);
                    string diamondSql = $@" EXEC [GetALLMasterList] @Type='GetJewStockDiamond', @Where = ' AND JewCode IN ({jewCodeInClause})' ";
                    allDiamondDetails = (await _db.SelectRawSql<JewelleryStockDiamondDetailDto>(diamondSql, companyId)).ToList();
                }

                var diamondGroup = allDiamondDetails.GroupBy(x => x.JewCode).ToDictionary(g => g.Key, g => g.ToList());

                foreach (var item in reportData)
                {
                    List<JewelleryStockDiamondDetailDto> itemDiamonds = diamondGroup.TryGetValue(item.JewCode, out var details) ? details : new List<JewelleryStockDiamondDetailDto>();

                    var diamondDetails = itemDiamonds
                        .Where(x => x.DiamondType == "Natural Diamond" || x.DiamondType == "Lab Grown Diamond")
                        .ToList();

                    var stoneDetails = itemDiamonds
                        .Where(x => x.DiamondType == "Gem Stone")
                        .ToList();

                    resultList.Add(new JewelleryStockSearchResponseDto
                    {
                        Jewellery = item,
                        DiamondDetails = diamondDetails,
                        StoneDetails = stoneDetails
                    });
                }
            }

            return resultList;
        }

        public async Task<JewelleryStockDropdownsDto> GetJewelleryStockDropdownsAsync(string companyId)
        {
            // Typed ADO.NET mapping (same GetALLMasterList SPs as MVC) so JSON exposes CategoryID / MetalID / JewColorID correctly
            var categoriesTask = _db.SelectRawSql<JewCategoryMaster>("EXEC [GetALLMasterList] @Type='JewCategory', @Where = ''", companyId);
            var subCategoriesTask = _db.SelectRawSql<JewSubCategoryMaster>("EXEC [GetALLMasterList] @Type='JewSubCategory', @Where = ''", companyId);
            var metalsTask = _db.SelectRawSql<JewMetalMaster>("EXEC [GetALLMasterList] @Type='JewMetal', @Where = ''", companyId);
            var colorsTask = _db.SelectRawSql<JewColorMaster>("EXEC [GetALLMasterList] @Type='JewColor', @Where = ''", companyId);
            var masterDataTask = _db.SelectDataFromSP<BasicDataDto>("AllMasterDataForAdminStockSearch", new Dictionary<string, object>(), companyId);
            var itemMasterTask = _db.SelectDataFromSP<BasicDataDto>("GetAllMasterDataForItemMaster", new Dictionary<string, object>(), companyId);

            await Task.WhenAll(categoriesTask, subCategoriesTask, metalsTask, colorsTask, masterDataTask, itemMasterTask);

            return new JewelleryStockDropdownsDto
            {
                CategoryList = await categoriesTask,
                SubCategoryList = await subCategoriesTask,
                MetalTypeList = await metalsTask,
                JewColorList = await colorsTask,
                MasterDropdowns = await masterDataTask,
                ItemMasterDropdowns = await itemMasterTask
            };
        }

        public async Task<IEnumerable<BasicDataDto>> GetStockIdsAsync(string searchText, string companyId)
        {
            string strWhere = "";
            if (!string.IsNullOrEmpty(searchText))
            {
                searchText = searchText.Replace("\r\n", ",").Replace("\n", ",");
                strWhere += " AND Name IN (''" + searchText.Replace(",", "'',''") + "'') ";
            }

            string sql = $@" EXEC [GetJewStockDropdown] @strWhere = '{strWhere}' ";
            return await _db.SelectRawSql<BasicDataDto>(sql, companyId);
        }

        public async Task<IEnumerable<BasicDataDto>> GetLotNosAsync(string searchText, string companyId)
        {
            var conditions = new List<string>
            {
                "ISNULL(LTRIM(RTRIM(D.DiamondLotNo)), '') <> ''"
            };

            if (!string.IsNullOrWhiteSpace(searchText))
            {
                var tokens = searchText
                    .Replace("\r\n", "\n")
                    .Split(new[] { '\n', ',' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(x => x.Trim())
                    .Where(x => x.Length > 0)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                if (tokens.Count == 1)
                {
                    string safeToken = tokens[0].Replace("'", "''");
                    conditions.Add($"LTRIM(RTRIM(D.DiamondLotNo)) LIKE '%{safeToken}%'");
                }
                else if (tokens.Count > 1)
                {
                    string tokenIn = string.Join(",", tokens.Select(t => $"'{t.Replace("'", "''")}'"));
                    conditions.Add($"LTRIM(RTRIM(D.DiamondLotNo)) IN ({tokenIn})");
                }
            }

            string whereSql = string.Join(" AND ", conditions);
            string sql = $@"
                SELECT DISTINCT
                    LTRIM(RTRIM(D.DiamondLotNo)) AS [ID],
                    LTRIM(RTRIM(D.DiamondLotNo)) AS [Name],
                    LTRIM(RTRIM(D.DiamondLotNo)) AS [TextName]
                FROM TabJewStockDiamondDetails D
                INNER JOIN TabJewStockMaster J ON J.JewCode = D.JewCode
                WHERE {whereSql}
                ORDER BY [Name] ASC";

            return await _db.SelectRawSql<BasicDataDto>(sql, companyId);
        }

        private static string PrepareFilter(string val)
        {
            if (string.IsNullOrEmpty(val)) return "''";
            return "'" + val.Replace("'", "''") + "'";
        }

        public async Task<JewelleryStockEmailSettingsDto> GetEmailSettingsAsync(string companyId)
        {
            var rows = (await _db.SelectRawSql<SettingKeyValue>(
                "SELECT Name, Value FROM dbo.TabSettingMaster WHERE ISNULL(Active, 1) = 1 AND Name IN ('Email', 'CompanyNameforInvoice', 'Company')",
                companyId)).ToList();

            string GetSetting(params string[] keys)
            {
                foreach (var k in keys)
                {
                    var match = rows.FirstOrDefault(r => string.Equals(r.Name?.Trim(), k, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(r.Value));
                    if (match != null) return match.Value!.Trim();
                }
                return string.Empty;
            }

            string email = GetSetting("Email");
            string companyName = GetSetting("CompanyNameforInvoice", "Company");

            string displayCompany = string.IsNullOrWhiteSpace(companyName) ? "SoftOnCloud" : companyName;
            string body = $"Please refer attached Jewellery Stock List as attached .xlsx file.\r\n\r\nPlease feel free to connect us for any query.\r\n\r\nRegards.\r\n\r\n{displayCompany}\r\n\r\nPowered By www.SoftOnCloud.com";

            return new JewelleryStockEmailSettingsDto
            {
                FromEmail = email,
                Subject = "Jewellery Stock List as per Inquiry",
                Body = body
            };
        }

        public async Task<bool> SendStockListEmailAsync(SendJewelleryStockEmailDto dto, string companyId)
        {
            var rows = (await _db.SelectRawSql<SettingKeyValue>(
                "SELECT Name, Value FROM dbo.TabSettingMaster WHERE ISNULL(Active, 1) = 1 AND Name IN ('Email', 'Password', 'SMTP', 'EmailPort', 'EmailEnableSsl', 'CompanyNameforInvoice', 'Company')",
                companyId)).ToList();

            string GetSetting(params string[] keys)
            {
                foreach (var k in keys)
                {
                    var match = rows.FirstOrDefault(r => string.Equals(r.Name?.Trim(), k, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(r.Value));
                    if (match != null) return match.Value!.Trim();
                }
                return string.Empty;
            }

            string email = GetSetting("Email");
            string password = GetSetting("Password");
            string smtpSetting = GetSetting("SMTP");
            string portStr = GetSetting("EmailPort");
            string sslStr = GetSetting("EmailEnableSsl");
            string companyName = GetSetting("CompanyNameforInvoice", "Company");

            if (string.IsNullOrWhiteSpace(email))
                throw new Exception("Sender email is not configured in TabSettingMaster.");

            var toList = ParseMailAddresses(dto.To);
            if (toList.Count == 0)
                throw new Exception("At least one valid recipient (TO) email address is required.");

            var ccList = ParseMailAddresses(dto.CC);
            var bccList = ParseMailAddresses(dto.BCC);

            byte[]? fileBytes = !string.IsNullOrWhiteSpace(dto.AttachmentBase64)
                ? Convert.FromBase64String(dto.AttachmentBase64)
                : null;

            string smtpHost = (!string.IsNullOrWhiteSpace(smtpSetting) && !smtpSetting.Contains('@'))
                ? smtpSetting
                : "smtpout.secureserver.net";
            int smtpPort = int.TryParse(portStr, out var parsedPort) && parsedPort > 0 ? parsedPort : 587;
            bool enableSsl = string.IsNullOrWhiteSpace(sslStr)
                || sslStr.Equals("true", StringComparison.OrdinalIgnoreCase)
                || sslStr == "1"
                || sslStr.Equals("yes", StringComparison.OrdinalIgnoreCase);

            string senderDisplay = string.IsNullOrWhiteSpace(companyName) ? email : companyName;
            string subject = string.IsNullOrWhiteSpace(dto.Subject) ? "Jewellery Stock List as per Inquiry" : dto.Subject.Trim();
            string encodedBody = System.Net.WebUtility.HtmlEncode(dto.Body ?? string.Empty);
            string htmlBody = System.Text.RegularExpressions.Regex.Replace(encodedBody, @"\r?\n", "<br />");
            string fileName = string.IsNullOrWhiteSpace(dto.AttachmentFileName)
                ? "JewelleryStockReport.xlsx"
                : dto.AttachmentFileName.Trim();

            // Dispatch SMTP network transfer in the background so UI responds immediately
            // after validation + attachment preparation succeed.
            _ = Task.Run(async () =>
            {
                try
                {
                    using var client = new System.Net.Mail.SmtpClient(smtpHost, smtpPort);
                    client.EnableSsl = enableSsl;
                    client.Timeout = 100000;
                    client.DeliveryMethod = System.Net.Mail.SmtpDeliveryMethod.Network;
                    client.UseDefaultCredentials = false;
                    client.Credentials = new System.Net.NetworkCredential(email, password);

                    using var mailMessage = new System.Net.Mail.MailMessage();
                    mailMessage.From = new System.Net.Mail.MailAddress(email, senderDisplay);
                    foreach (var addr in toList) mailMessage.To.Add(addr);
                    foreach (var addr in ccList) mailMessage.CC.Add(addr);
                    foreach (var addr in bccList) mailMessage.Bcc.Add(addr);
                    mailMessage.Subject = subject;
                    mailMessage.Body = htmlBody;
                    mailMessage.IsBodyHtml = true;

                    System.IO.MemoryStream? stream = null;
                    try
                    {
                        if (fileBytes != null && fileBytes.Length > 0)
                        {
                            stream = new System.IO.MemoryStream(fileBytes);
                            var attachment = new System.Net.Mail.Attachment(
                                stream,
                                fileName,
                                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
                            mailMessage.Attachments.Add(attachment);
                        }

                        await client.SendMailAsync(mailMessage);
                    }
                    finally
                    {
                        stream?.Dispose();
                    }
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[JewelleryStockEmail] Background send failed: {ex.Message}");
                }
            });

            return true;
        }

        private static List<System.Net.Mail.MailAddress> ParseMailAddresses(string? raw)
        {
            var list = new List<System.Net.Mail.MailAddress>();
            if (string.IsNullOrWhiteSpace(raw)) return list;
            foreach (var part in raw.Split(new[] { ',', ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var trimmed = part.Trim();
                if (string.IsNullOrEmpty(trimmed)) continue;
                try
                {
                    list.Add(new System.Net.Mail.MailAddress(trimmed));
                }
                catch
                {
                    throw new Exception($"Invalid email address: '{trimmed}'");
                }
            }
            return list;
        }

        private sealed class SettingKeyValue
        {
            public string? Name { get; set; }
            public string? Value { get; set; }
        }
    }
}

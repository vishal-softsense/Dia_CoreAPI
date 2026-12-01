using Dia_CoreAPI.DataAccess;
using Dia_CoreAPI.DTOs.Masters;
using Dia_CoreAPI.DTOs.Parcel.Parcel_Reports;
using Dia_CoreAPI.DTOs.Solitaires.Solitaires_Reports;
using Dia_CoreAPI.DTOs.StockAccount;
using Dia_CoreAPI.Repositories.Interfaces.Parcel.Parcel_Reports;

namespace Dia_CoreAPI.Repositories.Classes.Parcel.Parcel_Reports
{
    public class ParcelStockSearchReportRepository : IParcelStockSearchReportRepository
    {
        private readonly ISqlDataAccess _sqlDataAccess;

        public ParcelStockSearchReportRepository(ISqlDataAccess sqlDataAccess)
        {
            _sqlDataAccess = sqlDataAccess;
        }

        #region Permission

        public async Task<int> CheckUserPermissionAsync(
             string userTypeId,
             string formName,
             string actionType,
             string companyId)
        {
            string where = string.Empty;

            if (actionType == "insert")
                where = " InsertData = 1 ";
            else if (actionType == "edit")
                where = " EditData = 1 ";
            else if (actionType == "delete")
                where = " DeleteData = 1 ";
            else if (actionType == "navigate")
                where = " NavigateData = 1 ";
            else if (actionType == "select")
                where = " SelectData = 1 ";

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

        #endregion

        #region Dropdown

        public async Task<List<BasicDataDto>> GetParcelStockSearchDropdownAsync(string companyId)
        {
            var param = new Dictionary<string, object>();

            var result = await _sqlDataAccess.SelectDataFromSP<BasicDataDto>(
                "AllMasterDataForAdminStockSearch",
                param,
                companyId);

            return result.ToList();
        }

        #endregion

        #region Report

        public async Task<List<ParcelStockrpt>> GetParcelStockSearchDataAsync(
            string date,
            string where,
            string askingQry,
            string companyId)
        {
            var param = new Dictionary<string, object>();

            param.Add("@Date", $"'{date}'");
            param.Add("@Where", where);
            param.Add("@AskingQry", askingQry);

            var result = await _sqlDataAccess.SelectDataFromSP<ParcelStockrpt>(
                "ParcelGetStockReportData",
                param,
                companyId);

            return result.ToList();
        }

        #endregion

        public async Task<IEnumerable<BasicDataDto>> GetParcelLotNoListAsync(string searchby, string companyId)
        {
            string strWhere = " AND ISNULL(SinglePcs,0) = 0 ";
            if (!string.IsNullOrEmpty(searchby))
            {
                var cleaned = searchby.Replace("\r\n", ",").Replace("\n", ",").Trim();
                var items = cleaned.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                                   .Select(i => i.Trim())
                                   .Where(i => !string.IsNullOrEmpty(i))
                                   .ToList();

                if (items.Any())
                {
                    if (items.Count == 1)
                    {
                        string safeItem = items[0].Replace("'", "''");
                        strWhere += $" AND (Name LIKE '%{safeItem}%' OR TextName LIKE '%{safeItem}%') ";
                    }
                    else
                    {
                        string joined = string.Join("','", items.Select(i => i.Replace("'", "''")));
                        strWhere += " AND Name IN ('" + joined + "') ";
                    }
                }
            }

            var dbParams = new Dictionary<string, object>
            {
                { "@strWhere", strWhere }
            };

            return await _sqlDataAccess.SelectDataFromSP<BasicDataDto>("GetDiamondLotDropdown", dbParams, companyId);
        }

        public async Task<bool> UpdateLocationAsync(ParcelStockLocationUpdateDTO dto, string companyId)
        {
            if (dto.LotNumbers == null || dto.LotNumbers.Count == 0)
                return false;

            foreach (var lot in dto.LotNumbers)
            {
                var param = new Dictionary<string, object>
                {
                    { "@City", dto.City ?? "" },
                    { "@Country", dto.Country ?? "" },
                    { "@State", dto.State ?? "" },
                    { "@Lot", lot },
                    { "@Type", "location" }
                };

                await _sqlDataAccess.ExecuteSP("SP_InsertUpdateLocation", param, companyId);
            }
            return true;
        }

        public async Task<bool> UpdateBoxAndGroupAsync(ParcelStockBoxGroupUpdateDTO dto, string companyId)
        {
            if (dto.LotNumbers == null || dto.LotNumbers.Count == 0)
                return false;

            foreach (var lot in dto.LotNumbers)
            {
                var param = new Dictionary<string, object>
                {
                    { "@boxname", dto.BoxName ?? "" },
                    { "@groupname", dto.Group ?? "" },
                    { "@Lot", lot },
                    { "@Type", "box-group-update" }
                };

                await _sqlDataAccess.ExecuteSP("SP_InsertUpdateLocation", param, companyId);
            }
            return true;
        }

        public async Task<ParcelStockEmailSettingsDTO> GetEmailSettingsAsync(string companyId)
        {
            var rows = (await _sqlDataAccess.SelectRawSql<SettingKeyValue>(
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
            string body = $"Please refer attached Parcel Stock List as attached .xlsx file.\r\n\r\nPlease feel free to connect us for any query.\r\n\r\nRegards.\r\n\r\n{displayCompany}\r\n\r\nPowered By www.SoftOnCloud.com";

            return new ParcelStockEmailSettingsDTO
            {
                FromEmail = email,
                Subject = "Parcel Stock List as per Inquiry",
                Body = body
            };
        }

        public async Task<bool> SendStockListEmailAsync(SendParcelStockEmailDTO dto, string companyId)
        {
            var rows = (await _sqlDataAccess.SelectRawSql<SettingKeyValue>(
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
            string subject = string.IsNullOrWhiteSpace(dto.Subject) ? "Parcel Stock List as per Inquiry" : dto.Subject.Trim();
            string encodedBody = System.Net.WebUtility.HtmlEncode(dto.Body ?? string.Empty);
            string htmlBody = System.Text.RegularExpressions.Regex.Replace(encodedBody, @"\r?\n", "<br />");
            string fileName = string.IsNullOrWhiteSpace(dto.AttachmentFileName)
                ? "ParcelStockReport.xlsx"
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
                    Console.Error.WriteLine($"[ParcelStockEmail] Background send failed: {ex.Message}");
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
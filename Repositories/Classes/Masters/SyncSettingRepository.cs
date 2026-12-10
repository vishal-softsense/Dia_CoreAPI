using Dia_CoreAPI.DataAccess;
using Dia_CoreAPI.DTOs.Masters;
using Dia_CoreAPI.Models;
using Dia_CoreAPI.Repositories.Interfaces.Masters;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using System.Data;

namespace Dia_CoreAPI.Repositories.Classes.Masters
{
    public class SyncSettingRepository : ISyncSettingRepository
    {
        private readonly ISqlDataAccess _sqlDataAccess;
        private readonly string _masterConnectionString;
        private readonly string _connectionString;

        public SyncSettingRepository(ISqlDataAccess sqlDataAccess, IConfiguration configuration)
        {
            _sqlDataAccess = sqlDataAccess;
            _masterConnectionString = configuration.GetConnectionString("MasterConnection") ?? "";
            _connectionString = configuration.GetConnectionString("StockSyncConnection")
                ?? "Data Source=3.110.39.159;Initial Catalog=MVC_StockSync;Persist Security Info=True;User ID=sa;Password=SSMvc@123;TrustServerCertificate=True;";
        }

        private async Task<(string CompanyName, string ConnectionString)> ResolveCompanyDetailsAsync(
            string companyId,
            string fallbackName,
            string fallbackConnection)
        {
            string resolvedName = (fallbackName ?? "").Trim();
            string resolvedConn = (fallbackConnection ?? "").Trim();

            if (!string.IsNullOrWhiteSpace(_masterConnectionString) &&
                (string.IsNullOrWhiteSpace(resolvedName) || string.IsNullOrWhiteSpace(resolvedConn)))
            {
                try
                {
                    using SqlConnection masterCon = new SqlConnection(_masterConnectionString);
                    await masterCon.OpenAsync();
                    using SqlCommand cmd = new SqlCommand(
                        "SELECT TOP 1 Name, ConnectionString FROM TabCompanyMaster WHERE CompanyID = @CompanyID",
                        masterCon);
                    cmd.Parameters.AddWithValue("@CompanyID", int.TryParse(companyId, out int cid) ? cid : companyId);

                    using SqlDataReader reader = await cmd.ExecuteReaderAsync();
                    if (await reader.ReadAsync())
                    {
                        if (string.IsNullOrWhiteSpace(resolvedName) && reader["Name"] != DBNull.Value)
                            resolvedName = Convert.ToString(reader["Name"])?.Trim() ?? "";
                        if (string.IsNullOrWhiteSpace(resolvedConn) && reader["ConnectionString"] != DBNull.Value)
                            resolvedConn = Convert.ToString(reader["ConnectionString"])?.Trim() ?? "";
                    }
                }
                catch
                {
                }
            }

            return (resolvedName, resolvedConn);
        }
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
        //public async Task<ApiResponse> SaveSyncAsync(
        //    ProviderSettings model,
        //    int companyId,
        //    string companyName,
        //    string sqlConnection,int enable)
        //{
        //    // Save Code

        //    return new ApiResponse
        //    {
        //        Success = true,
        //        Message = "Sync Saved Successfully"
        //    };
        //}



        public async Task<ApiResponse> SaveSyncAsync(
            ProviderSettings model,
            string companyId,
            string companyName,
            string sqlConnection)
        {
            ApiResponse response = new ApiResponse();

            try
            {
                if (!int.TryParse(companyId, out int parsedCompanyId) || parsedCompanyId <= 0)
                {
                    response.Success = false;
                    response.Message = "Invalid CompanyID.";
                    return response;
                }

                string platform = (model?.provider ?? "").Trim();
                if (string.IsNullOrWhiteSpace(platform))
                {
                    response.Success = false;
                    response.Message = "Sync platform is required.";
                    return response;
                }

                var (resolvedName, resolvedConn) = await ResolveCompanyDetailsAsync(companyId, companyName, sqlConnection);

                string mode = string.Equals((model?.mode ?? "").Trim(), "FTP", StringComparison.OrdinalIgnoreCase)
                    ? "FTP"
                    : "API";
                bool isApi = mode == "API";

                string apiUser = isApi ? (model?.apiUser ?? "").Trim() : "";
                string apiPass = isApi ? (model?.apiPass ?? "") : "";
                string apiUrl = isApi ? (model?.apiLink ?? "").Trim() : "";

                string ftpUser = !isApi ? (model?.ftpUser ?? "").Trim() : "";
                string ftpPass = !isApi ? (model?.ftpPass ?? "") : "";
                string ftpHost = !isApi ? (model?.ftpHost ?? "").Trim() : "";
                string ftpPort = !isApi ? (model?.ftpPort ?? "").Trim() : "";

                double amtPercent = model != null ? Convert.ToDouble(model.ftpAmt) : 0.0;
                bool isEnabled = model?.enabled ?? false;
                string whereCondition = (model?.whereCondition ?? "").Trim();
                if (whereCondition.Length > 500)
                {
                    response.Success = false;
                    response.Message = "Stock filter condition exceeds the 500-character limit. Please narrow your filter selection.";
                    return response;
                }

                using (SqlConnection con = new SqlConnection(_connectionString))
                {
                    await con.OpenAsync();

                    int? existingCode = null;
                    if (model != null && model.code > 0)
                    {
                        using (SqlCommand byCodeCmd = new SqlCommand(
                            "SELECT TOP 1 Code FROM TabCompanySyncMaster WHERE Code = @Code AND CompanyID = @CompanyID",
                            con))
                        {
                            byCodeCmd.Parameters.AddWithValue("@Code", model.code);
                            byCodeCmd.Parameters.AddWithValue("@CompanyID", parsedCompanyId);
                            object? byCodeObj = await byCodeCmd.ExecuteScalarAsync();
                            if (byCodeObj != null && byCodeObj != DBNull.Value)
                            {
                                existingCode = Convert.ToInt32(byCodeObj);
                            }
                        }
                    }

                    if (!existingCode.HasValue)
                    {
                        using (SqlCommand checkCmd = new SqlCommand(
                            "SELECT TOP 1 Code FROM TabCompanySyncMaster WHERE CompanyID = @CompanyID AND LOWER(LTRIM(RTRIM(SyncPlatform))) = LOWER(@SyncPlatform) ORDER BY Code DESC",
                            con))
                        {
                            checkCmd.Parameters.AddWithValue("@CompanyID", parsedCompanyId);
                            checkCmd.Parameters.AddWithValue("@SyncPlatform", platform);
                            object? existingObj = await checkCmd.ExecuteScalarAsync();
                            if (existingObj != null && existingObj != DBNull.Value)
                            {
                                existingCode = Convert.ToInt32(existingObj);
                            }
                        }
                    }

                    string sql = existingCode.HasValue
                        ? @"UPDATE TabCompanySyncMaster
                             SET Name = @Name,
                                 SyncPlatform = @SyncPlatform,
                                 ConnectionString = @ConnectionString,
                                 Enable = @Enable,
                                 UploadType = @UploadType,
                                 WhereCondition = @WhereCondition,
                                 ApiUsername = @ApiUsername,
                                 ApiPassword = @ApiPassword,
                                 ApiUrl = @ApiUrl,
                                 FtpUsername = @FtpUsername,
                                 FtpPassword = @FtpPassword,
                                 FtpHost = @FtpHost,
                                 port = @Port,
                                 AmtPercent = @AmtPercent
                           WHERE Code = @Code"
                        : @"INSERT INTO TabCompanySyncMaster
                               (CompanyID, Name, SyncPlatform, ConnectionString, Enable, UploadType, WhereCondition,
                                ApiUsername, ApiPassword, ApiUrl, FtpUsername, FtpPassword, FtpHost, port, AmtPercent)
                           OUTPUT INSERTED.Code
                           VALUES
                               (@CompanyID, @Name, @SyncPlatform, @ConnectionString, @Enable, @UploadType, @WhereCondition,
                                @ApiUsername, @ApiPassword, @ApiUrl, @FtpUsername, @FtpPassword, @FtpHost, @Port, @AmtPercent)";

                    int savedCode = existingCode ?? 0;
                    using (SqlCommand saveCmd = new SqlCommand(sql, con))
                    {
                        if (existingCode.HasValue)
                            saveCmd.Parameters.AddWithValue("@Code", existingCode.Value);
                        else
                            saveCmd.Parameters.AddWithValue("@CompanyID", parsedCompanyId);

                        saveCmd.Parameters.AddWithValue("@Name", resolvedName);
                        saveCmd.Parameters.AddWithValue("@SyncPlatform", platform);
                        saveCmd.Parameters.AddWithValue("@ConnectionString", resolvedConn);
                        saveCmd.Parameters.AddWithValue("@Enable", isEnabled);
                        saveCmd.Parameters.AddWithValue("@UploadType", mode);
                        saveCmd.Parameters.AddWithValue("@WhereCondition", whereCondition);
                        saveCmd.Parameters.AddWithValue("@ApiUsername", apiUser);
                        saveCmd.Parameters.AddWithValue("@ApiPassword", apiPass);
                        saveCmd.Parameters.AddWithValue("@ApiUrl", apiUrl);
                        saveCmd.Parameters.AddWithValue("@FtpUsername", ftpUser);
                        saveCmd.Parameters.AddWithValue("@FtpPassword", ftpPass);
                        saveCmd.Parameters.AddWithValue("@FtpHost", ftpHost);
                        saveCmd.Parameters.AddWithValue("@Port", ftpPort);
                        saveCmd.Parameters.AddWithValue("@AmtPercent", amtPercent);

                        if (existingCode.HasValue)
                        {
                            await saveCmd.ExecuteNonQueryAsync();
                        }
                        else
                        {
                            object? insertedObj = await saveCmd.ExecuteScalarAsync();
                            if (insertedObj != null && insertedObj != DBNull.Value)
                                savedCode = Convert.ToInt32(insertedObj);
                        }
                    }

                    response.Success = true;
                    response.Message = existingCode.HasValue
                        ? "Sync settings updated successfully"
                        : "Sync settings saved successfully";
                    response.Data = new { Code = savedCode, Action = existingCode.HasValue ? "updated" : "inserted" };
                }
            }
            catch (Exception ex)
            {
                response.Success = false;
                response.Message = ex.Message;
            }

            return response;
        }

        public async Task<ApiResponse> GetSyncAsync(int companyId)
        {
            ApiResponse response = new ApiResponse();

            try
            {
                DataTable dt = new DataTable();

                using (SqlConnection con = new SqlConnection(_connectionString))
                {
                    await con.OpenAsync();

                    using (SqlCommand cmd = new SqlCommand(
                        "SELECT * FROM TabCompanySyncMaster WHERE CompanyID = @CompanyID ORDER BY Code ASC", con))
                    {
                        cmd.Parameters.AddWithValue("@CompanyID", companyId);

                        using (SqlDataAdapter da = new SqlDataAdapter(cmd))
                        {
                            da.Fill(dt);
                        }
                    }
                }

                var list = new List<Dictionary<string, object>>();

                foreach (DataRow row in dt.Rows)
                {
                    var dic = new Dictionary<string, object>();

                    foreach (DataColumn col in dt.Columns)
                    {
                        dic[col.ColumnName] = row[col] == DBNull.Value
                            ? null
                            : row[col];
                    }

                    list.Add(dic);
                }

                response.Success = true;
                response.Message = "Success";
                response.Data = list;
            }
            catch (Exception ex)
            {
                response.Success = false;
                response.Message = ex.Message;
            }

            return response;
        }
    }
}

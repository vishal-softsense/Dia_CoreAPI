using System;
using System.Data;
using System.Globalization;
using System.Threading.Tasks;
using Dia_CoreAPI.DataAccess;
using Dia_CoreAPI.Models;
using Dia_CoreAPI.Repositories.Interfaces;
using Dia_CoreAPI.Utilities;
using Microsoft.Data.SqlClient;

namespace Dia_CoreAPI.Repositories.Classes
{
    public class UserRepository : IUserRepository
    {
        private readonly IDbConnectionFactory _connectionFactory;

        public UserRepository(IDbConnectionFactory connectionFactory)
        {
            _connectionFactory = connectionFactory;
        }

        public async Task<(LoginResponseModel? User, string CompanyValidity, int? RemainingDays, string ErrorMessage)> GetUserByCredentialsAsync(string username, string password, string companyId)
        {
            // 1. First connect to the Master Database to get the Client's Connection String and Validity
            using var masterConnection = (SqlConnection)_connectionFactory.CreateConnection("MasterConnection");
            
            const string masterQuery = @"
                SELECT ConnectionString, Validity 
                FROM TabCompanyMaster 
                WHERE Enable = 1 AND CompanyID = @CompanyID";

            using var masterCommand = new SqlCommand(masterQuery, masterConnection);
            masterCommand.Parameters.AddWithValue("@CompanyID", companyId);

            if (masterConnection.State != ConnectionState.Open)
            {
                await masterConnection.OpenAsync();
            }

            string clientConnectionString = string.Empty;
            string companyValidity = string.Empty;
            using (var masterReader = await masterCommand.ExecuteReaderAsync())
            {
                if (await masterReader.ReadAsync())
                {
                    clientConnectionString = masterReader["ConnectionString"]?.ToString() ?? string.Empty;
                    var rawValidity = masterReader["Validity"];
                    companyValidity = rawValidity is DateTime validityDt
                        ? validityDt.ToString("yyyy-MMM-dd", CultureInfo.InvariantCulture)
                        : rawValidity?.ToString()?.Trim() ?? string.Empty;
                }
            }

            if (string.IsNullOrWhiteSpace(clientConnectionString))
            {
                // Company not found, disabled, or no connection string mapped
                return (null, string.Empty, null, "Invalid Company ID");
            }

            // Fix for 'The certificate chain was issued by an authority that is not trusted'
            // Older connection strings in the DB might not have TrustServerCertificate=True
            var builder = new SqlConnectionStringBuilder(clientConnectionString);
            builder.TrustServerCertificate = true;
            
            // 2. Now connect to the specific client database using their full connection string
            using var clientConnection = (SqlConnection)_connectionFactory.CreateConnectionWithConnectionString(builder.ConnectionString);
            
            using var command = new SqlCommand("sp_GetUserLoginDetails", clientConnection);
            command.CommandType = CommandType.StoredProcedure;
            command.Parameters.AddWithValue("@UserName", username);
            command.Parameters.AddWithValue("@CompanyID", companyId);

            if (clientConnection.State != ConnectionState.Open)
            {
                await clientConnection.OpenAsync();
            }

            LoginResponseModel? user = null;
            using (var reader = await command.ExecuteReaderAsync())
            {
                if (await reader.ReadAsync())
                {
                    string dbPassword = reader["UserPassword"]?.ToString() ?? string.Empty;
                    if (dbPassword != password)
                    {
                        return (null, string.Empty, null, "Invalid Password");
                    }

                    user = new LoginResponseModel
                    {
                        UserID = Convert.ToInt32(reader["UserID"]),
                        UserName = reader["UserName"]?.ToString() ?? string.Empty,
                        FirstName = reader["FirstName"]?.ToString() ?? string.Empty,
                        LastName = reader["LastName"]?.ToString() ?? string.Empty,
                        Title = reader["Title"]?.ToString() ?? string.Empty,
                        UserTypeId = Convert.ToInt32(reader["UserTypeId"]),
                        UserRole = reader["UserRoleName"]?.ToString() ?? string.Empty,
                        CompanyID = Convert.ToInt32(reader["CompanyID"]),
                        ProfileImage = reader["ProfileImage"]?.ToString() ?? string.Empty
                    };
                }
            }

            if (user != null)
            {
                var (defaultFmt, solitaireFmt, parcelFmt) = await CaratFormatHelper.GetLoginCaratFormatsAsync(clientConnection);
                user.CaratFormatNew = defaultFmt;
                user.SolitaireCaratFormat = solitaireFmt;
                user.ParcelCaratFormat = parcelFmt;
                user.ItemNameFormat = await ItemNameFormatHelper.GetLoginItemNameFormatAsync(clientConnection);
                int? remainingDays = await GetSubscriptionRemainingDaysAsync(clientConnection, companyValidity);
                return (user, companyValidity, remainingDays, string.Empty);
            }

            return (null, string.Empty, null, "Invalid Username");
        }

        private static async Task<int?> GetSubscriptionRemainingDaysAsync(SqlConnection clientConnection, string companyValidity)
        {
            if (string.IsNullOrWhiteSpace(companyValidity))
            {
                return null;
            }

            try
            {
                using var daysCmd = new SqlCommand("GetDashboarddata", clientConnection);
                daysCmd.CommandType = CommandType.StoredProcedure;
                daysCmd.Parameters.AddWithValue("@Where", "'" + companyValidity.Replace("'", "''") + "'");
                daysCmd.Parameters.AddWithValue("@Type", "GetTotalDays");

                var daysObj = await daysCmd.ExecuteScalarAsync();
                if (daysObj != null && daysObj != DBNull.Value &&
                    int.TryParse(Convert.ToString(daysObj, CultureInfo.InvariantCulture), out int spDays))
                {
                    return spDays;
                }
            }
            catch
            {
                // Fallback to date parsing if stored procedure does not return an integer
            }

            if (DateTime.TryParse(companyValidity, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var parsedDate))
            {
                return (int)(parsedDate.Date - DateTime.Today).TotalDays;
            }

            return null;
        }
    }
}

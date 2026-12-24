using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading.Tasks;
using Dia_CoreAPI.DataAccess;
using Dia_CoreAPI.DTOs.Chat;
using Dia_CoreAPI.Repositories.Interfaces.Chat;
using Microsoft.Data.SqlClient;

namespace Dia_CoreAPI.Repositories.Classes.Chat
{
    public class ChatRepository : IChatRepository
    {
        private readonly ISqlDataAccess _sqlDataAccess;

        public ChatRepository(ISqlDataAccess sqlDataAccess)
        {
            _sqlDataAccess = sqlDataAccess;
        }

        public async Task<int> CheckUserPermissionAsync(string userTypeId, string formName, string actionType, string companyId)
        {
            string where = actionType switch
            {
                "insert" => " InsertData = 1 ",
                "edit" => " EditData = 1 ",
                "delete" => " DeleteData = 1 ",
                "navigate" => " NavigateData = 1 ",
                _ => " SelectData = 1 "
            };

            var parameters = new Dictionary<string, object>
            {
                { "@UserTypeId", "'" + (userTypeId ?? string.Empty).Replace("'", "''") + "'" },
                { "@FormName", "'" + (formName ?? string.Empty).Replace("'", "''") + "'" },
                { "@Where", where }
            };

            var result = await _sqlDataAccess.SelectDataFromSP<dynamic>(
                "GetUserPermission", parameters, companyId);

            return result.Count();
        }

        public async Task<ChatUserDto?> GetChatUserByIdAsync(long userId, string companyId)
        {
            var param = new Dictionary<string, object>
            {
                { "@ActionType", "chatuser" },
                { "@Where", $"And UserID = '{userId}'" }
            };

            var user = await _sqlDataAccess.SelectDataFromSPSingle<ChatUserDto>(
                "SP_GetUserDataUsingWhere", param, companyId);

            if (user != null)
            {
                user.UserID = userId;
                user.Designation ??= string.Empty;
                user.ProfileImage ??= string.Empty;
            }

            return user;
        }

        public async Task<List<ChatUserDto>> GetChatUsersAsync(long currentUserId, string companyId)
        {
            var param = new Dictionary<string, object>
            {
                { "@ActionType", "chatuserdetails" },
                { "@Where", $"And UserID != '{currentUserId}'" }
            };

            var users = (await _sqlDataAccess.SelectDataFromSP<ChatUserDto>(
                "SP_GetUserDataUsingWhere", param, companyId)).ToList();

            string connStr = await _sqlDataAccess.GetClientConnectionString(companyId);
            using var conn = new SqlConnection(connStr);
            await conn.OpenAsync();

            foreach (var user in users)
            {
                user.UserName ??= string.Empty;
                user.Designation ??= string.Empty;
                user.ProfileImage ??= string.Empty;

                // Exact legacy SP call pattern: EXEC SP_GetUserDataUsingWhere @ActionType='getcountmsg'
                using var countCmd = new SqlCommand("SP_GetUserDataUsingWhere", conn);
                countCmd.CommandType = CommandType.StoredProcedure;
                countCmd.Parameters.AddWithValue("@ActionType", "getcountmsg");
                countCmd.Parameters.AddWithValue("@Where", $" And ReceiverId = '{currentUserId}' And SenderId = '{user.UserID}' And IsRead = 0");
                var countObj = await countCmd.ExecuteScalarAsync();
                user.UnreadCount = countObj != null && countObj != DBNull.Value ? Convert.ToInt32(countObj) : 0;

                // Latest message preview for Velzon sidebar list
                using var lastCmd = new SqlCommand(@"
                    SELECT TOP 1 MessageText, FileLink, DateSent
                    FROM Messages
                    WHERE (SenderID = @CurrentUserId AND ReceiverID = @OtherUserId)
                       OR (SenderID = @OtherUserId AND ReceiverID = @CurrentUserId)
                    ORDER BY DateSent DESC, MessageID DESC", conn);
                lastCmd.Parameters.AddWithValue("@CurrentUserId", currentUserId);
                lastCmd.Parameters.AddWithValue("@OtherUserId", user.UserID);

                using var reader = await lastCmd.ExecuteReaderAsync();
                if (await reader.ReadAsync())
                {
                    var text = reader["MessageText"]?.ToString() ?? string.Empty;
                    var link = reader["FileLink"]?.ToString() ?? string.Empty;
                    user.LastMessage = string.IsNullOrWhiteSpace(text) && !string.IsNullOrWhiteSpace(link)
                        ? "Attachment"
                        : text;
                    if (reader["DateSent"] != DBNull.Value)
                        user.LastMessageTime = Convert.ToDateTime(reader["DateSent"]);
                }
            }

            return users
                .OrderByDescending(u => u.UnreadCount > 0)
                .ThenByDescending(u => u.LastMessageTime ?? DateTime.MinValue)
                .ThenBy(u => u.UserName)
                .ToList();
        }

        public async Task<int> GetTotalUnreadCountAsync(long currentUserId, string companyId)
        {
            string connStr = await _sqlDataAccess.GetClientConnectionString(companyId);
            using var conn = new SqlConnection(connStr);
            await conn.OpenAsync();

            using var cmd = new SqlCommand("SP_GetUserDataUsingWhere", conn);
            cmd.CommandType = CommandType.StoredProcedure;
            cmd.Parameters.AddWithValue("@ActionType", "getcountmsg");
            cmd.Parameters.AddWithValue("@Where", $" And ReceiverId = '{currentUserId}' And IsRead = 0");

            var countObj = await cmd.ExecuteScalarAsync();
            return countObj != null && countObj != DBNull.Value ? Convert.ToInt32(countObj) : 0;
        }

        public async Task<ChatUserDetailDto?> GetUserDetailsAsync(long userId, string companyId)
        {
            var param = new Dictionary<string, object>
            {
                { "@ActionType", "chatuserdata" },
                { "@Where", $" AND UserID = '{userId}'" }
            };

            var detail = await _sqlDataAccess.SelectDataFromSPSingle<ChatUserDetailDto>(
                "SP_GetUserDataUsingWhere", param, companyId);

            if (detail != null)
            {
                var extra = await GetChatUserByIdAsync(userId, companyId);
                if (extra != null)
                {
                    detail.Designation = extra.Designation;
                    detail.ProfileImage = extra.ProfileImage;
                }

                string connStr = await _sqlDataAccess.GetClientConnectionString(companyId);
                using var conn = new SqlConnection(connStr);
                await conn.OpenAsync();
                using var emailCmd = new SqlCommand("SELECT TOP 1 Email FROM TabUserMaster WHERE UserID = @UserID", conn);
                emailCmd.Parameters.AddWithValue("@UserID", userId);
                var emailObj = await emailCmd.ExecuteScalarAsync();
                detail.Email = emailObj?.ToString() ?? string.Empty;
            }

            return detail;
        }

        public async Task<List<ChatMessageDto>> LoadChatHistoryAsync(long currentUserId, long otherUserId, string companyId)
        {
            string connStr = await _sqlDataAccess.GetClientConnectionString(companyId);
            using var conn = new SqlConnection(connStr);
            await conn.OpenAsync();

            string where = $" AND ((u1.UserID = {currentUserId} AND u2.UserID = {otherUserId}) OR (u1.UserID = {otherUserId} AND u2.UserID = {currentUserId})) ORDER BY m.DateSent ASC, m.MessageID ASC";

            var history = new List<ChatMessageDto>();
            using var cmd = new SqlCommand("SP_GetUserDataUsingWhere", conn);
            cmd.CommandType = CommandType.StoredProcedure;
            cmd.Parameters.AddWithValue("@ActionType", "loadchathistory");
            cmd.Parameters.AddWithValue("@Where", where);

            var currentUser = await GetChatUserByIdAsync(currentUserId, companyId);
            string currentUserName = currentUser?.UserName ?? string.Empty;

            using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                string senderName = reader["SenderName"]?.ToString() ?? string.Empty;
                bool isSentByCurrent = string.Equals(senderName, currentUserName, StringComparison.OrdinalIgnoreCase);

                history.Add(new ChatMessageDto
                {
                    MessageId = Convert.ToInt32(reader["MessageID"]),
                    SenderId = isSentByCurrent ? currentUserId : otherUserId,
                    ReceiverId = isSentByCurrent ? otherUserId : currentUserId,
                    MessageText = reader["MessageText"]?.ToString() ?? string.Empty,
                    DateSent = reader["DateSent"] != DBNull.Value ? Convert.ToDateTime(reader["DateSent"]) : DateTime.Now,
                    SenderName = senderName,
                    SenderPic = reader["SenderPic"]?.ToString() ?? string.Empty,
                    SenderRole = reader["SenderRole"]?.ToString() ?? string.Empty,
                    IsRead = reader["IsRead"] != DBNull.Value && Convert.ToBoolean(reader["IsRead"]),
                    FileLink = reader["FileLink"] != DBNull.Value ? reader["FileLink"]?.ToString() : null
                });
            }

            return history;
        }

        public async Task<(int MessageId, ChatMessageDto? SavedMessage)> InsertMessageAsync(
            long senderId,
            long receiverId,
            string messageText,
            string? fileLink,
            string companyId)
        {
            if (senderId <= 0 || receiverId <= 0 || senderId == receiverId)
                return (0, null);

            DateTime dateSent = DateTime.Now;
            string connStr = await _sqlDataAccess.GetClientConnectionString(companyId);
            using var conn = new SqlConnection(connStr);
            await conn.OpenAsync();

            int insertedId = 0;
            using (var cmd = new SqlCommand("sp_Chat", conn))
            {
                cmd.CommandType = CommandType.StoredProcedure;
                cmd.Parameters.AddWithValue("@SenderID", senderId);
                cmd.Parameters.AddWithValue("@ReceiverID", receiverId);
                cmd.Parameters.AddWithValue("@MessageText", messageText ?? string.Empty);
                cmd.Parameters.AddWithValue("@DateSent", dateSent);
                cmd.Parameters.AddWithValue("@FileLink", fileLink ?? string.Empty);
                cmd.Parameters.AddWithValue("@Command", "INSERT");

                var obj = await cmd.ExecuteScalarAsync();
                if (obj != null && obj != DBNull.Value)
                    insertedId = Convert.ToInt32(obj);
            }

            if (insertedId <= 0)
                return (0, null);

            var senderInfo = await GetChatUserByIdAsync(senderId, companyId);
            var saved = new ChatMessageDto
            {
                MessageId = insertedId,
                SenderId = senderId,
                ReceiverId = receiverId,
                MessageText = messageText ?? string.Empty,
                DateSent = dateSent,
                SenderName = senderInfo?.UserName ?? string.Empty,
                SenderPic = senderInfo?.ProfileImage ?? string.Empty,
                SenderRole = senderInfo?.Designation ?? string.Empty,
                IsRead = false,
                FileLink = string.IsNullOrWhiteSpace(fileLink) ? null : fileLink
            };

            return (insertedId, saved);
        }

        public async Task<(bool Success, long SenderId, long ReceiverId, string Message)> DeleteMessageAsync(
            int messageId,
            long currentUserId,
            string companyId)
        {
            string connStr = await _sqlDataAccess.GetClientConnectionString(companyId);
            using var conn = new SqlConnection(connStr);
            await conn.OpenAsync();

            long senderId = 0;
            long receiverId = 0;
            using (var checkCmd = new SqlCommand("SELECT SenderID, ReceiverID FROM Messages WHERE MessageID = @MessageID", conn))
            {
                checkCmd.Parameters.AddWithValue("@MessageID", messageId);
                using var reader = await checkCmd.ExecuteReaderAsync();
                if (!await reader.ReadAsync())
                    return (false, 0, 0, "Message not found.");

                senderId = reader["SenderID"] != DBNull.Value ? Convert.ToInt64(reader["SenderID"]) : 0;
                receiverId = reader["ReceiverID"] != DBNull.Value ? Convert.ToInt64(reader["ReceiverID"]) : 0;
            }

            if (senderId != currentUserId)
                return (false, senderId, receiverId, "You can only delete your own messages.");

            using (var cmd = new SqlCommand("sp_Chat", conn))
            {
                cmd.CommandType = CommandType.StoredProcedure;
                cmd.Parameters.AddWithValue("@MessageID", messageId);
                cmd.Parameters.AddWithValue("@Command", "DELETE");
                await cmd.ExecuteNonQueryAsync();
            }

            return (true, senderId, receiverId, "Chat Deleted Successfully.");
        }

        public async Task<List<int>> MarkReadAsync(long currentUserId, long? messageId, long? senderId, string companyId)
        {
            var markedIds = new List<int>();
            string connStr = await _sqlDataAccess.GetClientConnectionString(companyId);
            using var conn = new SqlConnection(connStr);
            await conn.OpenAsync();

            if (messageId.HasValue && messageId.Value > 0)
            {
                using var cmd = new SqlCommand(@"
                    UPDATE Messages
                    SET IsRead = 1
                    OUTPUT inserted.MessageID
                    WHERE MessageID = @MessageId
                      AND ReceiverID = @CurrentUserId
                      AND IsRead = 0", conn);
                cmd.Parameters.AddWithValue("@MessageId", messageId.Value);
                cmd.Parameters.AddWithValue("@CurrentUserId", currentUserId);
                using var reader = await cmd.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                    markedIds.Add(Convert.ToInt32(reader["MessageID"]));
            }
            else if (senderId.HasValue && senderId.Value > 0)
            {
                using var cmd = new SqlCommand(@"
                    UPDATE Messages
                    SET IsRead = 1
                    OUTPUT inserted.MessageID
                    WHERE SenderID = @SenderId
                      AND ReceiverID = @CurrentUserId
                      AND IsRead = 0", conn);
                cmd.Parameters.AddWithValue("@SenderId", senderId.Value);
                cmd.Parameters.AddWithValue("@CurrentUserId", currentUserId);
                using var reader = await cmd.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                    markedIds.Add(Convert.ToInt32(reader["MessageID"]));
            }

            return markedIds;
        }
    }
}

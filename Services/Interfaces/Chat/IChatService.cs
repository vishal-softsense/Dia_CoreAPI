using System.Collections.Generic;
using System.Threading.Tasks;
using Dia_CoreAPI.DTOs.Chat;

namespace Dia_CoreAPI.Services.Interfaces.Chat
{
    public interface IChatService
    {
        Task<int> CheckUserPermissionAsync(string userTypeId, string formName, string actionType, string companyId);
        Task<ChatInitDto> GetChatInitAsync(long currentUserId, string companyId);
        Task<int> GetTotalUnreadCountAsync(long currentUserId, string companyId);
        Task<ChatUserDetailDto?> GetUserDetailsAsync(long userId, string companyId);
        Task<List<ChatMessageDto>> LoadChatHistoryAsync(long currentUserId, long otherUserId, string companyId);
        Task<(int MessageId, ChatMessageDto? SavedMessage)> InsertMessageAsync(long senderId, long receiverId, string messageText, string? fileLink, string companyId);
        Task<(bool Success, long SenderId, long ReceiverId, string Message)> DeleteMessageAsync(int messageId, long currentUserId, string companyId);
        Task<List<int>> MarkReadAsync(long currentUserId, long? messageId, long? senderId, string companyId);
    }
}

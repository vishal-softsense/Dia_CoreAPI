using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Dia_CoreAPI.DTOs.Chat;
using Dia_CoreAPI.Repositories.Interfaces.Chat;
using Dia_CoreAPI.Services.Interfaces.Chat;

namespace Dia_CoreAPI.Services.Classes.Chat
{
    public class ChatService : IChatService
    {
        private readonly IChatRepository _repository;

        public ChatService(IChatRepository repository)
        {
            _repository = repository;
        }

        public Task<int> CheckUserPermissionAsync(string userTypeId, string formName, string actionType, string companyId)
            => _repository.CheckUserPermissionAsync(userTypeId, formName, actionType, companyId);

        public async Task<ChatInitDto> GetChatInitAsync(long currentUserId, string companyId)
        {
            var currentUser = await _repository.GetChatUserByIdAsync(currentUserId, companyId)
                              ?? new ChatUserDto { UserID = currentUserId };
            var users = await _repository.GetChatUsersAsync(currentUserId, companyId);
            int totalUnread = users.Sum(u => u.UnreadCount);

            return new ChatInitDto
            {
                CurrentUser = currentUser,
                Users = users,
                TotalUnreadCount = totalUnread
            };
        }

        public Task<int> GetTotalUnreadCountAsync(long currentUserId, string companyId)
            => _repository.GetTotalUnreadCountAsync(currentUserId, companyId);

        public Task<ChatUserDetailDto?> GetUserDetailsAsync(long userId, string companyId)
            => _repository.GetUserDetailsAsync(userId, companyId);

        public Task<List<ChatMessageDto>> LoadChatHistoryAsync(long currentUserId, long otherUserId, string companyId)
            => _repository.LoadChatHistoryAsync(currentUserId, otherUserId, companyId);

        public Task<(int MessageId, ChatMessageDto? SavedMessage)> InsertMessageAsync(long senderId, long receiverId, string messageText, string? fileLink, string companyId)
            => _repository.InsertMessageAsync(senderId, receiverId, messageText, fileLink, companyId);

        public Task<(bool Success, long SenderId, long ReceiverId, string Message)> DeleteMessageAsync(int messageId, long currentUserId, string companyId)
            => _repository.DeleteMessageAsync(messageId, currentUserId, companyId);

        public Task<List<int>> MarkReadAsync(long currentUserId, long? messageId, long? senderId, string companyId)
            => _repository.MarkReadAsync(currentUserId, messageId, senderId, companyId);
    }
}

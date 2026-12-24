using System;
using System.Collections.Generic;

namespace Dia_CoreAPI.DTOs.Chat
{
    public class ChatUserDto
    {
        public long UserID { get; set; }
        public string UserName { get; set; } = string.Empty;
        public string Designation { get; set; } = string.Empty;
        public string ProfileImage { get; set; } = string.Empty;
        public int UnreadCount { get; set; }
        public bool IsOnline { get; set; }
        public string? LastMessage { get; set; }
        public DateTime? LastMessageTime { get; set; }
    }

    public class ChatInitDto
    {
        public ChatUserDto CurrentUser { get; set; } = new();
        public List<ChatUserDto> Users { get; set; } = new();
        public int TotalUnreadCount { get; set; }
    }

    public class ChatMessageDto
    {
        public int MessageId { get; set; }
        public long SenderId { get; set; }
        public long ReceiverId { get; set; }
        public string MessageText { get; set; } = string.Empty;
        public DateTime DateSent { get; set; }
        public string SenderName { get; set; } = string.Empty;
        public string SenderPic { get; set; } = string.Empty;
        public string SenderRole { get; set; } = string.Empty;
        public bool IsRead { get; set; }
        public string? FileLink { get; set; }
    }

    public class ChatUserDetailDto
    {
        public long UserID { get; set; }
        public string UserName { get; set; } = string.Empty;
        public string FirstName { get; set; } = string.Empty;
        public string LastName { get; set; } = string.Empty;
        public string MobileNo { get; set; } = string.Empty;
        public string Designation { get; set; } = string.Empty;
        public string ProfileImage { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
    }

    public class SendMessageRequest
    {
        public long ReceiverId { get; set; }
        public string? ReceiverName { get; set; }
        public string? Message { get; set; }
        public string? FileLink { get; set; }
    }

    public class MarkReadRequest
    {
        public long? MessageId { get; set; }
        public long? SenderId { get; set; }
    }

    public class DeleteMessageRequest
    {
        public int MessageId { get; set; }
    }

    public class ChatUploadRequest
    {
        public Microsoft.AspNetCore.Http.IFormFile? File { get; set; }
        public string? FolderName { get; set; }
    }
}

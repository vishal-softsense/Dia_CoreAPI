using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Dia_CoreAPI.DTOs.Chat;
using Dia_CoreAPI.Hubs;
using Dia_CoreAPI.Services.Interfaces.Chat;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;

namespace Dia_CoreAPI.Controllers.Chat
{
    [ApiController]
    [Route("api/Chat")]
    [Authorize]
    public class ChatController : ControllerBase
    {
        private readonly IChatService _chatService;
        private readonly IHubContext<ChatHub> _hubContext;
        private readonly IWebHostEnvironment _env;

        private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".jpg", ".jpeg", ".png", ".gif", ".webp",
            ".pdf",
            ".mp4", ".webm", ".ogg",
            ".xlsx", ".xls", ".docx", ".doc", ".txt"
        };

        private const long MaxUploadBytes = 10 * 1024 * 1024; // 10 MB

        public ChatController(
            IChatService chatService,
            IHubContext<ChatHub> hubContext,
            IWebHostEnvironment env)
        {
            _chatService = chatService;
            _hubContext = hubContext;
            _env = env;
        }

        private string UserTypeId => User.FindFirstValue("UserTypeId") ?? string.Empty;
        private string CompanyId => User.FindFirstValue("CompanyID") ?? string.Empty;
        private long CurrentUserId => long.TryParse(User.FindFirstValue("UserID") ?? User.FindFirstValue("UserId"), out long id) ? id : 0;
        private string CurrentUserName => User.FindFirstValue("UserName") ?? string.Empty;

        [HttpGet("init")]
        public async Task<IActionResult> Init()
        {
            try
            {
                int permission = await _chatService.CheckUserPermissionAsync(UserTypeId, "Chat", "select", CompanyId);
                if (permission != 1)
                    return Ok(new { success = false, Data = "You are not authorized to perform this task." });

                var data = await _chatService.GetChatInitAsync(CurrentUserId, CompanyId);
                var onlineIds = ChatHub.GetOnlineUserIds(CompanyId);
                foreach (var u in data.Users)
                {
                    u.IsOnline = onlineIds.Contains(u.UserID);
                }
                data.CurrentUser.IsOnline = true;
                if (string.IsNullOrWhiteSpace(data.CurrentUser.UserName))
                    data.CurrentUser.UserName = CurrentUserName;

                return Ok(new { success = true, Data = data });
            }
            catch (Exception ex)
            {
                return Ok(new { success = false, Data = ex.Message });
            }
        }

        [HttpGet("unread-count")]
        public async Task<IActionResult> GetUnreadCount()
        {
            try
            {
                int permission = await _chatService.CheckUserPermissionAsync(UserTypeId, "Chat", "select", CompanyId);
                if (permission != 1)
                    return Ok(new { success = true, Data = 0 });

                int count = await _chatService.GetTotalUnreadCountAsync(CurrentUserId, CompanyId);
                return Ok(new { success = true, Data = count });
            }
            catch
            {
                return Ok(new { success = true, Data = 0 });
            }
        }

        [HttpGet("history")]
        public async Task<IActionResult> LoadChatHistory([FromQuery] long receiverId)
        {
            try
            {
                int permission = await _chatService.CheckUserPermissionAsync(UserTypeId, "Chat", "select", CompanyId);
                if (permission != 1)
                    return Ok(new { success = false, Data = "You are not authorized to perform this task." });

                if (receiverId <= 0)
                    return Ok(new { success = false, Data = "Receiver user ID is required." });

                var data = await _chatService.LoadChatHistoryAsync(CurrentUserId, receiverId, CompanyId);
                return Ok(new { success = true, Data = data });
            }
            catch (Exception ex)
            {
                return Ok(new { success = false, Data = ex.Message });
            }
        }

        [HttpGet("user-details/{userId:long}")]
        public async Task<IActionResult> GetUserDetails(long userId)
        {
            try
            {
                int permission = await _chatService.CheckUserPermissionAsync(UserTypeId, "Chat", "select", CompanyId);
                if (permission != 1)
                    return Ok(new { success = false, Data = "You are not authorized to perform this task." });

                var data = await _chatService.GetUserDetailsAsync(userId, CompanyId);
                if (data == null)
                    return Ok(new { success = false, Data = "User not found." });

                return Ok(new { success = true, Data = data });
            }
            catch (Exception ex)
            {
                return Ok(new { success = false, Data = ex.Message });
            }
        }

        [HttpPost("send")]
        public async Task<IActionResult> SaveMessage([FromBody] SendMessageRequest request)
        {
            try
            {
                int permission = await _chatService.CheckUserPermissionAsync(UserTypeId, "Chat", "insert", CompanyId);
                if (permission != 1)
                    return Ok(new { success = false, Data = "You are not authorized to perform this task." });

                if (request == null || request.ReceiverId <= 0)
                    return Ok(new { success = false, Data = "Receiver is required." });

                if (request.ReceiverId == CurrentUserId)
                    return Ok(new { success = false, Data = "You cannot send a message to yourself." });

                string msgText = request.Message?.Trim() ?? string.Empty;
                string fileLink = request.FileLink?.Trim() ?? string.Empty;

                if (string.IsNullOrEmpty(msgText) && string.IsNullOrEmpty(fileLink))
                    return Ok(new { success = false, Data = "Message or attachment is required." });

                var (messageId, savedMessage) = await _chatService.InsertMessageAsync(
                    CurrentUserId,
                    request.ReceiverId,
                    msgText,
                    fileLink,
                    CompanyId);

                if (messageId <= 0 || savedMessage == null)
                    return Ok(new { success = false, Data = "Error while sending the message." });

                await _hubContext.Clients
                    .Group(ChatHub.UserGroup(CompanyId, request.ReceiverId))
                    .SendAsync("ReceiveMessage", savedMessage);

                await _hubContext.Clients
                    .Group(ChatHub.UserGroup(CompanyId, CurrentUserId))
                    .SendAsync("ReceiveMessage", savedMessage);

                int receiverUnread = await _chatService.GetTotalUnreadCountAsync(request.ReceiverId, CompanyId);
                await _hubContext.Clients
                    .Group(ChatHub.UserGroup(CompanyId, request.ReceiverId))
                    .SendAsync("UnreadCountUpdated", receiverUnread);

                return Ok(new { success = true, Data = savedMessage });
            }
            catch (Exception ex)
            {
                return Ok(new { success = false, Data = ex.Message });
            }
        }

        [HttpPost("upload")]
        [Consumes("multipart/form-data")]
        public async Task<IActionResult> UploadFile([FromForm] ChatUploadRequest request)
        {
            try
            {
                int permission = await _chatService.CheckUserPermissionAsync(UserTypeId, "Chat", "insert", CompanyId);
                if (permission != 1)
                    return Ok(new { success = false, Data = "You are not authorized to perform this task." });

                var file = request?.File;
                var folderName = request?.FolderName;

                if (file == null || file.Length == 0)
                    return Ok(new { success = false, Data = "No file selected." });

                if (file.Length > MaxUploadBytes)
                    return Ok(new { success = false, Data = "File is too large. Max allowed size is 10 MB." });

                string originalFileName = Path.GetFileName(file.FileName);
                string ext = Path.GetExtension(originalFileName).ToLowerInvariant();
                if (!AllowedExtensions.Contains(ext))
                    return Ok(new { success = false, Data = "Only JPG, PNG, GIF, WEBP, PDF, MP4, WEBM, OGG, Excel, Word, or TXT files are allowed." });

                string resolvedFolder = folderName switch
                {
                    "UploadImages" or "UploadPdf" or "UploadVideos" or "UploadFiles" => folderName,
                    _ => ext switch
                    {
                        ".jpg" or ".jpeg" or ".png" or ".gif" or ".webp" => "UploadImages",
                        ".pdf" => "UploadPdf",
                        ".mp4" or ".webm" or ".ogg" => "UploadVideos",
                        _ => "UploadFiles"
                    }
                };

                string baseUploadRoot = Path.Combine(_env.ContentRootPath, "wwwroot", "Upload", "Chat", resolvedFolder);
                if (!Directory.Exists(baseUploadRoot))
                    Directory.CreateDirectory(baseUploadRoot);

                string fileBaseName = Path.GetFileNameWithoutExtension(originalFileName);
                string savedFileName = originalFileName;
                string fullPath = Path.Combine(baseUploadRoot, savedFileName);

                int count = 1;
                while (System.IO.File.Exists(fullPath))
                {
                    savedFileName = $"{fileBaseName}({count}){ext}";
                    fullPath = Path.Combine(baseUploadRoot, savedFileName);
                    count++;
                }

                await using (var stream = new FileStream(fullPath, FileMode.Create))
                {
                    await file.CopyToAsync(stream);
                }

                string fileLink = $"/Upload/Chat/{resolvedFolder}/{savedFileName}";
                return Ok(new { success = true, fileLink, fileName = originalFileName });
            }
            catch (Exception ex)
            {
                return Ok(new { success = false, Data = ex.Message });
            }
        }

        [HttpPost("mark-read")]
        public async Task<IActionResult> MarkMessageRead([FromBody] MarkReadRequest request)
        {
            try
            {
                if (request == null || ((!request.MessageId.HasValue || request.MessageId <= 0) && (!request.SenderId.HasValue || request.SenderId <= 0)))
                    return Ok(new { success = true, markedIds = Array.Empty<int>() });

                var markedIds = await _chatService.MarkReadAsync(CurrentUserId, request.MessageId, request.SenderId, CompanyId);

                if (markedIds.Count > 0 && request.SenderId.HasValue && request.SenderId.Value > 0)
                {
                    await _hubContext.Clients
                        .Group(ChatHub.UserGroup(CompanyId, request.SenderId.Value))
                        .SendAsync("MessagesRead", new
                        {
                            readerId = CurrentUserId,
                            messageIds = markedIds
                        });
                }

                int totalUnread = await _chatService.GetTotalUnreadCountAsync(CurrentUserId, CompanyId);
                await _hubContext.Clients
                    .Group(ChatHub.UserGroup(CompanyId, CurrentUserId))
                    .SendAsync("UnreadCountUpdated", totalUnread);

                return Ok(new { success = true, markedIds, totalUnread });
            }
            catch (Exception ex)
            {
                return Ok(new { success = false, Data = ex.Message });
            }
        }

        [HttpPost("delete")]
        public async Task<IActionResult> DeleteMessage([FromBody] DeleteMessageRequest request)
        {
            try
            {
                int permission = await _chatService.CheckUserPermissionAsync(UserTypeId, "Chat", "delete", CompanyId);
                if (permission != 1)
                    return Ok(new { success = false, Data = "You are not authorized to perform this task." });

                if (request == null || request.MessageId <= 0)
                    return Ok(new { success = false, Data = "Message ID is required." });

                var res = await _chatService.DeleteMessageAsync(request.MessageId, CurrentUserId, CompanyId);
                if (!res.Success)
                    return Ok(new { success = false, Data = res.Message });

                var payload = new { messageId = request.MessageId, senderId = res.SenderId, receiverId = res.ReceiverId };
                await _hubContext.Clients
                    .Group(ChatHub.UserGroup(CompanyId, res.SenderId))
                    .SendAsync("MessageDeleted", payload);
                await _hubContext.Clients
                    .Group(ChatHub.UserGroup(CompanyId, res.ReceiverId))
                    .SendAsync("MessageDeleted", payload);

                int receiverUnread = await _chatService.GetTotalUnreadCountAsync(res.ReceiverId, CompanyId);
                await _hubContext.Clients
                    .Group(ChatHub.UserGroup(CompanyId, res.ReceiverId))
                    .SendAsync("UnreadCountUpdated", receiverUnread);

                return Ok(new { success = true, Data = res.Message });
            }
            catch (Exception ex)
            {
                return Ok(new { success = false, Data = ex.Message });
            }
        }
    }
}

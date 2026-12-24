using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace Dia_CoreAPI.Hubs
{
    [Authorize]
    public class ChatHub : Hub
    {
        // Key: "{companyId}:{userId}" -> active connection IDs
        private static readonly ConcurrentDictionary<string, HashSet<string>> OnlineConnections = new();

        public static string CompanyGroup(string companyId) => $"company:{companyId}";
        public static string UserGroup(string companyId, long userId) => $"user:{companyId}:{userId}";

        public static bool IsUserOnline(string companyId, long userId)
        {
            string key = $"{companyId}:{userId}";
            return OnlineConnections.TryGetValue(key, out var set) && set.Count > 0;
        }

        public static HashSet<long> GetOnlineUserIds(string companyId)
        {
            string prefix = $"{companyId}:";
            var ids = new HashSet<long>();
            foreach (var kvp in OnlineConnections)
            {
                if (!kvp.Key.StartsWith(prefix, StringComparison.Ordinal) || kvp.Value.Count == 0)
                    continue;

                if (long.TryParse(kvp.Key.Substring(prefix.Length), out long userId))
                    ids.Add(userId);
            }
            return ids;
        }

        public override async Task OnConnectedAsync()
        {
            string companyId = Context.User?.FindFirstValue("CompanyID") ?? string.Empty;
            string userIdStr = Context.User?.FindFirstValue("UserID") ?? "0";
            long.TryParse(userIdStr, out long userId);

            if (!string.IsNullOrWhiteSpace(companyId) && userId > 0)
            {
                await Groups.AddToGroupAsync(Context.ConnectionId, CompanyGroup(companyId));
                await Groups.AddToGroupAsync(Context.ConnectionId, UserGroup(companyId, userId));

                string key = $"{companyId}:{userId}";
                bool becameOnline = false;
                var set = OnlineConnections.GetOrAdd(key, _ => new HashSet<string>());
                lock (set)
                {
                    becameOnline = set.Count == 0;
                    set.Add(Context.ConnectionId);
                }

                if (becameOnline)
                {
                    await Clients.Group(CompanyGroup(companyId))
                        .SendAsync("UserPresenceChanged", new { userId, isOnline = true });
                }
            }

            await base.OnConnectedAsync();
        }

        public override async Task OnDisconnectedAsync(Exception? exception)
        {
            string companyId = Context.User?.FindFirstValue("CompanyID") ?? string.Empty;
            string userIdStr = Context.User?.FindFirstValue("UserID") ?? "0";
            long.TryParse(userIdStr, out long userId);

            if (!string.IsNullOrWhiteSpace(companyId) && userId > 0)
            {
                string key = $"{companyId}:{userId}";
                bool wentOffline = false;
                if (OnlineConnections.TryGetValue(key, out var set))
                {
                    lock (set)
                    {
                        set.Remove(Context.ConnectionId);
                        if (set.Count == 0)
                        {
                            OnlineConnections.TryRemove(key, out _);
                            wentOffline = true;
                        }
                    }
                }

                if (wentOffline)
                {
                    await Clients.Group(CompanyGroup(companyId))
                        .SendAsync("UserPresenceChanged", new { userId, isOnline = false });
                }
            }

            await base.OnDisconnectedAsync(exception);
        }
    }
}

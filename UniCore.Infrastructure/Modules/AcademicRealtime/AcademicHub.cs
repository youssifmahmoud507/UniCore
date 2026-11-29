using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace UniCore.Infrastructure.Modules.AcademicRealtime
{
    // The academic live signals: registration, grade and announcement changes. Like NotificationHub it only PUSHES (client method
    // "academic" with an AcademicUpdate); the REST API stays the way to read anything, with its permission checks.
    [Authorize]
    public sealed class AcademicHub : Hub
    {
        public const string Path = "/hubs/academic";
        public const string ClientMethod = "academic";

        // One group per person: all their open tabs get the same signal.
        public static string GroupOf(Guid userId) => $"academic:{userId:D}";

        public override async Task OnConnectedAsync()
        {
            var raw = Context.User?.FindFirst("sub")?.Value ?? Context.User?.FindFirst(ClaimTypes.NameIdentifier)?.Value;

            if (!Guid.TryParse(raw, out var userId))
            {
                Context.Abort();
                return;
            }

            await Groups.AddToGroupAsync(Context.ConnectionId, GroupOf(userId));
            await base.OnConnectedAsync();
        }
    }
}

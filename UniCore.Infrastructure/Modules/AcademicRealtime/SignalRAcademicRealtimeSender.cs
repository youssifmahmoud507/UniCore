using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using UniCore.Application.Modules.AcademicRealtime;

namespace UniCore.Infrastructure.Modules.AcademicRealtime
{
    public sealed class SignalRAcademicRealtimeSender(IHubContext<AcademicHub> hub, ILogger<SignalRAcademicRealtimeSender> logger) : IAcademicRealtimeSender
    {
        private readonly IHubContext<AcademicHub> _hub = hub;
        private readonly ILogger<SignalRAcademicRealtimeSender> _logger = logger;

        public async Task SendAsync(Guid userId, AcademicUpdate update, CancellationToken cancellationToken = default)
        {
            try
            {
                await _hub.Clients.Group(AcademicHub.GroupOf(userId)).SendAsync(AcademicHub.ClientMethod, update, cancellationToken);
            }
            catch (Exception ex)
            {
                // The change is saved. A failed signal (a closed connection, a hub error) loses nothing.
                _logger.LogWarning("An academic live signal failed ({ExceptionType}).", ex.GetType().Name);
            }
        }
    }
}

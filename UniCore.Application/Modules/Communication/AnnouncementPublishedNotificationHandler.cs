using UniCore.Application.Common.Abstractions;
using UniCore.Application.Common.Repositories;
using UniCore.Application.Modules.Communication.Specifications;
using UniCore.Application.Modules.Notifications;
using UniCore.Domain.Common.Results;
using UniCore.Domain.Modules.Communication;

namespace UniCore.Application.Modules.Communication
{
    // Tells every person an announcement is for. Delivery is at-least-once, so it is idempotent: the notification of a person is
    // keyed by (user, type, EventId) in NotificationPublisher, a retry sends nobody a second one.
    // A failure for one person does not stop the others; the event is retried while any failure is left.
    public sealed class AnnouncementPublishedNotificationHandler(
        IAggregateRepository<Announcement> announcements, AnnouncementAudienceResolver audience, INotificationPublisher publisher)
        : IDomainEventHandler<AnnouncementPublished>
    {
        public const string ReferenceType = "Announcement";
        public const int PreviewLength = 200;

        private readonly IAggregateRepository<Announcement> _announcements = announcements;
        private readonly AnnouncementAudienceResolver _audience = audience;
        private readonly INotificationPublisher _publisher = publisher;

        public async Task<Result> HandleAsync(AnnouncementPublished e, CancellationToken cancellationToken = default)
        {
            var announcement = await _announcements.FirstOrDefaultAsync(new AnnouncementByIdSpecification(e.AnnouncementId), cancellationToken);

            // Gone or archived since: nothing to tell.
            if (announcement is null || announcement.Status != AnnouncementStatus.Published)
            {
                return Result.Ok();
            }

            var recipients = await _audience.ResolveUserIdsAsync(announcement, cancellationToken);
            if (!recipients.TryGetValue(out var userIds))
            {
                return Result.Fail(recipients.Errors);
            }

            var preview = announcement.Body.Length <= PreviewLength ? announcement.Body : announcement.Body[..PreviewLength] + "...";
            IReadOnlyList<Error>? failure = null;

            foreach (var userId in userIds.Where(id => id != announcement.AuthorUserId))
            {
                var sent = await _publisher.PublishAsync(new NotificationRequest(userId, NotificationTypes.AnnouncementPublished, announcement.Title, preview, ReferenceType, announcement.Id, e.EventId), cancellationToken);
                if (sent.IsFailure)
                {
                    failure ??= sent.Errors;
                }
            }

            return failure is null ? Result.Ok() : Result.Fail(failure);
        }
    }
}

using UniCore.Domain.Common.Events;

namespace UniCore.Domain.Modules.Communication
{
    // Raised when an announcement is published. The outbox delivers it after the save; the notification handler resolves the
    // targets to people and tells each one (idempotent per person through EventId). Fields are only ever added.
    public sealed record AnnouncementPublished(Guid EventId, DateTimeOffset OccurredAt, Guid AnnouncementId, Guid AuthorUserId) : IDomainEvent;
}

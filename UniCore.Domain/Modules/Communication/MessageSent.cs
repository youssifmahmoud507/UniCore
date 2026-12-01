using UniCore.Domain.Common.Events;

namespace UniCore.Domain.Modules.Communication
{
    // Raised when a message is written, the first one of a new conversation included. The outbox delivers it after the save; the
    // handlers read the thread and tell every other participant (idempotent per person through EventId). It carries no text.
    // Fields are only ever added.
    public sealed record MessageSent(Guid EventId, DateTimeOffset OccurredAt, Guid MessageId, Guid ThreadId, Guid SenderUserId) : IDomainEvent;
}

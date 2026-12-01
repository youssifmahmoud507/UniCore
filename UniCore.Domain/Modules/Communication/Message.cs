using UniCore.Domain.Common.Entities;
using UniCore.Domain.Common.Results;

namespace UniCore.Domain.Modules.Communication
{
    // One message of a thread. Never edited or deleted (the history stays).
    public sealed class Message : AggregateRoot
    {
        public const int BodyMaxLength = 4000;

        private Message()
        {
        }

        public Guid ThreadId { get; private set; }
        public Guid SenderUserId { get; private set; }
        public string Body { get; private set; } = string.Empty;
        public DateTimeOffset SentAt { get; private set; }

        public static Result<Message> Create(Guid threadId, Guid senderUserId, string? body, DateTimeOffset now)
        {
            if (threadId == Guid.Empty || senderUserId == Guid.Empty)
            {
                return CommunicationErrors.ThreadNotFound;
            }

            var clean = body?.Trim();
            if (string.IsNullOrEmpty(clean))
            {
                return CommunicationErrors.MessageRequired;
            }

            if (clean.Length > BodyMaxLength)
            {
                return CommunicationErrors.MessageTooLong;
            }

            var message = new Message { Id = Guid.NewGuid(), ThreadId = threadId, SenderUserId = senderUserId, Body = clean, SentAt = now };
            message.RaiseDomainEvent(new MessageSent(Guid.NewGuid(), now, message.Id, threadId, senderUserId));

            return message;
        }
    }
}

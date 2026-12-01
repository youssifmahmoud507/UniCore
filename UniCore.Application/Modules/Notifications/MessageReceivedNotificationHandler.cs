using UniCore.Application.Common.Abstractions;
using UniCore.Application.Common.Repositories;
using UniCore.Application.Modules.Communication.Specifications;
using UniCore.Domain.Common.Results;
using UniCore.Domain.Modules.Communication;

namespace UniCore.Application.Modules.Notifications
{
    // Tells the other participants of a conversation that a message arrived (the Developer 2 side of MessageSent). The text of the
    // message is not copied into the notification: the subject is enough, the person reads the message in the thread.
    // Idempotent: the notification of a person is keyed by (user, type, EventId) in NotificationPublisher.
    public sealed class MessageReceivedNotificationHandler(IAggregateRepository<MessageThread> threads, INotificationPublisher publisher) : IDomainEventHandler<MessageSent>
    {
        public const string ReferenceType = "MessageThread";

        public async Task<Result> HandleAsync(MessageSent e, CancellationToken cancellationToken = default)
        {
            var thread = await threads.FirstOrDefaultAsync(new MessageThreadByIdSpecification(e.ThreadId), cancellationToken);

            if (thread is null)
            {
                return Result.Ok();
            }

            IReadOnlyList<Error>? failure = null;

            foreach (var userId in thread.Participants.Select(p => p.UserId).Where(id => id != e.SenderUserId))
            {
                var sent = await publisher.PublishAsync(new NotificationRequest(userId, NotificationTypes.MessageReceived, "New message", $"You have a new message in \"{thread.Subject}\".", ReferenceType, thread.Id, e.EventId), cancellationToken);
                if (sent.IsFailure)
                {
                    failure ??= sent.Errors;
                }
            }

            return failure is null ? Result.Ok() : Result.Fail(failure);
        }
    }
}

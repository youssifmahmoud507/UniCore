using UniCore.Domain.Common.Entities;
using UniCore.Domain.Common.Results;

namespace UniCore.Domain.Modules.Communication
{
    // One person's seat in a conversation. LastReadAt is null until the person opens it.
    public sealed class ThreadParticipant : BaseEntity
    {
        private ThreadParticipant()
        {
        }

        public Guid ThreadId { get; private set; }
        public Guid UserId { get; private set; }
        public DateTimeOffset JoinedAt { get; private set; }
        public DateTimeOffset? LastReadAt { get; private set; }

        internal static ThreadParticipant Create(Guid threadId, Guid userId, DateTimeOffset now, bool read)
            => new() { Id = Guid.NewGuid(), ThreadId = threadId, UserId = userId, JoinedAt = now, LastReadAt = read ? now : null };

        internal void MarkRead(DateTimeOffset now) => LastReadAt = now;
    }

    // A conversation between two or more people. The people are fixed when it starts. The messages are Message rows of their own,
    // so writing one never loads the history.
    public sealed class MessageThread : AggregateRoot
    {
        public const int SubjectMaxLength = 200;
        public const int MaxParticipants = 20;

        private readonly List<ThreadParticipant> _participants = [];

        private MessageThread()
        {
        }

        public string Subject { get; private set; } = string.Empty;
        public Guid CreatedByUserId { get; private set; }
        public DateTimeOffset CreatedAt { get; private set; }
        public DateTimeOffset LastMessageAt { get; private set; }

        public IReadOnlyList<ThreadParticipant> Participants => _participants;

        public static Result<MessageThread> Create(Guid creatorUserId, string? subject, IEnumerable<Guid>? recipientUserIds, DateTimeOffset now)
        {
            if (creatorUserId == Guid.Empty)
            {
                return CommunicationErrors.ActorRequired;
            }

            var cleanSubject = subject?.Trim();
            if (string.IsNullOrEmpty(cleanSubject))
            {
                return CommunicationErrors.SubjectRequired;
            }

            if (cleanSubject.Length > SubjectMaxLength)
            {
                return CommunicationErrors.SubjectTooLong;
            }

            var others = (recipientUserIds ?? []).Where(id => id != Guid.Empty && id != creatorUserId).Distinct().ToList();
            if (others.Count == 0)
            {
                return CommunicationErrors.RecipientsRequired;
            }

            if (others.Count + 1 > MaxParticipants)
            {
                return CommunicationErrors.RecipientsTooMany;
            }

            var thread = new MessageThread { Id = Guid.NewGuid(), Subject = cleanSubject, CreatedByUserId = creatorUserId, CreatedAt = now, LastMessageAt = now };
            thread._participants.Add(ThreadParticipant.Create(thread.Id, creatorUserId, now, read: true));
            thread._participants.AddRange(others.Select(id => ThreadParticipant.Create(thread.Id, id, now, read: false)));

            return thread;
        }

        public bool HasParticipant(Guid userId) => _participants.Any(p => p.UserId == userId);

        public ThreadParticipant? ParticipantOf(Guid userId) => _participants.FirstOrDefault(p => p.UserId == userId);

        // A message was written by a participant: the thread moves up in everybody's list; the writer has read it.
        public Result RecordMessage(Guid senderUserId, DateTimeOffset now)
        {
            var sender = ParticipantOf(senderUserId);
            if (sender is null)
            {
                return Result.Fail(CommunicationErrors.NotParticipant);
            }

            LastMessageAt = now;
            sender.MarkRead(now);

            return Result.Ok();
        }

        public Result MarkRead(Guid userId, DateTimeOffset now)
        {
            var participant = ParticipantOf(userId);
            if (participant is null)
            {
                return Result.Fail(CommunicationErrors.NotParticipant);
            }

            participant.MarkRead(now);

            return Result.Ok();
        }
    }
}

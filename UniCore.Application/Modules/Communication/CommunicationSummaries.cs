using UniCore.Domain.Modules.Communication;

namespace UniCore.Application.Modules.Communication
{
    public sealed record AnnouncementTargetDto(AnnouncementTargetType TargetType, Guid? TargetId);

    public sealed record AnnouncementDto(
        Guid Id, string Title, string Body, Guid AuthorUserId, AnnouncementStatus Status, DateTimeOffset CreatedAt, DateTimeOffset? PublishedAt,
        DateTimeOffset? ArchivedAt, IReadOnlyList<AnnouncementTargetDto> Targets);

    // HasUnread: somebody else wrote after the reader last opened the conversation.
    public sealed record ThreadSummary(Guid Id, string Subject, DateTimeOffset LastMessageAt, bool HasUnread, IReadOnlyList<Guid> ParticipantUserIds);

    public sealed record MessageDto(Guid Id, Guid ThreadId, Guid SenderUserId, string Body, DateTimeOffset SentAt);

    public static class CommunicationMapper
    {
        public static AnnouncementDto ToDto(Announcement a)
            => new(a.Id, a.Title, a.Body, a.AuthorUserId, a.Status, a.CreatedAt, a.PublishedAt, a.ArchivedAt,
                [.. a.Targets.Select(t => new AnnouncementTargetDto(t.TargetType, t.TargetId))]);

        public static ThreadSummary ToSummary(MessageThread thread, Guid readerUserId)
        {
            var mine = thread.ParticipantOf(readerUserId);
            var unread = mine is not null && (mine.LastReadAt is null || mine.LastReadAt < thread.LastMessageAt);

            return new ThreadSummary(thread.Id, thread.Subject, thread.LastMessageAt, unread, [.. thread.Participants.Select(p => p.UserId)]);
        }

        public static MessageDto ToDto(Message m) => new(m.Id, m.ThreadId, m.SenderUserId, m.Body, m.SentAt);
    }
}

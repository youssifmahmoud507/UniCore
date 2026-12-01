using UniCore.Application.Common.Abstractions;
using UniCore.Application.Common.Repositories;
using UniCore.Application.Modules.Communication;
using UniCore.Application.Modules.Communication.Specifications;
using UniCore.Domain.Common.Results;
using UniCore.Domain.Modules.Communication;
using UniCore.Domain.Modules.Grading;
using UniCore.Domain.Modules.Registrations;

namespace UniCore.Application.Modules.AcademicRealtime
{
    // The academic modules raise these events; the people they concern get a live signal here (next to the notification handlers
    // of Developer 2, which write the notification). Delivery is at-least-once: a repeated signal only makes a page refresh twice.
    public sealed class EnrollmentCreatedRealtimeHandler(AcademicRealtimePublisher publisher) : IDomainEventHandler<EnrollmentCreated>
    {
        public Task<Result> HandleAsync(EnrollmentCreated e, CancellationToken cancellationToken = default)
            => publisher.ToStudentAsync(e.StudentId, new AcademicUpdate(AcademicUpdateKinds.RegistrationEnrolled, "Enrollment", e.EnrollmentId, e.OccurredAt), cancellationToken);
    }

    public sealed class EnrollmentDroppedRealtimeHandler(AcademicRealtimePublisher publisher) : IDomainEventHandler<EnrollmentDropped>
    {
        public Task<Result> HandleAsync(EnrollmentDropped e, CancellationToken cancellationToken = default)
            => publisher.ToStudentAsync(
                e.StudentId, new AcademicUpdate(e.IsWithdrawal ? AcademicUpdateKinds.RegistrationWithdrawn : AcademicUpdateKinds.RegistrationDropped, "Enrollment", e.EnrollmentId, e.OccurredAt), cancellationToken);
    }

    public sealed class GradePublishedRealtimeHandler(AcademicRealtimePublisher publisher) : IDomainEventHandler<GradePublished>
    {
        public Task<Result> HandleAsync(GradePublished e, CancellationToken cancellationToken = default)
            => publisher.ToStudentAsync(e.StudentId, new AcademicUpdate(AcademicUpdateKinds.GradePublished, "Grade", e.GradeId, e.OccurredAt), cancellationToken);
    }

    public sealed class GradeCorrectedRealtimeHandler(AcademicRealtimePublisher publisher) : IDomainEventHandler<GradeCorrected>
    {
        public Task<Result> HandleAsync(GradeCorrected e, CancellationToken cancellationToken = default)
            => publisher.ToStudentAsync(e.StudentId, new AcademicUpdate(AcademicUpdateKinds.GradeCorrected, "Grade", e.GradeId, e.OccurredAt), cancellationToken);
    }

    // The other participants of the conversation (the same people as the message notification).
    public sealed class MessageSentRealtimeHandler(IAggregateRepository<MessageThread> threads, AcademicRealtimePublisher publisher) : IDomainEventHandler<MessageSent>
    {
        public async Task<Result> HandleAsync(MessageSent e, CancellationToken cancellationToken = default)
        {
            var thread = await threads.FirstOrDefaultAsync(new MessageThreadByIdSpecification(e.ThreadId), cancellationToken);

            if (thread is null)
            {
                return Result.Ok();
            }

            return await publisher.ToUsersAsync(thread.Participants.Select(p => p.UserId).Where(id => id != e.SenderUserId), new AcademicUpdate(AcademicUpdateKinds.MessageReceived, "MessageThread", thread.Id, e.OccurredAt), cancellationToken);
        }
    }

    // The same audience as the announcement notifications (AnnouncementAudienceResolver), without the author.
    public sealed class AnnouncementPublishedRealtimeHandler(
        IAggregateRepository<Announcement> announcements, AnnouncementAudienceResolver audience, AcademicRealtimePublisher publisher) : IDomainEventHandler<AnnouncementPublished>
    {
        public async Task<Result> HandleAsync(AnnouncementPublished e, CancellationToken cancellationToken = default)
        {
            var announcement = await announcements.FirstOrDefaultAsync(new AnnouncementByIdSpecification(e.AnnouncementId), cancellationToken);

            if (announcement is null || announcement.Status != AnnouncementStatus.Published)
            {
                return Result.Ok();
            }

            var recipients = await audience.ResolveUserIdsAsync(announcement, cancellationToken);
            if (!recipients.TryGetValue(out var userIds))
            {
                return Result.Fail(recipients.Errors);
            }

            return await publisher.ToUsersAsync(userIds.Where(id => id != announcement.AuthorUserId), new AcademicUpdate(AcademicUpdateKinds.AnnouncementPublished, "Announcement", announcement.Id, e.OccurredAt), cancellationToken);
        }
    }
}

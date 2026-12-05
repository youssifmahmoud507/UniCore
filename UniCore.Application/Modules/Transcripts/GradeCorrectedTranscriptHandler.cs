using UniCore.Application.Common.Abstractions;
using UniCore.Application.Common.Handlers;
using UniCore.Application.Common.Repositories;
using UniCore.Application.Modules.Transcripts.Specifications;
using UniCore.Domain.Common.Results;
using UniCore.Domain.Modules.Grading;
using UniCore.Domain.Modules.Transcripts;

namespace UniCore.Application.Modules.Transcripts
{
    // N-53: when a grade is corrected, every official transcript that contains it gets a correction notice. The transcripts themselves stay frozen.
    // Delivered at least once: a notice already recorded for (transcript, event) is skipped, so a redelivery changes nothing.
    public sealed class GradeCorrectedTranscriptHandler(
        IAggregateRepository<TranscriptSnapshot> snapshots, IRepository<TranscriptCorrectionNotice> notices, IUnitOfWork unitOfWork, IAuditWriter audit, IClock clock)
        : IDomainEventHandler<GradeCorrected>
    {
        private readonly IAggregateRepository<TranscriptSnapshot> _snapshots = snapshots;
        private readonly IRepository<TranscriptCorrectionNotice> _notices = notices;
        private readonly IUnitOfWork _unitOfWork = unitOfWork;
        private readonly IAuditWriter _audit = audit;
        private readonly IClock _clock = clock;

        public async Task<Result> HandleAsync(GradeCorrected domainEvent, CancellationToken cancellationToken = default)
        {
            var affected = await _snapshots.ListAsync(new TranscriptSnapshotsWithGradeSpecification(domainEvent.StudentId, domainEvent.GradeId), cancellationToken);
            if (affected.Count == 0)
            {
                return Result.Ok();
            }

            var existing = await _notices.ListAsync(new CorrectionNoticesOfEventSpecification(domainEvent.EventId), cancellationToken);
            var done = existing.Select(n => n.TranscriptSnapshotId).ToHashSet();

            var added = 0;
            foreach (var snapshot in affected.Where(s => !done.Contains(s.Id)))
            {
                var notice = TranscriptCorrectionNotice.Record(
                    snapshot.Id, domainEvent.StudentId, domainEvent.GradeId, domainEvent.CourseId, domainEvent.EventId,
                    domainEvent.OldPercentage, domainEvent.OldLetter, domainEvent.NewPercentage, domainEvent.NewLetter, _clock.UtcNow);

                if (!notice.TryGetValue(out var created))
                {
                    return Result.Fail(notice.Errors);
                }

                _notices.Add(created);
                added++;
            }

            if (added == 0)
            {
                return Result.Ok();
            }

            var entry = new AuditEntry(
                TranscriptAuditActions.CorrectionNoted, null, "Grade", domainEvent.GradeId.ToString(), null, null,
                $"EventId={domainEvent.EventId}", $"Transcripts={added}");

            return await ChangeSupport.CommitAsync(_unitOfWork, _audit, entry, cancellationToken);
        }
    }
}

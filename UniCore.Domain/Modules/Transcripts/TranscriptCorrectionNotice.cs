using UniCore.Domain.Common.Entities;
using UniCore.Domain.Common.Results;

namespace UniCore.Domain.Modules.Transcripts
{
    // N-53: an official transcript never changes, but a grade on it may be corrected later. This append-only note says so: "after this transcript
    // was issued, the grade of this course was corrected". One note per (snapshot, source event), so a redelivered event adds nothing.
    public sealed class TranscriptCorrectionNotice : BaseEntity
    {
        private TranscriptCorrectionNotice()
        {
        }

        public Guid TranscriptSnapshotId { get; private set; }
        public Guid StudentId { get; private set; }
        public Guid GradeId { get; private set; }
        public Guid CourseId { get; private set; }
        public Guid SourceEventId { get; private set; }
        public decimal OldPercentage { get; private set; }
        public string OldLetter { get; private set; } = string.Empty;
        public decimal NewPercentage { get; private set; }
        public string NewLetter { get; private set; } = string.Empty;
        public DateTimeOffset RecordedAt { get; private set; }

        public static Result<TranscriptCorrectionNotice> Record(
            Guid snapshotId, Guid studentId, Guid gradeId, Guid courseId, Guid sourceEventId,
            decimal oldPercentage, string? oldLetter, decimal newPercentage, string? newLetter, DateTimeOffset now)
        {
            if (snapshotId == Guid.Empty || studentId == Guid.Empty || gradeId == Guid.Empty || sourceEventId == Guid.Empty
                || string.IsNullOrWhiteSpace(oldLetter) || string.IsNullOrWhiteSpace(newLetter))
            {
                return TranscriptErrors.CorrectionNoticeInvalid;
            }

            return new TranscriptCorrectionNotice
            {
                Id = Guid.NewGuid(), TranscriptSnapshotId = snapshotId, StudentId = studentId, GradeId = gradeId, CourseId = courseId, SourceEventId = sourceEventId,
                OldPercentage = oldPercentage, OldLetter = oldLetter.Trim(), NewPercentage = newPercentage, NewLetter = newLetter.Trim(), RecordedAt = now
            };
        }
    }
}

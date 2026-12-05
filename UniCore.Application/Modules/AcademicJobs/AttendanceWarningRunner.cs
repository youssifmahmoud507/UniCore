using UniCore.Application.Common.Abstractions;
using UniCore.Application.Common.Repositories;
using UniCore.Application.Modules.Attendance;
using UniCore.Domain.Common.Results;
using UniCore.Domain.Modules.Attendance;

namespace UniCore.Application.Modules.AcademicJobs
{
    public sealed record AttendanceWarningOutcome(int Sections, int Warnings, int Failed);

    // Daily: every section with a session closed in the last LookbackDays is evaluated for attendance warnings. No user, so no permission check.
    // Safe to run twice: the evaluator issues a warning only for a level worse than the student's last one, so the second run issues none.
    // A failing section is counted and skipped; the next section is still evaluated.
    public sealed class AttendanceWarningRunner(IAggregateRepository<AttendanceSession> sessions, IAttendanceWarningService warnings, IClock clock)
    {
        public const int LookbackDays = 150;
        public const int PageSize = 500;
        public const int MaxPages = 100;

        private readonly IAggregateRepository<AttendanceSession> _sessions = sessions;
        private readonly IAttendanceWarningService _warnings = warnings;
        private readonly IClock _clock = clock;

        public async Task<Result<AttendanceWarningOutcome>> RunAsync(CancellationToken cancellationToken = default)
        {
            var since = _clock.UtcNow.AddDays(-LookbackDays);
            var sectionIds = new HashSet<Guid>();

            for (var page = 1; page <= MaxPages; page++)
            {
                var batch = await _sessions.ListAsync(new RecentlyClosedSessionsPageSpecification(since, page, PageSize), cancellationToken);

                foreach (var session in batch)
                {
                    sectionIds.Add(session.CourseSectionId);
                }

                if (batch.Count < PageSize)
                {
                    break;
                }
            }

            var issued = 0;
            var failed = 0;

            foreach (var sectionId in sectionIds)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    break;
                }

                var result = await _warnings.EvaluateSectionAsync(sectionId, cancellationToken);
                if (result.TryGetValue(out var count))
                {
                    issued += count;
                }
                else
                {
                    failed++;
                }
            }

            return new AttendanceWarningOutcome(sectionIds.Count, issued, failed);
        }
    }
}

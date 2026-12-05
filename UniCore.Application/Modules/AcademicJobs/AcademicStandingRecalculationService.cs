using UniCore.Application.Common.Abstractions;
using UniCore.Application.Common.Repositories;
using UniCore.Application.Modules.Transcripts;
using UniCore.Domain.Common.Results;
using UniCore.Domain.Modules.Students;

namespace UniCore.Application.Modules.AcademicJobs
{
    public sealed record StandingRecalculationOutcome(int Checked, int Changed, int Failed);

    // Daily: the academic standing of every Active student is recalculated from their cumulative GPA and stored when it differs.
    // No user, so no permission check. Safe to run twice: an unchanged standing is not written, so the second run changes nothing.
    // A student with no published grades (null standing) keeps the standing they have. A failing student is counted and skipped.
    public sealed class AcademicStandingRecalculationService(
        IAggregateRepository<Student> students, IGpaCalculationService gpa, IUnitOfWork unitOfWork, IClock clock, IAuditWriter audit)
    {
        public const int PageSize = 100;
        public const int MaxPages = 500;

        private readonly IAggregateRepository<Student> _students = students;
        private readonly IGpaCalculationService _gpa = gpa;
        private readonly IUnitOfWork _unitOfWork = unitOfWork;
        private readonly IClock _clock = clock;
        private readonly IAuditWriter _audit = audit;

        public async Task<Result<StandingRecalculationOutcome>> RunAsync(CancellationToken cancellationToken = default)
        {
            var checkedCount = 0;
            var changedCount = 0;
            var failed = 0;

            for (var page = 1; page <= MaxPages && !cancellationToken.IsCancellationRequested; page++)
            {
                var batch = await _students.ListAsync(new ActiveStudentsPageSpecification(page, PageSize), cancellationToken);
                var changed = new List<(Student Student, string Before, string After)>();

                foreach (var student in batch)
                {
                    checkedCount++;

                    var figures = await _gpa.GetCumulativeAsync(student.Id, cancellationToken);
                    if (!figures.TryGetValue(out var info))
                    {
                        failed++;
                        continue;
                    }

                    if (info.Cumulative.Standing is not { } standing || student.Profile is null || student.Profile.AcademicStanding == standing)
                    {
                        continue;
                    }

                    var before = student.Profile.AcademicStanding;
                    var updated = student.UpdateAcademicProfile(null, standing, _clock.UtcNow);
                    if (updated.IsFailure)
                    {
                        failed++;
                        continue;
                    }

                    _students.Update(student);
                    changed.Add((student, $"Standing={before}", $"Standing={standing};Gpa={info.Cumulative.Gpa}"));
                }

                if (changed.Count > 0)
                {
                    // One save per page: a conflict loses only this page, tomorrow's run retries it.
                    var saved = await _unitOfWork.SaveChangesAsync(cancellationToken);
                    if (saved.IsSuccess)
                    {
                        changedCount += changed.Count;

                        foreach (var (student, before, after) in changed)
                        {
                            await _audit.WriteAsync(new AuditEntry(AcademicJobAuditActions.StandingRecalculated, null, "Student", student.Id.ToString(), OldValues: before, NewValues: after), cancellationToken);
                        }
                    }
                    else
                    {
                        failed += changed.Count;
                    }
                }

                if (batch.Count < PageSize)
                {
                    break;
                }
            }

            return new StandingRecalculationOutcome(checkedCount, changedCount, failed);
        }
    }
}

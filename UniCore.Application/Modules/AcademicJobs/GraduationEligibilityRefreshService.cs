using UniCore.Application.Common.Abstractions;
using UniCore.Application.Common.Repositories;
using UniCore.Application.Modules.Graduation;
using UniCore.Application.Modules.Graduation.Specifications;
using UniCore.Domain.Common.Results;
using UniCore.Domain.Modules.Graduation;

namespace UniCore.Application.Modules.AcademicJobs
{
    public sealed record GraduationRefreshOutcome(int Checked, int Changed, int Failed);

    // Daily: every Submitted graduation application gets its eligibility re-checked and the answer stored on it, so the registrar sees whether the
    // student could graduate NOW, not only when they applied. The decision itself stays the registrar's. No user, so no permission check.
    // Safe to run twice: RecordEligibility reports a change only for a first check or a flip, and only a change is saved and audited.
    public sealed class GraduationEligibilityRefreshService(
        IAggregateRepository<GraduationApplication> applications, IGraduationEligibilityService eligibility, IUnitOfWork unitOfWork, IClock clock, IAuditWriter audit)
    {
        public const int PageSize = 100;
        public const int MaxPages = 100;

        private readonly IAggregateRepository<GraduationApplication> _applications = applications;
        private readonly IGraduationEligibilityService _eligibility = eligibility;
        private readonly IUnitOfWork _unitOfWork = unitOfWork;
        private readonly IClock _clock = clock;
        private readonly IAuditWriter _audit = audit;

        public async Task<Result<GraduationRefreshOutcome>> RunAsync(CancellationToken cancellationToken = default)
        {
            var checkedCount = 0;
            var changedCount = 0;
            var failed = 0;

            for (var page = 1; page <= MaxPages && !cancellationToken.IsCancellationRequested; page++)
            {
                var batch = await _applications.ListAsync(new SubmittedGraduationApplicationsPageSpecification(page, PageSize), cancellationToken);
                var changed = new List<(GraduationApplication Application, string Before, string After)>();

                foreach (var application in batch)
                {
                    checkedCount++;

                    var check = await _eligibility.CheckAsync(application.StudentId, cancellationToken);
                    if (!check.TryGetValue(out var result))
                    {
                        failed++;
                        continue;
                    }

                    var before = application.IsEligible is { } was ? $"IsEligible={was}" : "IsEligible=unchecked";
                    var recorded = application.RecordEligibility(result.IsEligible, _clock.UtcNow);

                    if (!recorded.TryGetValue(out var didChange))
                    {
                        failed++;
                        continue;
                    }

                    if (didChange)
                    {
                        _applications.Update(application);
                        changed.Add((application, before, $"IsEligible={result.IsEligible};Unmet={result.Unmet.Count}"));
                    }
                }

                if (changed.Count > 0)
                {
                    var saved = await _unitOfWork.SaveChangesAsync(cancellationToken);
                    if (saved.IsSuccess)
                    {
                        changedCount += changed.Count;

                        foreach (var (application, before, after) in changed)
                        {
                            await _audit.WriteAsync(new AuditEntry(GraduationAuditActions.EligibilityChanged, null, "GraduationApplication", application.Id.ToString(), OldValues: before, NewValues: after), cancellationToken);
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

            return new GraduationRefreshOutcome(checkedCount, changedCount, failed);
        }
    }
}

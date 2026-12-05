using Hangfire;
using Microsoft.Extensions.Logging;
using UniCore.Application.Modules.AcademicJobs;

namespace UniCore.Infrastructure.Modules.AcademicJobs
{
    // Week 22. Each job is scoped (its service uses the DbContext), runs once a day, and does not retry by itself: tomorrow's run does the same work.
    // Every service returns a Result and the job only logs it, so nothing throws.
    public sealed class AttendanceWarningJob(AttendanceWarningRunner runner, ILogger<AttendanceWarningJob> logger)
    {
        public const string RecurringJobId = "attendance-warnings";

        [AutomaticRetry(Attempts = 0)]
        public async Task RunAsync(CancellationToken cancellationToken)
        {
            var result = await runner.RunAsync(cancellationToken);

            if (result.TryGetValue(out var o))
            {
                logger.LogInformation("Attendance warnings: {Sections} sections, {Warnings} warnings, {Failed} failed.", o.Sections, o.Warnings, o.Failed);
            }
            else
            {
                logger.LogWarning("Attendance warnings failed ({ErrorCode}).", result.Error?.Code);
            }
        }
    }

    public sealed class AcademicStandingJob(AcademicStandingRecalculationService service, ILogger<AcademicStandingJob> logger)
    {
        public const string RecurringJobId = "academic-standing";

        [AutomaticRetry(Attempts = 0)]
        public async Task RunAsync(CancellationToken cancellationToken)
        {
            var result = await service.RunAsync(cancellationToken);

            if (result.TryGetValue(out var o))
            {
                logger.LogInformation("Academic standing: {Checked} checked, {Changed} changed, {Failed} failed.", o.Checked, o.Changed, o.Failed);
            }
            else
            {
                logger.LogWarning("Academic standing recalculation failed ({ErrorCode}).", result.Error?.Code);
            }
        }
    }

    public sealed class GraduationEligibilityJob(GraduationEligibilityRefreshService service, ILogger<GraduationEligibilityJob> logger)
    {
        public const string RecurringJobId = "graduation-eligibility";

        [AutomaticRetry(Attempts = 0)]
        public async Task RunAsync(CancellationToken cancellationToken)
        {
            var result = await service.RunAsync(cancellationToken);

            if (result.TryGetValue(out var o))
            {
                logger.LogInformation("Graduation eligibility: {Checked} checked, {Changed} changed, {Failed} failed.", o.Checked, o.Changed, o.Failed);
            }
            else
            {
                logger.LogWarning("Graduation eligibility refresh failed ({ErrorCode}).", result.Error?.Code);
            }
        }
    }
}

using Hangfire;
using Hangfire.Storage;
using Microsoft.Extensions.DependencyInjection;
using UniCore.Infrastructure.Modules.AcademicJobs;
using UniCore.IntegrationTests.Infrastructure;

namespace UniCore.IntegrationTests.Outbox
{
    [Collection(ApiCollection.Name)]
    public sealed class AcademicJobsRegistrationTests(ApiFixture fixture)
    {
        [Theory]
        [InlineData(AttendanceWarningJob.RecurringJobId, "0 5 * * *")]
        [InlineData(AcademicStandingJob.RecurringJobId, "30 5 * * *")]
        [InlineData(GraduationEligibilityJob.RecurringJobId, "0 6 * * *")]
        public void The_academic_jobs_are_registered_to_run_every_day(string id, string cron)
        {
            var storage = fixture.Services.GetRequiredService<JobStorage>();

            using var connection = storage.GetConnection();
            var job = Assert.Single(connection.GetRecurringJobs(), j => j.Id == id);

            Assert.Equal(cron, job.Cron);
        }

        [Fact]
        public void The_academic_jobs_can_be_built_by_the_container()
        {
            using var scope = fixture.Services.CreateScope();

            Assert.NotNull(scope.ServiceProvider.GetRequiredService<AttendanceWarningJob>());
            Assert.NotNull(scope.ServiceProvider.GetRequiredService<AcademicStandingJob>());
            Assert.NotNull(scope.ServiceProvider.GetRequiredService<GraduationEligibilityJob>());
        }
    }
}

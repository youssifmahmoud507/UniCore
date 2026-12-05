using Microsoft.Extensions.DependencyInjection;
using UniCore.Application.Modules.AcademicJobs;

namespace UniCore.Infrastructure.Modules.AcademicJobs
{
    // Everything the Week 22 academic jobs need in the container. Called once from AddInfrastructure.
    public static class AcademicJobsServiceCollectionExtensions
    {
        public static IServiceCollection AddAcademicJobsModule(this IServiceCollection services)
        {
            services.AddScoped<AttendanceWarningRunner>();
            services.AddScoped<AcademicStandingRecalculationService>();
            services.AddScoped<GraduationEligibilityRefreshService>();

            services.AddScoped<AttendanceWarningJob>();
            services.AddScoped<AcademicStandingJob>();
            services.AddScoped<GraduationEligibilityJob>();

            return services;
        }
    }
}

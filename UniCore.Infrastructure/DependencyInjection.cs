using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using UniCore.Application.Common.Abstractions;
using UniCore.Application.Common.Repositories;
using UniCore.Application.Modules.Identity;
using UniCore.Application.Modules.Students;
using UniCore.Domain.Common.Results;
using UniCore.Infrastructure.Common;
using UniCore.Infrastructure.Modules.AcademicJobs;
using UniCore.Infrastructure.Modules.AcademicRealtime;
using UniCore.Infrastructure.Modules.Admissions;
using UniCore.Infrastructure.Modules.Registrations;
using UniCore.Infrastructure.Modules.Attendance;
using UniCore.Infrastructure.Modules.Examination;
using UniCore.Infrastructure.Modules.Assessments;
using UniCore.Infrastructure.Modules.Grading;
using UniCore.Infrastructure.Modules.Transcripts;
using UniCore.Infrastructure.Modules.Graduation;
using UniCore.Infrastructure.Modules.Communication;
using UniCore.Infrastructure.Modules.StudentServices;
using UniCore.Infrastructure.Modules.Scheduling;
using UniCore.Infrastructure.Modules.Audit;
using UniCore.Infrastructure.Modules.Courses;
using UniCore.Infrastructure.Modules.Curriculum;
using UniCore.Infrastructure.Modules.Offerings;
using UniCore.Infrastructure.Modules.Calendar;
using UniCore.Infrastructure.Modules.Identity;
using UniCore.Infrastructure.Modules.People;
using UniCore.Infrastructure.Modules.Platform;
using UniCore.Infrastructure.Modules.Students;
using UniCore.Infrastructure.Modules.University;
using UniCore.Infrastructure.Persistence;
using UniCore.Infrastructure.Persistence.Repositories;

namespace UniCore.Infrastructure
{
    public static class DependencyInjection
    {
        public static IServiceCollection AddInfrastructure(this IServiceCollection services, string connectionString)
        {
            // The cache interceptor clears the cached user access and document types after every save that made them
            // stale (registered by AddCachingModule). Without it, role, permission and user changes stay invisible
            // until the cache entry expires.
            services.AddDbContext<AppDbContext>((provider, options) => options
                .UseSqlServer(connectionString)
                .AddInterceptors(provider.GetRequiredService<UniCore.Infrastructure.Modules.Caching.CacheInvalidationInterceptor>()));

            services.AddSingleton<IClock, SystemClock>();
            services.AddScoped<IUnitOfWork, UnitOfWork>();
            services.AddHttpContextAccessor();
            services.AddScoped<ICurrentUser, CurrentUser>();
            services.AddScoped(typeof(IRepository<>), typeof(GenericRepository<>));

            services.AddDataProtection();


            // Identity core only: JWT authentication is added in the next batch.
            services.AddIdentityCore<ApplicationUser>(IdentityOptionsSetup.Configure)
                .AddRoles<ApplicationRole>()
                .AddEntityFrameworkStores<AppDbContext>()
                .AddDefaultTokenProviders();

            services.AddScoped<IdentitySeeder>();



            services.AddScoped<AuthorizationSeeder>();
            services.AddScoped<IUserAccessContext, UserAccessContext>();
            services.AddScoped<IUserAccessProvider, UserAccessProvider>();
            // IScopeHierarchy and IAcademicPlacementVerifier are registered by AddUniversityModule below.
            services.AddScoped<IPermissionAuthorizer, PermissionAuthorizer>();
            services.AddScoped<IUserAccountService, UserAccountService>();
            services.AddSingleton<IAuditWriter, DbAuditWriter>();
            services.AddScoped<IIdentityAdministration, IdentityAdministration>();
            services.AddScoped<RolePermissionCatalog>();
            services.AddScoped<RoleManagementHandler>();
            services.AddScoped<UserManagementHandler>();
            services.AddScoped<IStudentNumberGenerator, StudentNumberGenerator>();
            services.AddUniversityModule();
            services.AddCalendarModule();//
            services.AddPeopleModule();//
            services.AddAdmissionsModule();
            services.AddCurriculumModule();
            services.AddCoursesModule();
            services.AddOfferingsModule();
            services.AddSchedulingModule();
            services.AddAttendanceModule();
            services.AddExaminationModule();
            services.AddAssessmentsModule();
            services.AddGradingModule();
            services.AddTranscriptsModule();
            services.AddGraduationModule();
            services.AddStudentServicesModule();
            services.AddCommunicationModule();
            services.AddAcademicRealtimeModule();
            services.AddAcademicJobsModule();
            services.AddRegistrationsModule();
            services.AddScoped<IStudentAccountProvisioner, StudentAccountProvisioner>();
            services.AddScoped<StudentAdmissionService>();
            services.AddScoped<StudentManagementHandler>();
            services.AddScoped(typeof(IAggregateRepository<>), typeof(AggregateRepository<>));

            // Use-case handlers (Application layer), registered here because this is the composition root.
            services.AddScoped<LoginHandler>();
            services.AddScoped<RefreshHandler>();
            services.AddScoped<LogoutHandler>();

            services.AddHealthChecks().AddDbContextCheck<AppDbContext>("database", tags: ["ready"]);

            services.AddPlatformModules(connectionString);


            return services;
        }

        public static async Task<Result> SeedIdentityAsync(this IServiceProvider services)
        {
            using var scope = services.CreateScope();

            var identity = scope.ServiceProvider.GetService<IdentitySeeder>();
            var authorization = scope.ServiceProvider.GetService<AuthorizationSeeder>();

            if (identity is null || authorization is null)
            {
                return Result.Fail(Error.Failure("SEEDER_MISSING", "A seeder is not registered."));
            }

            // Roles first: the default role permissions need them.
            var roles = await identity.SeedAsync();
            if (roles.IsFailure)
            {
                return roles;
            }

            return await authorization.SeedAsync();
        }
    }
}

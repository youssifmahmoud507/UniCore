
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Scalar.AspNetCore;
using Serilog;
using Serilog.Events;
using System.Text.Json.Serialization;
using UniCore.Api.Extensions;
using UniCore.Api.Middleware;
using UniCore.Api.Security;
using UniCore.Application.Common.Abstractions;
using UniCore.Infrastructure;
using UniCore.Infrastructure.Common;
using UniCore.Infrastructure.Modules.AcademicRealtime;
using UniCore.Infrastructure.Modules.Email;
using UniCore.Infrastructure.Modules.Grading;
using UniCore.Infrastructure.Modules.Identity;
using UniCore.Infrastructure.Modules.Jobs;
using UniCore.Infrastructure.Modules.Notifications;
using UniCore.Infrastructure.Modules.Workflow;


namespace UniCore.Api
{
    public class Program
    {
        public static async Task Main(string[] args)
        {
            var builder = WebApplication.CreateBuilder(args);

            builder.Host.UseSerilog((context, services, logger) => logger
                .MinimumLevel.Information()
                .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
                .MinimumLevel.Override("Microsoft.EntityFrameworkCore.Database.Command", LogEventLevel.Warning)
                .Enrich.FromLogContext()
                .WriteTo.Console(outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] [{CorrelationId}] {Message:lj}{NewLine}{Exception}"));

            builder.WebHost.ConfigureApiKestrel();

            builder.Services.AddControllers().AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));

            builder.Services.AddOpenApi();


            var connectionString = builder.Configuration.GetConnectionString("DefaultConnection") ?? string.Empty;
            builder.Services.AddInfrastructure(connectionString);
            builder.Services.AddJwtAuthentication(builder.Configuration);
            builder.Services.AddEmailSending(builder.Configuration);
            builder.Services.AddPasswordReset(builder.Configuration);
            builder.Services.AddApiSecurity();
            builder.Services.AddApiRateLimiting();
            builder.Services.AddPermissionAuthorization();

            var app = builder.Build();

            app.UseTrustedProxies();
            app.UseMiddleware<CorrelationIdMiddleware>();
            app.UseMiddleware<SecurityHeadersMiddleware>();
            app.UseSerilogRequestLogging();
            app.UseMiddleware<GlobalExceptionMiddleware>();

            if (app.Environment.IsDevelopment())
            {
                app.MapOpenApi();
                app.MapScalarApiReference();
            }
            else
            {
                app.UseHsts();
            }

            app.UseHttpsRedirection();
            app.UseCors(ApiCorsOptions.PolicyName);
            app.UseAuthentication();
            app.UseRateLimiter();
            app.UseMiddleware<UserAccessMiddleware>();
            app.UseAuthorization();

            app.MapControllers();
            app.MapHub<NotificationHub>(NotificationHub.Path);
            app.MapHub<AcademicHub>(AcademicHub.Path);

            app.MapHealthChecks("/health/live", new HealthCheckOptions
            {
                Predicate = _ => false
            });
            app.MapHealthChecks("/health/ready", new HealthCheckOptions
            {
                Predicate = check => check.Tags.Contains("ready")
            });
            await app.Services.SeedIdentityAsync();
            await app.Services.SeedWorkflowAsync();
            await app.Services.SeedGradingAsync();
            app.MapBackgroundJobsDashboard();
            app.Services.UseBackgroundJobs();

            app.Run();
        }
    }
}

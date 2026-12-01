using Microsoft.Extensions.DependencyInjection;
using UniCore.Application.Common.Abstractions;
using UniCore.Application.Modules.AcademicRealtime;
using UniCore.Domain.Modules.Communication;
using UniCore.Domain.Modules.Grading;
using UniCore.Domain.Modules.Registrations;

namespace UniCore.Infrastructure.Modules.AcademicRealtime
{
    // The academic hub and the handlers that feed it. AddSignalR itself is called once by Developer 2's AddRealtime.
    public static class AcademicRealtimeServiceCollectionExtensions
    {
        public static IServiceCollection AddAcademicRealtimeModule(this IServiceCollection services)
        {
            services.AddSingleton<IAcademicRealtimeSender, SignalRAcademicRealtimeSender>();
            services.AddScoped<AcademicRealtimePublisher>();

            services.AddScoped<IDomainEventHandler<EnrollmentCreated>, EnrollmentCreatedRealtimeHandler>();
            services.AddScoped<IDomainEventHandler<EnrollmentDropped>, EnrollmentDroppedRealtimeHandler>();
            services.AddScoped<IDomainEventHandler<GradePublished>, GradePublishedRealtimeHandler>();
            services.AddScoped<IDomainEventHandler<GradeCorrected>, GradeCorrectedRealtimeHandler>();
            services.AddScoped<IDomainEventHandler<AnnouncementPublished>, AnnouncementPublishedRealtimeHandler>();
            services.AddScoped<IDomainEventHandler<MessageSent>, MessageSentRealtimeHandler>();

            return services;
        }
    }
}

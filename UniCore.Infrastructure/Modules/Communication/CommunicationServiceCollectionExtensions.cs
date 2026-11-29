using Microsoft.Extensions.DependencyInjection;
using UniCore.Application.Common.Abstractions;
using UniCore.Application.Modules.Communication;
using UniCore.Domain.Modules.Communication;

namespace UniCore.Infrastructure.Modules.Communication
{
    // Everything the Communication module needs in the container. Called once from AddInfrastructure.
    public static class CommunicationServiceCollectionExtensions
    {
        public static IServiceCollection AddCommunicationModule(this IServiceCollection services)
        {
            services.AddScoped<AnnouncementAccess>();
            services.AddScoped<AnnouncementAudienceResolver>();
            services.AddScoped<AnnouncementHandler>();
            services.AddScoped<MessagingHandler>();

            // Publishing an announcement tells its people (Notifications module, Developer 2).
            services.AddScoped<IDomainEventHandler<AnnouncementPublished>, AnnouncementPublishedNotificationHandler>();

            return services;
        }
    }
}

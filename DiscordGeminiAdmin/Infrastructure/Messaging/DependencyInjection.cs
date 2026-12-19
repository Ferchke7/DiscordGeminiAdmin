using DiscordGeminiAdmin.SharedKernel;
using Npgsql;
using Wolverine;
using Wolverine.EntityFrameworkCore;
using Wolverine.ErrorHandling;
using Wolverine.Postgresql;

namespace DiscordGeminiAdmin.Infrastructure.Messaging;

public static class DependencyInjection
{
    extension(IServiceCollection services)
    {
        /// <summary>Wolverine как in-process медиатор: находит *UseCase и *DomainEventHandler.</summary>
        public IServiceCollection AddMessaging(IConfiguration configuration)
        {
            return services.AddWolverine(opts =>
            {
                opts.Discovery.IncludeAssembly(typeof(DiscordGeminiAdmin.Application.DependencyInjection).Assembly);
                opts.Discovery.CustomizeHandlerDiscovery(t =>
                {
                    t.Includes.WithNameSuffix("UseCase");
                    t.Includes.WithNameSuffix("DomainEventHandler");
                });
                opts.PersistMessagesWithPostgresql(configuration.GetConnectionString("DefaultConnection")!);
                opts.UseEntityFrameworkCoreTransactions();
                opts.OnException<NpgsqlException>(ex => ex.IsTransient)
                    .RetryWithCooldown(
                        TimeSpan.FromMilliseconds(500),
                        TimeSpan.FromSeconds(2));
                opts.PublishDomainEventsFromEntityFrameworkCore<AggregationRoot<Guid>>(x => x.DomainEvents);
            });
        }
    }
}

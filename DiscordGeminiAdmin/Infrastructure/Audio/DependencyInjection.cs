using DiscordGeminiAdmin.Application.Dependencies.Audio;
using Lavalink4NET;
using Lavalink4NET.Extensions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace DiscordGeminiAdmin.Infrastructure.Audio;

internal static class DependencyInjection
{
    public static IServiceCollection AddAudio(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddLavalink<NetCordLavalinkClientWrapper>();

        // Заменяем синхронно блокирующий AudioServiceHost на фоновый ResilientAudioStartupHostedService,
        // чтобы перезапуск или прогрев Lavalink никогда не блокировал запуск Discord-бота.
        var defaultHost = services.FirstOrDefault(d =>
            d.ServiceType == typeof(IHostedService)
            && d.ImplementationType?.Name == "AudioServiceHost");
        if (defaultHost is not null)
        {
            services.Remove(defaultHost);
        }

        services.ConfigureLavalink(options =>
        {
            var baseAddress = configuration["Lavalink:BaseAddress"] ?? "http://localhost:2333";
            var wsAddress = configuration["Lavalink:WebSocketAddress"] ?? "ws://localhost:2333/v4/websocket";
            options.BaseAddress = new Uri(baseAddress);
            options.WebSocketUri = new Uri(wsAddress);
            options.Passphrase = configuration["Lavalink:Passphrase"] ?? "youshallnotpass";
            options.ReadyTimeout = TimeSpan.FromSeconds(15);
            options.ResumptionOptions = new LavalinkSessionResumptionOptions(TimeSpan.FromSeconds(60));
        });

        services.AddSingleton<IMusicPlayerService, LavalinkMusicPlayerService>();
        services.AddHostedService<ResilientAudioStartupHostedService>();
        services.AddHostedService<VoiceInactivityHostedService>();

        return services;
    }
}

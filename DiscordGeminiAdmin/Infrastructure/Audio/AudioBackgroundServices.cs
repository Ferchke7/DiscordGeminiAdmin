using System.Collections.Concurrent;
using Lavalink4NET;
using Lavalink4NET.Clients;
using Lavalink4NET.Players;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DiscordGeminiAdmin.Infrastructure.Audio;

/// <summary>
/// Запускает подключение к Lavalink в фоновом режиме, не блокируя старт основного Discord Gateway бота,
/// и автоматически переподключается при перезапуске контейнера Lavalink.
/// </summary>
internal sealed class ResilientAudioStartupHostedService(
    IAudioService audioService,
    ILogger<ResilientAudioStartupHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var delay = TimeSpan.FromSeconds(2);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await audioService.StartAsync(stoppingToken);
                logger.LogInformation("Музыкальная подсистема Lavalink4NET успешно запущена.");
                return;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogWarning(
                    ex,
                    "Lavalink пока недоступен. Повторная попытка подключения через {Seconds} сек.",
                    delay.TotalSeconds);

                await Task.Delay(delay, stoppingToken);
                delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, 30));
            }
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        try
        {
            await audioService.StopAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Ошибка при остановке Lavalink4NET");
        }

        await base.StopAsync(cancellationToken);
    }
}

/// <summary>
/// Автоматически отключает музыкальный плеер из пустых или простаивающих голосовых каналов (экономия CPU/трафика).
/// </summary>
internal sealed class VoiceInactivityHostedService(
    IAudioService audioService,
    IDiscordClientWrapper discordClient,
    TimeProvider timeProvider,
    ILogger<VoiceInactivityHostedService> logger) : BackgroundService
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan MaxIdleDuration = TimeSpan.FromMinutes(3);
    private readonly ConcurrentDictionary<ulong, DateTimeOffset> _idleSinceByGuild = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(CheckInterval);

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            foreach (var player in audioService.Players.Players.ToList())
            {
                try
                {
                    if (player.State == PlayerState.Destroyed)
                    {
                        _idleSinceByGuild.TryRemove(player.GuildId, out _);
                        continue;
                    }

                    var listeners = await discordClient.GetChannelUsersAsync(
                        player.GuildId,
                        player.VoiceChannelId,
                        includeBots: false,
                        cancellationToken: stoppingToken);

                    var isIdle = listeners.IsEmpty
                                 || player.CurrentTrack is null
                                 || player.State is PlayerState.NotPlaying;

                    if (!isIdle)
                    {
                        _idleSinceByGuild.TryRemove(player.GuildId, out _);
                        continue;
                    }

                    var now = timeProvider.GetUtcNow();
                    var idleStart = _idleSinceByGuild.GetOrAdd(player.GuildId, now);
                    if (now - idleStart >= MaxIdleDuration)
                    {
                        _idleSinceByGuild.TryRemove(player.GuildId, out _);
                        await player.StopAsync(stoppingToken);
                        await player.DisconnectAsync(stoppingToken);
                        logger.LogInformation(
                            "Плеер гильдии {GuildId} автоматически отключён из-за отсутствия слушателей/активности.",
                            player.GuildId);
                    }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    logger.LogDebug(ex, "Ошибка проверки активности плеера гильдии {GuildId}", player.GuildId);
                }
            }
        }
    }
}

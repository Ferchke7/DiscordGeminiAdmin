using System.Collections.Concurrent;
using System.Collections.Immutable;
using Lavalink4NET.Clients;
using Lavalink4NET.Clients.Events;
using Lavalink4NET.Events;
using Microsoft.Extensions.Logging;
using NetCord.Gateway;
using LavalinkVoiceState = Lavalink4NET.Clients.VoiceState;

namespace DiscordGeminiAdmin.Infrastructure.Audio;

/// <summary>
/// Надёжный адаптер между NetCord GatewayClient и Lavalink4NET IDiscordClientWrapper.
/// Изолирует голосовые сессии по паре (GuildId, UserId), корректно ожидает события READY
/// и подключает бота с selfDeaf = true.
/// </summary>
public sealed class NetCordLavalinkClientWrapper : IDiscordClientWrapper, IDisposable
{
    private readonly GatewayClient _gatewayClient;
    private readonly ILogger<NetCordLavalinkClientWrapper> _logger;
    private readonly ConcurrentDictionary<(ulong GuildId, ulong UserId), LavalinkVoiceState> _voiceStates = new();
    private readonly TaskCompletionSource<ClientInformation> _readyTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private ulong _currentUserId;
    private int _isGatewayReady;

    public event AsyncEventHandler<VoiceServerUpdatedEventArgs>? VoiceServerUpdated;
    public event AsyncEventHandler<VoiceStateUpdatedEventArgs>? VoiceStateUpdated;

    public NetCordLavalinkClientWrapper(
        GatewayClient gatewayClient,
        ILogger<NetCordLavalinkClientWrapper> logger)
    {
        _gatewayClient = gatewayClient;
        _logger = logger;

        if (_gatewayClient.Cache.User is { } cachedUser)
        {
            _currentUserId = cachedUser.Id;
            Volatile.Write(ref _isGatewayReady, 1);
            _readyTcs.TrySetResult(new ClientInformation("NetCord", cachedUser.Id, 1));
        }

        _gatewayClient.Ready += HandleReadyAsync;
        _gatewayClient.VoiceServerUpdate += HandleVoiceServerUpdateAsync;
        _gatewayClient.VoiceStateUpdate += HandleVoiceStateUpdateAsync;
    }

    public async ValueTask<ClientInformation> WaitForReadyAsync(CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref _isGatewayReady) == 1 && _currentUserId != 0)
        {
            return new ClientInformation("NetCord", _currentUserId, 1);
        }

        if (_gatewayClient.Cache.User is { } user)
        {
            _currentUserId = user.Id;
            Volatile.Write(ref _isGatewayReady, 1);
            var info = new ClientInformation("NetCord", user.Id, 1);
            _readyTcs.TrySetResult(info);
            return info;
        }

        return await _readyTcs.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask SendVoiceUpdateAsync(
        ulong guildId,
        ulong? voiceChannelId,
        bool selfDeaf = false,
        bool selfMute = false,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var effectiveDeaf = voiceChannelId.HasValue || selfDeaf;
            var props = new VoiceStateProperties(guildId, voiceChannelId)
            {
                SelfDeaf = effectiveDeaf,
                SelfMute = selfMute
            };

            await _gatewayClient.UpdateVoiceStateAsync(props, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Ошибка обновления голосового состояния бота в гильдии {GuildId}", guildId);
            throw;
        }
    }

    public ValueTask<ImmutableArray<ulong>> GetChannelUsersAsync(
        ulong guildId,
        ulong voiceChannelId,
        bool includeBots = false,
        CancellationToken cancellationToken = default)
    {
        var botId = _currentUserId != 0 ? _currentUserId : _gatewayClient.Cache.User?.Id ?? _gatewayClient.Id;

        if (_gatewayClient.Cache.Guilds.TryGetValue(guildId, out var guild))
        {
            var users = guild.VoiceStates.Values
                .Where(s => s.ChannelId == voiceChannelId)
                .Where(s =>
                {
                    if (includeBots)
                        return true;
                    if (s.UserId == botId)
                        return false;
                    // Если участник ещё не попал в guild.Users кэш, считаем его реальным слушателем, чтобы не выкинуть бота
                    return !guild.Users.TryGetValue(s.UserId, out var u) || !u.IsBot;
                })
                .Select(s => s.UserId)
                .ToImmutableArray();

            return ValueTask.FromResult(users);
        }

        return ValueTask.FromResult(ImmutableArray<ulong>.Empty);
    }

    private ValueTask HandleReadyAsync(ReadyEventArgs args)
    {
        _currentUserId = args.User.Id;
        Volatile.Write(ref _isGatewayReady, 1);
        _readyTcs.TrySetResult(new ClientInformation("NetCord", args.User.Id, 1));
        return ValueTask.CompletedTask;
    }

    private async ValueTask HandleVoiceServerUpdateAsync(VoiceServerUpdateEventArgs args)
    {
        if (VoiceServerUpdated is { } handler && !string.IsNullOrWhiteSpace(args.Endpoint))
        {
            var voiceServer = new VoiceServer(args.Token, args.Endpoint);
            var eventArgs = new VoiceServerUpdatedEventArgs(args.GuildId, voiceServer);
            await handler.Invoke(this, eventArgs).ConfigureAwait(false);
        }
    }

    private async ValueTask HandleVoiceStateUpdateAsync(NetCord.Gateway.VoiceState args)
    {
        var currentUserId = _currentUserId != 0 ? _currentUserId : _gatewayClient.Cache.User?.Id ?? _gatewayClient.Id;
        var isCurrentUser = currentUserId != 0 && args.UserId == currentUserId;

        var key = (args.GuildId, args.UserId);
        var newVoiceState = new LavalinkVoiceState(args.ChannelId, args.SessionId);
        _voiceStates.TryGetValue(key, out var oldVoiceState);

        if (args.ChannelId.HasValue)
            _voiceStates[key] = newVoiceState;
        else
            _voiceStates.TryRemove(key, out _);

        if (VoiceStateUpdated is { } handler)
        {
            var eventArgs = new VoiceStateUpdatedEventArgs(
                args.GuildId,
                args.UserId,
                isCurrentUser,
                newVoiceState,
                oldVoiceState);

            await handler.Invoke(this, eventArgs).ConfigureAwait(false);
        }
    }

    public void Dispose()
    {
        _gatewayClient.Ready -= HandleReadyAsync;
        _gatewayClient.VoiceServerUpdate -= HandleVoiceServerUpdateAsync;
        _gatewayClient.VoiceStateUpdate -= HandleVoiceStateUpdateAsync;
    }
}

using System.Collections.Concurrent;
using System.Web;
using DiscordGeminiAdmin.Application.Dependencies.Audio;
using DiscordGeminiAdmin.Domain.Music;
using DiscordGeminiAdmin.SharedKernel;
using FluentResults;
using Lavalink4NET;
using Lavalink4NET.Clients;
using Lavalink4NET.Filters;
using Lavalink4NET.Players;
using Lavalink4NET.Players.Queued;
using Lavalink4NET.Rest.Entities.Tracks;
using Lavalink4NET.Tracks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DiscordGeminiAdmin.Infrastructure.Audio;

internal sealed class LavalinkMusicPlayerService(
    IAudioService audioService,
    IDiscordClientWrapper discordClient,
    ILogger<LavalinkMusicPlayerService> logger) : IMusicPlayerService
{
    private const int PageSize = 10;
    private static readonly TimeSpan NodeReadyWaitTimeout = TimeSpan.FromSeconds(8);

    private readonly ConcurrentDictionary<ulong, MusicFilterPreset> _activeFilters = new();

    private static readonly IOptions<QueuedLavalinkPlayerOptions> DefaultPlayerOptions =
        Options.Create(new QueuedLavalinkPlayerOptions
        {
            SelfDeaf = true,
            SelfMute = false,
            DisconnectOnStop = false,
            DisconnectOnDestroy = true,
            ClearQueueOnStop = true
        });

    public async Task<Result<MusicPlayResultDto>> PlayAsync(
        GuildId guildId,
        ulong voiceChannelId,
        string sanitizedQuery,
        bool isDirectUrl,
        bool hasSearchPrefix,
        CancellationToken ct)
    {
        var readyCheck = await EnsureAudioNodeReadyAsync(ct);
        if (readyCheck.IsFailed)
            return Result.Fail<MusicPlayResultDto>(readyCheck.Errors);

        QueuedLavalinkPlayer player;
        try
        {
            player = await JoinOrMovePlayerAsync(guildId.Value, voiceChannelId, ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Не удалось подключиться к голосовому каналу {ChannelId} в гильдии {GuildId}", voiceChannelId, guildId.Value);
            return Result.Fail(MusicErrors.LavalinkUnavailable);
        }

        var searchResult = await LoadWithFallbacksAsync(sanitizedQuery, isDirectUrl, hasSearchPrefix, ct);
        if (!searchResult.HasMatches || searchResult.IsFailed)
        {
            return Result.Fail(MusicErrors.TrackNotFound(sanitizedQuery));
        }

        var wasIdle = player.CurrentTrack is null && player.State is not PlayerState.Playing and not PlayerState.Paused;

        if (searchResult.IsPlaylist && searchResult.Tracks.Length > 0)
        {
            // Для ссылок вида youtube.com/watch?v=...&list=RD... (автомикс с выбранным видео) ставим выбранный трек первым
            var tracks = searchResult.Tracks.ToArray();
            var isYoutubeRadioMix = isDirectUrl
                                    && sanitizedQuery.Contains("watch?v=", StringComparison.OrdinalIgnoreCase)
                                    && sanitizedQuery.Contains("list=RD", StringComparison.OrdinalIgnoreCase);

            if (isYoutubeRadioMix && searchResult.Playlist?.SelectedTrack is { } selected)
            {
                var restTracks = tracks.Where(t => t.Identifier != selected.Identifier).Take(24).ToArray();
                tracks = [selected, .. restTracks];
            }

            var firstTrack = tracks[0];
            var queuePos = await player.PlayAsync(firstTrack, cancellationToken: ct);

            if (tracks.Length > 1)
            {
                var remaining = tracks.Skip(1).Select(t => (ITrackQueueItem)new TrackQueueItem(t)).ToList();
                await player.Queue.AddRangeAsync(remaining, ct);
            }

            var totalSeconds = tracks.Where(t => !t.IsLiveStream).Sum(t => t.Duration.TotalSeconds);
            var playlistName = !string.IsNullOrWhiteSpace(searchResult.Playlist?.Name)
                ? searchResult.Playlist.Name
                : "Плейлист";

            return Result.Ok(new MusicPlayResultDto(
                IsPlaylist: true,
                PlaylistName: playlistName,
                TracksAdded: tracks.Length,
                PrimaryTrack: MapTrack(firstTrack),
                StartedImmediately: wasIdle && queuePos == 0,
                QueuePosition: queuePos,
                TotalDuration: TimeSpan.FromSeconds(totalSeconds)));
        }

        var singleTrack = searchResult.Track ?? searchResult.Tracks.FirstOrDefault();
        if (singleTrack is null)
            return Result.Fail(MusicErrors.TrackNotFound(sanitizedQuery));

        var position = await player.PlayAsync(singleTrack, cancellationToken: ct);
        return Result.Ok(new MusicPlayResultDto(
            IsPlaylist: false,
            PlaylistName: null,
            TracksAdded: 1,
            PrimaryTrack: MapTrack(singleTrack),
            StartedImmediately: wasIdle && position == 0,
            QueuePosition: position,
            TotalDuration: singleTrack.Duration));
    }

    public async Task<MusicPlayerStateDto> GetStateAsync(GuildId guildId, int page = 1, CancellationToken ct = default)
    {
        if (!audioService.Players.TryGetPlayer<QueuedLavalinkPlayer>(guildId.Value, out var player)
            || player is null
            || player.State == PlayerState.Destroyed)
        {
            _activeFilters.TryRemove(guildId.Value, out _);
            return new MusicPlayerStateDto(
                IsConnected: false,
                IsPaused: false,
                VoiceChannelId: null,
                VolumePercent: 100,
                RepeatMode: MusicRepeatMode.Off,
                ActiveFilter: MusicFilterPreset.Off,
                Position: TimeSpan.Zero,
                CurrentTrack: null,
                TotalQueueCount: 0,
                QueuePage: [],
                CurrentPage: 1,
                TotalPages: 1);
        }

        await ValueTask.CompletedTask;
        var totalQueue = player.Queue.Count;
        var totalPages = Math.Max(1, (int)Math.Ceiling(totalQueue / (double)PageSize));
        var currentPage = Math.Clamp(page, 1, totalPages);
        var skip = (currentPage - 1) * PageSize;

        var pageTracks = player.Queue
            .Skip(skip)
            .Take(PageSize)
            .Select(i => i.Track)
            .OfType<LavalinkTrack>()
            .Select(MapTrack)
            .ToList();

        var filter = _activeFilters.GetValueOrDefault(guildId.Value, MusicFilterPreset.Off);

        return new MusicPlayerStateDto(
            IsConnected: true,
            IsPaused: player.IsPaused,
            VoiceChannelId: player.VoiceChannelId,
            VolumePercent: (int)Math.Round(player.Volume * 100f),
            RepeatMode: MapRepeatMode(player.RepeatMode),
            ActiveFilter: filter,
            Position: player.Position?.Position ?? TimeSpan.Zero,
            CurrentTrack: player.CurrentTrack is { } cur ? MapTrack(cur) : null,
            TotalQueueCount: totalQueue,
            QueuePage: pageTracks,
            CurrentPage: currentPage,
            TotalPages: totalPages);
    }

    public async Task<Result<MusicTrackDto>> PauseAsync(GuildId guildId, CancellationToken ct)
    {
        var player = await GetActivePlayerAsync(guildId, ct);
        if (player?.CurrentTrack is null)
            return Result.Fail(MusicErrors.NothingPlaying);

        if (!player.IsPaused)
            await player.PauseAsync(ct);

        return Result.Ok(MapTrack(player.CurrentTrack));
    }

    public async Task<Result<MusicTrackDto>> ResumeAsync(GuildId guildId, CancellationToken ct)
    {
        var player = await GetActivePlayerAsync(guildId, ct);
        if (player?.CurrentTrack is null)
            return Result.Fail(MusicErrors.NothingPlaying);

        if (player.IsPaused)
            await player.ResumeAsync(ct);

        return Result.Ok(MapTrack(player.CurrentTrack));
    }

    public async Task<Result<(bool IsPaused, MusicTrackDto Track)>> TogglePauseAsync(GuildId guildId, CancellationToken ct)
    {
        var player = await GetActivePlayerAsync(guildId, ct);
        if (player?.CurrentTrack is null)
            return Result.Fail(MusicErrors.NothingPlaying);

        var trackDto = MapTrack(player.CurrentTrack);
        if (player.IsPaused)
        {
            await player.ResumeAsync(ct);
            return Result.Ok((false, trackDto));
        }

        await player.PauseAsync(ct);
        return Result.Ok((true, trackDto));
    }

    public async Task<Result<(MusicTrackDto Skipped, MusicTrackDto? Next)>> SkipAsync(GuildId guildId, int count, CancellationToken ct)
    {
        var player = await GetActivePlayerAsync(guildId, ct);
        if (player?.CurrentTrack is null)
            return Result.Fail(MusicErrors.NothingPlaying);

        var skipped = MapTrack(player.CurrentTrack);
        await player.SkipAsync(Math.Max(1, count), ct);
        var next = player.CurrentTrack is { } n ? MapTrack(n) : null;
        return Result.Ok((skipped, next));
    }

    public async Task<Result> StopAndDisconnectAsync(GuildId guildId, CancellationToken ct)
    {
        _activeFilters.TryRemove(guildId.Value, out _);
        var player = await GetActivePlayerAsync(guildId, ct);
        if (player is null)
            return Result.Ok();

        await player.StopAsync(ct);
        await player.DisconnectAsync(ct);
        return Result.Ok();
    }

    public async Task<Result<int>> ShuffleQueueAsync(GuildId guildId, CancellationToken ct)
    {
        var player = await GetActivePlayerAsync(guildId, ct);
        if (player is null || player.Queue.Count == 0)
            return Result.Fail(MusicErrors.QueueEmpty);

        await player.Queue.ShuffleAsync(ct);
        return Result.Ok(player.Queue.Count);
    }

    public async Task<Result<MusicRepeatMode>> SetRepeatModeAsync(GuildId guildId, MusicRepeatMode mode, CancellationToken ct)
    {
        var player = await GetActivePlayerAsync(guildId, ct);
        if (player is null)
            return Result.Fail(MusicErrors.NothingPlaying);

        player.RepeatMode = mode switch
        {
            MusicRepeatMode.Track => TrackRepeatMode.Track,
            MusicRepeatMode.Queue => TrackRepeatMode.Queue,
            _ => TrackRepeatMode.None
        };

        return Result.Ok(mode);
    }

    public async Task<Result<int>> SetVolumeAsync(GuildId guildId, int volumePercent, CancellationToken ct)
    {
        var player = await GetActivePlayerAsync(guildId, ct);
        if (player is null)
            return Result.Fail(MusicErrors.NothingPlaying);

        var clamped = Math.Clamp(volumePercent, 1, 150);
        await player.SetVolumeAsync(clamped / 100f, ct);
        return Result.Ok(clamped);
    }

    public async Task<Result<(MusicTrackDto Track, TimeSpan NewPosition)>> SeekAsync(
        GuildId guildId,
        TimeSpan targetPosition,
        bool isRelative,
        CancellationToken ct)
    {
        var player = await GetActivePlayerAsync(guildId, ct);
        if (player?.CurrentTrack is null)
            return Result.Fail(MusicErrors.NothingPlaying);

        var currentTrack = player.CurrentTrack;
        if (currentTrack.IsLiveStream)
            return Result.Fail(MusicErrors.LiveStreamCannotSeek);

        var currentPos = player.Position?.Position ?? TimeSpan.Zero;
        var nextPos = isRelative ? currentPos + targetPosition : targetPosition;
        if (nextPos < TimeSpan.Zero)
            nextPos = TimeSpan.Zero;
        if (currentTrack.Duration > TimeSpan.Zero && nextPos > currentTrack.Duration)
            nextPos = currentTrack.Duration - TimeSpan.FromSeconds(1);

        await player.SeekAsync(nextPos, ct);
        return Result.Ok((MapTrack(currentTrack), nextPos));
    }

    public async Task<Result<MusicFilterPreset>> ApplyFilterAsync(GuildId guildId, MusicFilterPreset preset, CancellationToken ct)
    {
        var player = await GetActivePlayerAsync(guildId, ct);
        if (player is null)
            return Result.Fail(MusicErrors.NothingPlaying);

        player.Filters.Clear();

        switch (preset)
        {
            case MusicFilterPreset.BassBoost:
            {
                var eq = new Equalizer
                {
                    Band0 = 0.25f,
                    Band1 = 0.30f,
                    Band2 = 0.22f,
                    Band3 = 0.12f,
                    Band4 = 0.05f
                };
                player.Filters.Equalizer = new EqualizerFilterOptions(eq);
                break;
            }
            case MusicFilterPreset.Nightcore:
            {
                player.Filters.Timescale = new TimescaleFilterOptions(Speed: 1.22f, Pitch: 1.24f, Rate: 1.0f);
                break;
            }
            case MusicFilterPreset.Vaporwave:
            {
                player.Filters.Timescale = new TimescaleFilterOptions(Speed: 0.84f, Pitch: 0.82f, Rate: 1.0f);
                player.Filters.LowPass = new LowPassFilterOptions(Smoothing: 16.0f);
                break;
            }
            case MusicFilterPreset.EightD:
            {
                player.Filters.Rotation = new RotationFilterOptions(Frequency: 0.2f);
                break;
            }
            case MusicFilterPreset.LoFi:
            {
                var eq = new Equalizer
                {
                    Band0 = 0.15f,
                    Band1 = 0.18f,
                    Band11 = -0.15f,
                    Band12 = -0.20f,
                    Band13 = -0.25f,
                    Band14 = -0.25f
                };
                player.Filters.Equalizer = new EqualizerFilterOptions(eq);
                player.Filters.LowPass = new LowPassFilterOptions(Smoothing: 15.0f);
                break;
            }
            case MusicFilterPreset.Karaoke:
            {
                player.Filters.Karaoke = new KaraokeFilterOptions(Level: 1.0f, MonoLevel: 1.0f, FilterBand: 220.0f, FilterWidth: 100.0f);
                break;
            }
            case MusicFilterPreset.Tremolo:
            {
                player.Filters.Tremolo = new TremoloFilterOptions(Frequency: 4.0f, Depth: 0.45f);
                break;
            }
        }

        await player.Filters.CommitAsync(ct);

        if (preset == MusicFilterPreset.Off)
            _activeFilters.TryRemove(guildId.Value, out _);
        else
            _activeFilters[guildId.Value] = preset;

        return Result.Ok(preset);
    }

    public async Task<Result<MusicTrackDto>> RemoveFromQueueAsync(GuildId guildId, int oneBasedIndex, CancellationToken ct)
    {
        var player = await GetActivePlayerAsync(guildId, ct);
        if (player is null || player.Queue.Count == 0)
            return Result.Fail(MusicErrors.QueueEmpty);

        if (oneBasedIndex < 1 || oneBasedIndex > player.Queue.Count)
            return Result.Fail(MusicErrors.QueueIndexOutOfRange(player.Queue.Count));

        var item = player.Queue[oneBasedIndex - 1];
        var dto = item.Track is { } t
            ? MapTrack(t)
            : new MusicTrackDto("Трек", "Неизвестен", TimeSpan.Zero, null, null, null, false);

        await player.Queue.RemoveAtAsync(oneBasedIndex - 1, ct);
        return Result.Ok(dto);
    }

    public async Task<Result<int>> ClearQueueAsync(GuildId guildId, CancellationToken ct)
    {
        var player = await GetActivePlayerAsync(guildId, ct);
        if (player is null || player.Queue.Count == 0)
            return Result.Fail(MusicErrors.QueueEmpty);

        var cleared = await player.Queue.ClearAsync(ct);
        return Result.Ok(cleared);
    }

    private async Task<Result> EnsureAudioNodeReadyAsync(CancellationToken ct)
    {
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(NodeReadyWaitTimeout);
            await audioService.WaitForReadyAsync(timeoutCts.Token);
            return Result.Ok();
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Result.Fail(MusicErrors.LavalinkUnavailable);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Узел Lavalink не готов к воспроизведению");
            return Result.Fail(MusicErrors.LavalinkUnavailable);
        }
    }

    private async Task<QueuedLavalinkPlayer> JoinOrMovePlayerAsync(ulong guildId, ulong targetVoiceChannelId, CancellationToken ct)
    {
        var existing = await audioService.Players.GetPlayerAsync<QueuedLavalinkPlayer>(guildId, ct);
        if (existing is not null && existing.State != PlayerState.Destroyed)
        {
            if (existing.VoiceChannelId == targetVoiceChannelId)
                return existing;

            var listenersInCurrent = await discordClient.GetChannelUsersAsync(guildId, existing.VoiceChannelId, includeBots: false, cancellationToken: ct);
            if (listenersInCurrent.IsEmpty || existing.CurrentTrack is null)
            {
                return await audioService.Players.JoinAsync(
                    guildId,
                    targetVoiceChannelId,
                    PlayerFactory.Queued,
                    DefaultPlayerOptions,
                    ct);
            }

            return existing;
        }

        return await audioService.Players.JoinAsync(
            guildId,
            targetVoiceChannelId,
            PlayerFactory.Queued,
            DefaultPlayerOptions,
            ct);
    }

    private async Task<TrackLoadResult> LoadWithFallbacksAsync(
        string query,
        bool isDirectUrl,
        bool hasSearchPrefix,
        CancellationToken ct)
    {
        try
        {
            if (isDirectUrl || hasSearchPrefix)
            {
                var direct = await audioService.Tracks.LoadTracksAsync(query, TrackSearchMode.None, cancellationToken: ct);
                if (direct.HasMatches && !direct.IsFailed)
                    return direct;

                // Если прямая ссылка (например Яндекс.Музыка / Spotify без API-токена) не загрузилась — ищем по текстовой подсказке из URL
                var fallbackHint = ExtractSearchHintFromUrl(query);
                if (!string.IsNullOrWhiteSpace(fallbackHint))
                {
                    return await SearchMultiPlatformAsync(fallbackHint, ct);
                }

                return direct;
            }

            return await SearchMultiPlatformAsync(query, ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Ошибка загрузки треков по запросу {Query}", query);
            return default;
        }
    }

    private async Task<TrackLoadResult> SearchMultiPlatformAsync(string searchQuery, CancellationToken ct)
    {
        TrackSearchMode[] modes =
        [
            TrackSearchMode.YouTubeMusic,
            TrackSearchMode.YouTube,
            TrackSearchMode.SoundCloud
        ];

        TrackLoadResult last = default;
        foreach (var mode in modes)
        {
            last = await audioService.Tracks.LoadTracksAsync(searchQuery, mode, cancellationToken: ct);
            if (last.HasMatches && !last.IsFailed)
                return last;
        }

        return last;
    }

    private static string? ExtractSearchHintFromUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return null;

        var queryParams = HttpUtility.ParseQueryString(uri.Query);
        var q = queryParams["text"] ?? queryParams["q"];
        if (!string.IsNullOrWhiteSpace(q))
            return q;

        var segments = uri.Segments
            .Select(s => Uri.UnescapeDataString(s.Trim('/')))
            .Where(s => !string.IsNullOrWhiteSpace(s)
                        && s is not ("album" or "track" or "users" or "playlists" or "intl-ru" or "watch"))
            .Where(s => !s.All(char.IsDigit))
            .ToList();

        return segments.Count > 0 ? string.Join(' ', segments).Replace('-', ' ') : null;
    }

    private async ValueTask<QueuedLavalinkPlayer?> GetActivePlayerAsync(GuildId guildId, CancellationToken ct)
    {
        var player = await audioService.Players.GetPlayerAsync<QueuedLavalinkPlayer>(guildId.Value, ct);
        return player is { State: not PlayerState.Destroyed } ? player : null;
    }

    private static MusicTrackDto MapTrack(LavalinkTrack track) =>
        new(
            Title: string.IsNullOrWhiteSpace(track.Title) ? "Неизвестный трек" : track.Title,
            Author: string.IsNullOrWhiteSpace(track.Author) ? "Неизвестный исполнитель" : track.Author,
            Duration: track.Duration,
            Uri: track.Uri,
            ArtworkUri: track.ArtworkUri,
            SourceName: track.SourceName,
            IsLiveStream: track.IsLiveStream);

    private static MusicRepeatMode MapRepeatMode(TrackRepeatMode mode) =>
        mode switch
        {
            TrackRepeatMode.Track => MusicRepeatMode.Track,
            TrackRepeatMode.Queue => MusicRepeatMode.Queue,
            _ => MusicRepeatMode.Off
        };
}

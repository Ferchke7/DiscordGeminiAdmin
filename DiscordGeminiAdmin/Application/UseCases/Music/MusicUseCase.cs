using DiscordGeminiAdmin.Application.Dependencies.Audio;
using DiscordGeminiAdmin.Domain.Music;
using DiscordGeminiAdmin.SharedKernel;
using FluentResults;

namespace DiscordGeminiAdmin.Application.UseCases.Music;

public sealed record PlayMusic(
    GuildId GuildId,
    ulong? UserVoiceChannelId,
    string Query);

public sealed record PlayRadio(
    GuildId GuildId,
    ulong? UserVoiceChannelId,
    string? PresetKey);

public sealed record GetMusicState(GuildId GuildId, int Page = 1);

public sealed record PauseMusic(GuildId GuildId, ulong? UserVoiceChannelId, bool IsModerator);
public sealed record ResumeMusic(GuildId GuildId, ulong? UserVoiceChannelId, bool IsModerator);
public sealed record TogglePauseMusic(GuildId GuildId, ulong? UserVoiceChannelId, bool IsModerator);
public sealed record SkipMusic(GuildId GuildId, int Count, ulong? UserVoiceChannelId, bool IsModerator);
public sealed record StopMusic(GuildId GuildId, ulong? UserVoiceChannelId, bool IsModerator);
public sealed record ShuffleMusic(GuildId GuildId, ulong? UserVoiceChannelId, bool IsModerator);
public sealed record SetMusicRepeat(GuildId GuildId, MusicRepeatMode Mode, ulong? UserVoiceChannelId, bool IsModerator);
public sealed record CycleMusicRepeat(GuildId GuildId, ulong? UserVoiceChannelId, bool IsModerator);
public sealed record SetMusicVolume(GuildId GuildId, int VolumePercent, ulong? UserVoiceChannelId, bool IsModerator);
public sealed record AdjustMusicVolume(GuildId GuildId, int DeltaPercent, ulong? UserVoiceChannelId, bool IsModerator);
public sealed record SeekMusic(GuildId GuildId, string PositionExpression, ulong? UserVoiceChannelId, bool IsModerator);
public sealed record ApplyMusicFilter(GuildId GuildId, MusicFilterPreset Preset, ulong? UserVoiceChannelId, bool IsModerator);
public sealed record RemoveQueueTrack(GuildId GuildId, int OneBasedIndex, ulong? UserVoiceChannelId, bool IsModerator);
public sealed record ClearMusicQueue(GuildId GuildId, ulong? UserVoiceChannelId, bool IsModerator);

public static class MusicUseCase
{
    public static async ValueTask<Result<MusicPlayResultDto>> Handle(
        PlayMusic command,
        IMusicPlayerService music,
        CancellationToken ct)
    {
        if (!command.UserVoiceChannelId.HasValue)
            return Result.Fail(MusicErrors.UserNotInVoiceChannel);

        var cleaned = MusicQuerySanitizer.Clean(command.Query);
        var validation = MusicQuerySanitizer.ValidateQueryOrUrl(cleaned);
        if (validation.IsFailed)
            return validation.ToResult();

        var isUrl = validation.Value;
        var hasPrefix = !isUrl && MusicQuerySanitizer.HasSearchPrefix(cleaned);

        var state = await music.GetStateAsync(command.GuildId, 1, ct);
        if (state.IsConnected
            && state.CurrentTrack is not null
            && state.VoiceChannelId.HasValue
            && state.VoiceChannelId.Value != command.UserVoiceChannelId.Value)
        {
            return Result.Fail(MusicErrors.DifferentVoiceChannel);
        }

        return await music.PlayAsync(
            command.GuildId,
            command.UserVoiceChannelId.Value,
            cleaned,
            isUrl,
            hasPrefix,
            ct);
    }

    public static async ValueTask<Result<(RadioStationPreset Station, MusicPlayResultDto PlayResult)>> Handle(
        PlayRadio command,
        IMusicPlayerService music,
        CancellationToken ct)
    {
        if (!command.UserVoiceChannelId.HasValue)
            return Result.Fail(MusicErrors.UserNotInVoiceChannel);

        var station = MusicRadioCatalog.Find(command.PresetKey) ?? MusicRadioCatalog.Presets[0];
        var state = await music.GetStateAsync(command.GuildId, 1, ct);
        if (state.IsConnected
            && state.CurrentTrack is not null
            && state.VoiceChannelId.HasValue
            && state.VoiceChannelId.Value != command.UserVoiceChannelId.Value)
        {
            return Result.Fail(MusicErrors.DifferentVoiceChannel);
        }

        var playRes = await music.PlayAsync(
            command.GuildId,
            command.UserVoiceChannelId.Value,
            station.Query,
            isDirectUrl: false,
            hasSearchPrefix: false,
            ct);

        return playRes.IsSuccess
            ? Result.Ok((station, playRes.Value))
            : Result.Fail<(RadioStationPreset, MusicPlayResultDto)>(playRes.Errors);
    }

    public static async ValueTask<Result<MusicPlayerStateDto>> Handle(
        GetMusicState query,
        IMusicPlayerService music,
        CancellationToken ct)
    {
        var state = await music.GetStateAsync(query.GuildId, query.Page, ct);
        return Result.Ok(state);
    }

    public static async ValueTask<Result<MusicTrackDto>> Handle(
        PauseMusic command,
        IMusicPlayerService music,
        CancellationToken ct)
    {
        var guard = await EnsureSameChannelOrModAsync(music, command.GuildId, command.UserVoiceChannelId, command.IsModerator, ct);
        if (guard.IsFailed)
            return Result.Fail<MusicTrackDto>(guard.Errors);

        return await music.PauseAsync(command.GuildId, ct);
    }

    public static async ValueTask<Result<MusicTrackDto>> Handle(
        ResumeMusic command,
        IMusicPlayerService music,
        CancellationToken ct)
    {
        var guard = await EnsureSameChannelOrModAsync(music, command.GuildId, command.UserVoiceChannelId, command.IsModerator, ct);
        if (guard.IsFailed)
            return Result.Fail<MusicTrackDto>(guard.Errors);

        return await music.ResumeAsync(command.GuildId, ct);
    }

    public static async ValueTask<Result<(bool IsPaused, MusicTrackDto Track)>> Handle(
        TogglePauseMusic command,
        IMusicPlayerService music,
        CancellationToken ct)
    {
        var guard = await EnsureSameChannelOrModAsync(music, command.GuildId, command.UserVoiceChannelId, command.IsModerator, ct);
        if (guard.IsFailed)
            return Result.Fail<(bool, MusicTrackDto)>(guard.Errors);

        return await music.TogglePauseAsync(command.GuildId, ct);
    }

    public static async ValueTask<Result<(MusicTrackDto Skipped, MusicTrackDto? Next)>> Handle(
        SkipMusic command,
        IMusicPlayerService music,
        CancellationToken ct)
    {
        var guard = await EnsureSameChannelOrModAsync(music, command.GuildId, command.UserVoiceChannelId, command.IsModerator, ct);
        if (guard.IsFailed)
            return Result.Fail<(MusicTrackDto, MusicTrackDto?)>(guard.Errors);

        return await music.SkipAsync(command.GuildId, Math.Clamp(command.Count, 1, 100), ct);
    }

    public static async ValueTask<Result> Handle(
        StopMusic command,
        IMusicPlayerService music,
        CancellationToken ct)
    {
        var guard = await EnsureSameChannelOrModAsync(music, command.GuildId, command.UserVoiceChannelId, command.IsModerator, ct);
        if (guard.IsFailed)
            return guard;

        return await music.StopAndDisconnectAsync(command.GuildId, ct);
    }

    public static async ValueTask<Result<int>> Handle(
        ShuffleMusic command,
        IMusicPlayerService music,
        CancellationToken ct)
    {
        var guard = await EnsureSameChannelOrModAsync(music, command.GuildId, command.UserVoiceChannelId, command.IsModerator, ct);
        if (guard.IsFailed)
            return Result.Fail<int>(guard.Errors);

        return await music.ShuffleQueueAsync(command.GuildId, ct);
    }

    public static async ValueTask<Result<MusicRepeatMode>> Handle(
        SetMusicRepeat command,
        IMusicPlayerService music,
        CancellationToken ct)
    {
        var guard = await EnsureSameChannelOrModAsync(music, command.GuildId, command.UserVoiceChannelId, command.IsModerator, ct);
        if (guard.IsFailed)
            return Result.Fail<MusicRepeatMode>(guard.Errors);

        return await music.SetRepeatModeAsync(command.GuildId, command.Mode, ct);
    }

    public static async ValueTask<Result<MusicRepeatMode>> Handle(
        CycleMusicRepeat command,
        IMusicPlayerService music,
        CancellationToken ct)
    {
        var guard = await EnsureSameChannelOrModAsync(music, command.GuildId, command.UserVoiceChannelId, command.IsModerator, ct);
        if (guard.IsFailed)
            return Result.Fail<MusicRepeatMode>(guard.Errors);

        var state = await music.GetStateAsync(command.GuildId, 1, ct);
        var nextMode = state.RepeatMode switch
        {
            MusicRepeatMode.Off => MusicRepeatMode.Track,
            MusicRepeatMode.Track => MusicRepeatMode.Queue,
            _ => MusicRepeatMode.Off
        };

        return await music.SetRepeatModeAsync(command.GuildId, nextMode, ct);
    }

    public static async ValueTask<Result<int>> Handle(
        SetMusicVolume command,
        IMusicPlayerService music,
        CancellationToken ct)
    {
        var guard = await EnsureSameChannelOrModAsync(music, command.GuildId, command.UserVoiceChannelId, command.IsModerator, ct);
        if (guard.IsFailed)
            return Result.Fail<int>(guard.Errors);

        return await music.SetVolumeAsync(command.GuildId, Math.Clamp(command.VolumePercent, 1, 150), ct);
    }

    public static async ValueTask<Result<int>> Handle(
        AdjustMusicVolume command,
        IMusicPlayerService music,
        CancellationToken ct)
    {
        var guard = await EnsureSameChannelOrModAsync(music, command.GuildId, command.UserVoiceChannelId, command.IsModerator, ct);
        if (guard.IsFailed)
            return Result.Fail<int>(guard.Errors);

        var state = await music.GetStateAsync(command.GuildId, 1, ct);
        if (!state.IsConnected)
            return Result.Fail(MusicErrors.NothingPlaying);

        var target = Math.Clamp(state.VolumePercent + command.DeltaPercent, 5, 150);
        return await music.SetVolumeAsync(command.GuildId, target, ct);
    }

    public static async ValueTask<Result<(MusicTrackDto Track, TimeSpan NewPosition)>> Handle(
        SeekMusic command,
        IMusicPlayerService music,
        CancellationToken ct)
    {
        var guard = await EnsureSameChannelOrModAsync(music, command.GuildId, command.UserVoiceChannelId, command.IsModerator, ct);
        if (guard.IsFailed)
            return Result.Fail<(MusicTrackDto, TimeSpan)>(guard.Errors);

        var parsed = MusicQuerySanitizer.ParseSeekExpression(command.PositionExpression);
        if (parsed.IsFailed)
            return Result.Fail<(MusicTrackDto, TimeSpan)>(parsed.Errors);

        return await music.SeekAsync(command.GuildId, parsed.Value.Value, parsed.Value.IsRelative, ct);
    }

    public static async ValueTask<Result<MusicFilterPreset>> Handle(
        ApplyMusicFilter command,
        IMusicPlayerService music,
        CancellationToken ct)
    {
        var guard = await EnsureSameChannelOrModAsync(music, command.GuildId, command.UserVoiceChannelId, command.IsModerator, ct);
        if (guard.IsFailed)
            return Result.Fail<MusicFilterPreset>(guard.Errors);

        return await music.ApplyFilterAsync(command.GuildId, command.Preset, ct);
    }

    public static async ValueTask<Result<MusicTrackDto>> Handle(
        RemoveQueueTrack command,
        IMusicPlayerService music,
        CancellationToken ct)
    {
        var guard = await EnsureSameChannelOrModAsync(music, command.GuildId, command.UserVoiceChannelId, command.IsModerator, ct);
        if (guard.IsFailed)
            return Result.Fail<MusicTrackDto>(guard.Errors);

        return await music.RemoveFromQueueAsync(command.GuildId, command.OneBasedIndex, ct);
    }

    public static async ValueTask<Result<int>> Handle(
        ClearMusicQueue command,
        IMusicPlayerService music,
        CancellationToken ct)
    {
        var guard = await EnsureSameChannelOrModAsync(music, command.GuildId, command.UserVoiceChannelId, command.IsModerator, ct);
        if (guard.IsFailed)
            return Result.Fail<int>(guard.Errors);

        return await music.ClearQueueAsync(command.GuildId, ct);
    }

    private static async ValueTask<Result> EnsureSameChannelOrModAsync(
        IMusicPlayerService music,
        GuildId guildId,
        ulong? userVoiceChannelId,
        bool isModerator,
        CancellationToken ct)
    {
        if (isModerator)
            return Result.Ok();

        var state = await music.GetStateAsync(guildId, 1, ct);
        if (!state.IsConnected || !state.VoiceChannelId.HasValue)
            return Result.Ok();

        if (!userVoiceChannelId.HasValue || userVoiceChannelId.Value != state.VoiceChannelId.Value)
            return Result.Fail(MusicErrors.DifferentVoiceChannel);

        return Result.Ok();
    }
}

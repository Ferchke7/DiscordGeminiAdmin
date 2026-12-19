using DiscordGeminiAdmin.SharedKernel;
using FluentResults;

namespace DiscordGeminiAdmin.Application.Dependencies.Audio;

public enum MusicRepeatMode
{
    Off,
    Track,
    Queue
}

public enum MusicFilterPreset
{
    Off,
    BassBoost,
    Nightcore,
    Vaporwave,
    EightD,
    LoFi,
    Karaoke,
    Tremolo
}

public sealed record MusicTrackDto(
    string Title,
    string Author,
    TimeSpan Duration,
    Uri? Uri,
    Uri? ArtworkUri,
    string? SourceName,
    bool IsLiveStream);

public sealed record MusicPlayResultDto(
    bool IsPlaylist,
    string? PlaylistName,
    int TracksAdded,
    MusicTrackDto PrimaryTrack,
    bool StartedImmediately,
    int QueuePosition,
    TimeSpan TotalDuration);

public sealed record MusicPlayerStateDto(
    bool IsConnected,
    bool IsPaused,
    ulong? VoiceChannelId,
    int VolumePercent,
    MusicRepeatMode RepeatMode,
    MusicFilterPreset ActiveFilter,
    TimeSpan Position,
    MusicTrackDto? CurrentTrack,
    int TotalQueueCount,
    IReadOnlyList<MusicTrackDto> QueuePage,
    int CurrentPage,
    int TotalPages);

public sealed record RadioStationPreset(
    string Key,
    string DisplayName,
    string Description,
    string Query);

public static class MusicRadioCatalog
{
    public static readonly IReadOnlyList<RadioStationPreset> Presets =
    [
        new("lofi", "☕ Lo-Fi Hip Hop Beats", "Спокойные биты для работы, учёбы и ночного кодинга", "lofi hip hop radio beats to relax study to"),
        new("coding", "💻 Deep Focus & Coding", "Электроника и эмбиент для глубокой концентрации", "programming music deep focus electronic mix"),
        new("synthwave", "🌆 Synthwave & Retrowave", "Неоновый ретровейв и киберпанк-саундтреки 80-х", "synthwave retrowave chillsynth mix"),
        new("phonk", "🔥 Phonk & Drift Mix", "Энергичный фонк для игр и тренировок", "chill phonk atmospheric phonk mix"),
        new("jazz", "🎷 Smooth Coffee Jazz", "Уютный джаз и босса-нова", "relaxing jazz coffee shop radio instrumental"),
        new("rock", "🎸 Rock & Alternative Classics", "Классика рока и альтернативы", "classic rock hits playlist best rock songs"),
        new("chill", "🌊 Chillout & Lounge", "Лёгкий чиллаут и даунтемпо для голосовых комнат", "chillout lounge relaxing music mix"),
        new("classical", "🎻 Classical Masterpieces", "Шедевры классической и неоклассической музыки", "classical music for studying and brain power")
    ];

    public static RadioStationPreset? Find(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return Presets[0];

        var normalized = key.Trim().ToLowerInvariant();
        return Presets.FirstOrDefault(p =>
                   p.Key.Equals(normalized, StringComparison.OrdinalIgnoreCase)
                   || p.DisplayName.Contains(normalized, StringComparison.OrdinalIgnoreCase))
               ?? (normalized switch
               {
                   "лофи" or "лоуфай" or "lo-fi" => Presets[0],
                   "код" or "кодинг" or "focus" => Presets[1],
                   "синт" or "синтвейв" or "ретро" => Presets[2],
                   "фонк" => Presets[3],
                   "джаз" => Presets[4],
                   "рок" => Presets[5],
                   "чилл" or "чил" => Presets[6],
                   "классика" => Presets[7],
                   _ => null
               });
    }
}

public interface IMusicPlayerService
{
    Task<Result<MusicPlayResultDto>> PlayAsync(
        GuildId guildId,
        ulong voiceChannelId,
        string sanitizedQuery,
        bool isDirectUrl,
        bool hasSearchPrefix,
        CancellationToken ct);

    Task<MusicPlayerStateDto> GetStateAsync(GuildId guildId, int page = 1, CancellationToken ct = default);
    Task<Result<MusicTrackDto>> PauseAsync(GuildId guildId, CancellationToken ct);
    Task<Result<MusicTrackDto>> ResumeAsync(GuildId guildId, CancellationToken ct);
    Task<Result<(bool IsPaused, MusicTrackDto Track)>> TogglePauseAsync(GuildId guildId, CancellationToken ct);
    Task<Result<(MusicTrackDto Skipped, MusicTrackDto? Next)>> SkipAsync(GuildId guildId, int count, CancellationToken ct);
    Task<Result> StopAndDisconnectAsync(GuildId guildId, CancellationToken ct);
    Task<Result<int>> ShuffleQueueAsync(GuildId guildId, CancellationToken ct);
    Task<Result<MusicRepeatMode>> SetRepeatModeAsync(GuildId guildId, MusicRepeatMode mode, CancellationToken ct);
    Task<Result<int>> SetVolumeAsync(GuildId guildId, int volumePercent, CancellationToken ct);
    Task<Result<(MusicTrackDto Track, TimeSpan NewPosition)>> SeekAsync(GuildId guildId, TimeSpan targetPosition, bool isRelative, CancellationToken ct);
    Task<Result<MusicFilterPreset>> ApplyFilterAsync(GuildId guildId, MusicFilterPreset preset, CancellationToken ct);
    Task<Result<MusicTrackDto>> RemoveFromQueueAsync(GuildId guildId, int oneBasedIndex, CancellationToken ct);
    Task<Result<int>> ClearQueueAsync(GuildId guildId, CancellationToken ct);
}

using System.Globalization;
using System.Net;
using DiscordGeminiAdmin.Application.Dependencies.Audio;
using DiscordGeminiAdmin.Domain.Music;
using FluentResults;

namespace DiscordGeminiAdmin.Application.UseCases.Music;

public static class MusicQuerySanitizer
{
    private static readonly string[] AllowedSearchPrefixes =
    [
        "ytsearch:", "ytmsearch:", "scsearch:", "spsearch:", "ymsearch:", "dzsearch:", "bcsearch:"
    ];

    private static readonly string[] AllowedHostSuffixes =
    [
        "youtube.com",
        "youtu.be",
        "soundcloud.com",
        "music.yandex.ru",
        "music.yandex.com",
        "music.yandex.by",
        "music.yandex.kz",
        "bandcamp.com",
        "twitch.tv",
        "vimeo.com",
        "open.spotify.com",
        "spotify.com",
        "deezer.com"
    ];

    public static string Clean(string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
            return string.Empty;

        var trimmed = query.Trim();
        if (trimmed.StartsWith("query:", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed["query:".Length..].Trim();

        if (trimmed.Length >= 2
            && ((trimmed.StartsWith('<') && trimmed.EndsWith('>'))
                || (trimmed.StartsWith('"') && trimmed.EndsWith('"'))
                || (trimmed.StartsWith('\'') && trimmed.EndsWith('\''))))
        {
            trimmed = trimmed[1..^1].Trim();
        }

        return trimmed;
    }

    public static bool HasSearchPrefix(string query) =>
        AllowedSearchPrefixes.Any(p => query.StartsWith(p, StringComparison.OrdinalIgnoreCase));

    public static bool LooksLikeUrl(string query) =>
        query.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
        || query.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
        || query.Contains("://", StringComparison.Ordinal);

    /// <summary>Проверяет безопасность URL (защита от SSRF на локальную сеть и метаданные облака).</summary>
    public static Result<bool> ValidateQueryOrUrl(string cleanedQuery)
    {
        if (string.IsNullOrWhiteSpace(cleanedQuery))
            return Result.Fail(MusicErrors.EmptyQuery);

        if (!LooksLikeUrl(cleanedQuery))
            return Result.Ok(false);

        if (!Uri.TryCreate(cleanedQuery, UriKind.Absolute, out var uri))
            return Result.Fail(MusicErrors.UnsafeOrUnsupportedUrl);

        if (uri.Scheme is not ("https" or "http"))
            return Result.Fail(MusicErrors.UnsafeOrUnsupportedUrl);

        var host = uri.Host.ToLowerInvariant().TrimEnd('.');
        if (string.IsNullOrWhiteSpace(host)
            || host is "localhost"
            || IPAddress.TryParse(host, out _))
        {
            return Result.Fail(MusicErrors.UnsafeOrUnsupportedUrl);
        }

        var allowed = AllowedHostSuffixes.Any(suffix =>
            host.Equals(suffix, StringComparison.OrdinalIgnoreCase)
            || host.EndsWith("." + suffix, StringComparison.OrdinalIgnoreCase));

        return allowed
            ? Result.Ok(true)
            : Result.Fail(MusicErrors.UnsafeOrUnsupportedUrl);
    }

    public static MusicRepeatMode ParseRepeatMode(string? mode) =>
        mode?.Trim().ToLowerInvariant() switch
        {
            "track" or "трек" or "song" or "1" or "one" => MusicRepeatMode.Track,
            "queue" or "очередь" or "all" or "все" or "всё" => MusicRepeatMode.Queue,
            _ => MusicRepeatMode.Off
        };

    public static MusicFilterPreset ParseFilterPreset(string? preset) =>
        preset?.Trim().ToLowerInvariant() switch
        {
            "bass" or "bassboost" or "бас" or "басс" => MusicFilterPreset.BassBoost,
            "nightcore" or "найткор" => MusicFilterPreset.Nightcore,
            "vaporwave" or "slowed" or "вейпорвейв" => MusicFilterPreset.Vaporwave,
            "8d" or "eightd" or "rotation" => MusicFilterPreset.EightD,
            "lofi" or "lo-fi" or "лофи" => MusicFilterPreset.LoFi,
            "karaoke" or "караоке" => MusicFilterPreset.Karaoke,
            "tremolo" or "тремоло" => MusicFilterPreset.Tremolo,
            _ => MusicFilterPreset.Off
        };

    public static string FormatFilterName(MusicFilterPreset preset) =>
        preset switch
        {
            MusicFilterPreset.BassBoost => "🔊 Bass Boost",
            MusicFilterPreset.Nightcore => "⚡ Nightcore",
            MusicFilterPreset.Vaporwave => "🌊 Vaporwave / Slowed",
            MusicFilterPreset.EightD => "🎧 8D Surround",
            MusicFilterPreset.LoFi => "☕ Lo-Fi Warm",
            MusicFilterPreset.Karaoke => "🎤 Karaoke",
            MusicFilterPreset.Tremolo => "〰️ Tremolo",
            _ => "Выкл"
        };

    /// <summary>Парсит позицию перемотки: `90`, `1:30`, `01:02:03`, `+30`, `-15`.</summary>
    public static Result<(TimeSpan Value, bool IsRelative)> ParseSeekExpression(string? expr)
    {
        if (string.IsNullOrWhiteSpace(expr))
            return Result.Fail(MusicErrors.InvalidSeekPosition);

        var raw = expr.Trim();
        var isRelative = raw.StartsWith('+') || raw.StartsWith('-');
        var sign = raw.StartsWith('-') ? -1 : 1;
        var body = isRelative ? raw[1..].Trim() : raw;

        if (body.EndsWith('s') || body.EndsWith('с'))
            body = body[..^1].Trim();

        if (double.TryParse(body, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds))
        {
            if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0 || seconds > 604_800)
                return Result.Fail(MusicErrors.InvalidSeekPosition);

            return Result.Ok((TimeSpan.FromSeconds(seconds * sign), isRelative));
        }

        var parts = body.Split(':');
        if (parts.Length is 2 or 3 && parts.All(p => int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out _)))
        {
            var nums = parts.Select(int.Parse).ToArray();
            if (nums.Any(n => n < 0 || n > 10_000))
                return Result.Fail(MusicErrors.InvalidSeekPosition);

            var ts = parts.Length == 2
                ? new TimeSpan(0, nums[0], nums[1])
                : new TimeSpan(nums[0], nums[1], nums[2]);

            return Result.Ok((sign < 0 ? -ts : ts, isRelative));
        }

        return Result.Fail(MusicErrors.InvalidSeekPosition);
    }
}

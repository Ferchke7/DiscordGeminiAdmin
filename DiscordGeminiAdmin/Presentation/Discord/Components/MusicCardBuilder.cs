using System.Text;
using DiscordGeminiAdmin.Application.Dependencies.Audio;
using DiscordGeminiAdmin.Application.UseCases.Music;
using NetCord;
using NetCord.Rest;

namespace DiscordGeminiAdmin.Presentation.Discord.Components;

internal static class MusicCardBuilder
{
    public static readonly IMessageComponentProperties[] PlayerControlRows =
    [
        new ActionRowProperties([
            new ButtonProperties("music-toggle", "⏯️", ButtonStyle.Primary),
            new ButtonProperties("music-skip", "⏭️", ButtonStyle.Secondary),
            new ButtonProperties("music-shuffle", "🔀", ButtonStyle.Secondary),
            new ButtonProperties("music-repeat", "🔁", ButtonStyle.Secondary),
            new ButtonProperties("music-stop", "⏹️", ButtonStyle.Danger)
        ]),
        new ActionRowProperties([
            new ButtonProperties("music-voldown", "🔉 -15%", ButtonStyle.Secondary),
            new ButtonProperties("music-volup", "🔊 +15%", ButtonStyle.Secondary),
            new ButtonProperties("music-bass", "🎛️ Bass", ButtonStyle.Secondary),
            new ButtonProperties("music-queue", "📜 Очередь", ButtonStyle.Secondary)
        ])
    ];

    public static InteractionMessageProperties BuildPlayResultCard(MusicPlayResultDto res, string requestedBy, string? stationTitle = null)
    {
        var track = res.PrimaryTrack;
        var trackTitleLink = track.Uri is not null
            ? $"**[{EmbedTheme.Truncate(track.Title, 140)}]({track.Uri})**"
            : $"**`{EmbedTheme.Truncate(track.Title, 140)}`**";

        if (res.IsPlaylist)
        {
            var statusLine = res.StartedImmediately
                ? $"▶️ **Сейчас играет:** `{EmbedTheme.Truncate(track.Title, 100)}` ({track.Author})"
                : $"📝 **Добавлено в очередь** (начиная с позиции `#{res.QueuePosition}`)";

            var embed = new EmbedProperties
            {
                Title = stationTitle is not null
                    ? $"📻 Радиоволна запущена: {stationTitle}"
                    : $"🎶 Добавлен плейлист: {EmbedTheme.Truncate(res.PlaylistName ?? "Плейлист", 120)}",
                Description = $"Загружено треков: **`{res.TracksAdded}`**\nОбщая длительность: **`{FormatDuration(res.TotalDuration, false)}`**\n\n{statusLine}",
                Color = new Color(EmbedTheme.Purple),
                Thumbnail = track.ArtworkUri is not null ? new EmbedThumbnailProperties(track.ArtworkUri.ToString()) : null,
                Footer = new EmbedFooterProperties { Text = $"Запросил: @{requestedBy} • Lavalink v4.3 (DAVE E2EE)" }
            };

            return new InteractionMessageProperties
            {
                Embeds = [embed],
                Components = PlayerControlRows,
                AllowedMentions = AllowedMentionsProperties.None
            };
        }

        if (res.StartedImmediately)
        {
            var embed = new EmbedProperties
            {
                Title = stationTitle is not null ? $"📻 {stationTitle}" : "▶️ Сейчас играет",
                Description = $"{trackTitleLink}\n\n👤 **Автор:** `{EmbedTheme.Truncate(track.Author, 80)}`\n⏱️ **Длительность:** `{FormatDuration(track.Duration, track.IsLiveStream)}`",
                Color = new Color(EmbedTheme.Success),
                Thumbnail = track.ArtworkUri is not null ? new EmbedThumbnailProperties(track.ArtworkUri.ToString()) : null,
                Footer = new EmbedFooterProperties { Text = $"Запросил: @{requestedBy} • Lavalink v4.3 (DAVE E2EE)" }
            };

            return new InteractionMessageProperties
            {
                Embeds = [embed],
                Components = PlayerControlRows,
                AllowedMentions = AllowedMentionsProperties.None
            };
        }

        var queuedEmbed = new EmbedProperties
        {
            Title = "📝 Трек добавлен в очередь",
            Description = $"{trackTitleLink}\n\n👤 **Автор:** `{EmbedTheme.Truncate(track.Author, 80)}`\n⏱️ **Длительность:** `{FormatDuration(track.Duration, track.IsLiveStream)}`\n🔢 **Позиция в очереди:** `#{res.QueuePosition}`",
            Color = new Color(EmbedTheme.Primary),
            Thumbnail = track.ArtworkUri is not null ? new EmbedThumbnailProperties(track.ArtworkUri.ToString()) : null,
            Footer = new EmbedFooterProperties { Text = $"Запросил: @{requestedBy}" }
        };

        return new InteractionMessageProperties
        {
            Embeds = [queuedEmbed],
            AllowedMentions = AllowedMentionsProperties.None
        };
    }

    public static InteractionMessageProperties BuildNowPlayingCard(MusicPlayerStateDto state)
    {
        var track = state.CurrentTrack!;
        var bar = track.IsLiveStream ? "🔴 `ПРЯМОЙ ЭФИР`" : BuildProgressBar(state.Position, track.Duration);
        var statusIcon = state.IsPaused ? "⏸️" : "▶️";
        var repeatStr = FormatRepeatMode(state.RepeatMode);
        var filterStr = MusicQuerySanitizer.FormatFilterName(state.ActiveFilter);
        var titleLink = track.Uri is not null ? $"**[{EmbedTheme.Truncate(track.Title, 140)}]({track.Uri})**" : $"**`{track.Title}`**";

        var timeline = track.IsLiveStream
            ? bar
            : $"`{FormatDuration(state.Position, false)}` {bar} `{FormatDuration(track.Duration, false)}`";

        var embed = new EmbedProperties
        {
            Title = $"{statusIcon} Сейчас играет",
            Description = $"""
                {titleLink}
                👤 Автор: `{EmbedTheme.Truncate(track.Author, 80)}`

                {timeline}

                🔊 **Громкость:** `{state.VolumePercent}%` • 🔁 **Повтор:** `{repeatStr}`
                🎛️ **Фильтр:** `{filterStr}` • 📜 **В очереди:** `{state.TotalQueueCount}`
                """,
            Color = new Color(EmbedTheme.Primary),
            Thumbnail = track.ArtworkUri is not null ? new EmbedThumbnailProperties(track.ArtworkUri.ToString()) : null,
            Footer = new EmbedFooterProperties { Text = "Code-Guru Music Player • Lavalink v4.3" }
        };

        return new InteractionMessageProperties
        {
            Embeds = [embed],
            Components = PlayerControlRows,
            AllowedMentions = AllowedMentionsProperties.None
        };
    }

    public static InteractionMessageProperties BuildQueueCard(MusicPlayerStateDto state, bool ephemeral = false)
    {
        var sb = new StringBuilder();
        if (state.CurrentTrack is { } current)
        {
            var link = current.Uri is not null ? $"[{EmbedTheme.Truncate(current.Title, 90)}]({current.Uri})" : EmbedTheme.Truncate(current.Title, 90);
            sb.AppendLine("**Сейчас играет:**");
            sb.AppendLine($"🎶 **{link}** ({EmbedTheme.Truncate(current.Author, 50)}) — `{FormatDuration(current.Duration, current.IsLiveStream)}`");
            sb.AppendLine();
        }

        sb.AppendLine($"**Далее в очереди (`{state.TotalQueueCount}` треков):**");
        if (state.QueuePage.Count == 0)
        {
            sb.AppendLine("_Очередь пуста. Добавьте треки через `/play` или включите радио `/radio`._");
        }
        else
        {
            var offset = (state.CurrentPage - 1) * 10;
            for (var i = 0; i < state.QueuePage.Count; i++)
            {
                var t = state.QueuePage[i];
                sb.AppendLine($"`{offset + i + 1}.` **{EmbedTheme.Truncate(t.Title, 75)}** — `{FormatDuration(t.Duration, t.IsLiveStream)}`");
            }
        }

        var embed = new EmbedProperties
        {
            Title = $"📜 Музыкальная очередь (Стр. {state.CurrentPage}/{state.TotalPages})",
            Description = EmbedTheme.Truncate(sb.ToString(), 3900),
            Color = new Color(EmbedTheme.Primary),
            Footer = new EmbedFooterProperties
            {
                Text = $"Громкость: {state.VolumePercent}% • Повтор: {FormatRepeatMode(state.RepeatMode)} • Фильтр: {MusicQuerySanitizer.FormatFilterName(state.ActiveFilter)}"
            }
        };

        return new InteractionMessageProperties
        {
            Embeds = [embed],
            Components = ephemeral ? null : PlayerControlRows,
            AllowedMentions = AllowedMentionsProperties.None,
            Flags = ephemeral ? MessageFlags.Ephemeral : default
        };
    }

    public static string FormatRepeatMode(MusicRepeatMode mode) =>
        mode switch
        {
            MusicRepeatMode.Track => "🔂 Трек",
            MusicRepeatMode.Queue => "🔁 Очередь",
            _ => "Выкл"
        };

    public static string FormatDuration(TimeSpan time, bool isLive)
    {
        if (isLive)
            return "LIVE";
        return time.TotalHours >= 1 ? time.ToString(@"hh\:mm\:ss") : time.ToString(@"mm\:ss");
    }

    private static string BuildProgressBar(TimeSpan current, TimeSpan total, int length = 12)
    {
        if (total <= TimeSpan.Zero)
            return "🔘" + new string('▬', length);

        var progress = Math.Clamp(current.TotalSeconds / total.TotalSeconds, 0.0, 1.0);
        var point = (int)Math.Round(progress * length);
        var sb = new StringBuilder();
        for (var i = 0; i <= length; i++)
            sb.Append(i == point ? "🔘" : "▬");
        return sb.ToString();
    }
}

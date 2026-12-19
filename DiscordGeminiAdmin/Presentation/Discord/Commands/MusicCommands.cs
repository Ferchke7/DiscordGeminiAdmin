using DiscordGeminiAdmin.Application.Dependencies.Audio;
using DiscordGeminiAdmin.Application.UseCases.Music;
using DiscordGeminiAdmin.Presentation.Discord.Components;
using DiscordGeminiAdmin.SharedKernel;
using FluentResults;
using NetCord;
using NetCord.Rest;
using NetCord.Services.ApplicationCommands;
using Wolverine;

namespace DiscordGeminiAdmin.Presentation.Discord.Commands;

/// <summary>
/// Музыкальный плеер на базе Lavalink v4.3 (с поддержкой протокола Discord DAVE E2EE, аудио-фильтров и радиоволн).
/// Открыт для всех участников голосовых каналов сервера.
/// </summary>
public sealed class MusicCommands(IMessageBus bus) : ApplicationCommandModule<ApplicationCommandContext>
{
    private async ValueTask<(GuildId? GuildId, ulong? VoiceChannelId, bool IsMod)> DeferAndResolveAsync(bool ephemeral = false)
    {
        if (Context.Guild is null)
        {
            await RespondAsync(InteractionCallback.Message(EmbedTheme.ErrorCard("Музыкальные команды работают только на сервере.")));
            return (null, null, false);
        }

        await RespondAsync(InteractionCallback.DeferredMessage(ephemeral ? MessageFlags.Ephemeral : default));

        var isMod = await ModeratorGuard.IsModeratorAsync(Context.User, Context.Guild, Context.Guild.Id, Context.Client.Rest);
        var voiceChannelId = ModeratorGuard.TryGetUserVoiceChannelId(Context.Guild, Context.User.Id);
        return (GuildId.From(Context.Guild.Id), voiceChannelId, isMod);
    }

    [SlashCommand("play", "Включить музыку: трек или плейлист (YouTube, SoundCloud, Яндекс.Музыка, поиск)")]
    public async Task PlayAsync(
        [SlashCommandParameter(Name = "query", Description = "Название песни, исполнитель или ссылка на трек/плейлист")] string query)
    {
        var (guildId, vcId, _) = await DeferAndResolveAsync();
        if (guildId is null) return;

        var result = await bus.InvokeAsync<Result<MusicPlayResultDto>>(new PlayMusic(guildId.Value, vcId, query));
        if (result.IsFailed)
        {
            await FollowupAsync(EmbedTheme.ErrorCard(result, "Не удалось включить музыку", ephemeral: false));
            return;
        }

        await FollowupAsync(MusicCardBuilder.BuildPlayResultCard(result.Value, Context.User.Username));
    }

    [SlashCommand("radio", "Включить готовую музыкальную радиоволну (lofi, coding, synthwave, phonk, jazz, rock)")]
    public async Task RadioAsync(
        [SlashCommandParameter(Name = "station", Description = "Станция: lofi, coding, synthwave, phonk, jazz, rock, chill, classical")] string station = "lofi")
    {
        var (guildId, vcId, _) = await DeferAndResolveAsync();
        if (guildId is null) return;

        var result = await bus.InvokeAsync<Result<(RadioStationPreset Station, MusicPlayResultDto PlayResult)>>(
            new PlayRadio(guildId.Value, vcId, station));

        if (result.IsFailed)
        {
            await FollowupAsync(EmbedTheme.ErrorCard(result, "Не удалось запустить радиоволну", ephemeral: false));
            return;
        }

        await FollowupAsync(MusicCardBuilder.BuildPlayResultCard(
            result.Value.PlayResult,
            Context.User.Username,
            result.Value.Station.DisplayName));
    }

    [SlashCommand("now", "Показать текущий играющий трек, прогресс, громкость и кнопки управления")]
    public async Task NowPlayingAsync()
    {
        var (guildId, _, _) = await DeferAndResolveAsync();
        if (guildId is null) return;

        var stateRes = await bus.InvokeAsync<Result<MusicPlayerStateDto>>(new GetMusicState(guildId.Value));
        if (stateRes.IsFailed || stateRes.Value.CurrentTrack is null)
        {
            await FollowupAsync(EmbedTheme.Card("🎵 Сейчас ничего не играет", "Включите трек через `/play` или радиоволну через `/radio`.", EmbedTheme.Secondary));
            return;
        }

        await FollowupAsync(MusicCardBuilder.BuildNowPlayingCard(stateRes.Value));
    }

    [SlashCommand("queue", "Показать список треков в очереди воспроизведения")]
    public async Task ShowQueueAsync(
        [SlashCommandParameter(Name = "page", Description = "Номер страницы очереди (по умолчанию: 1)")] int page = 1)
    {
        var (guildId, _, _) = await DeferAndResolveAsync();
        if (guildId is null) return;

        var stateRes = await bus.InvokeAsync<Result<MusicPlayerStateDto>>(new GetMusicState(guildId.Value, page));
        if (stateRes.IsFailed || (stateRes.Value.CurrentTrack is null && stateRes.Value.TotalQueueCount == 0))
        {
            await FollowupAsync(EmbedTheme.Card("📜 Очередь пуста", "Добавьте музыку с помощью `/play` или `/radio`.", EmbedTheme.Secondary));
            return;
        }

        await FollowupAsync(MusicCardBuilder.BuildQueueCard(stateRes.Value));
    }

    [SlashCommand("pause", "Поставить текущий трек на паузу")]
    public async Task PauseAsync()
    {
        var (guildId, vcId, isMod) = await DeferAndResolveAsync();
        if (guildId is null) return;

        var result = await bus.InvokeAsync<Result<MusicTrackDto>>(new PauseMusic(guildId.Value, vcId, isMod));
        await FollowupAsync(result.IsSuccess
            ? EmbedTheme.Card("⏸️ Пауза", $"Воспроизведение приостановлено: **`{result.Value.Title}`**", EmbedTheme.Warning)
            : EmbedTheme.ErrorCard(result, "Пауза", ephemeral: false));
    }

    [SlashCommand("resume", "Возобновить воспроизведение музыки")]
    public async Task ResumeAsync()
    {
        var (guildId, vcId, isMod) = await DeferAndResolveAsync();
        if (guildId is null) return;

        var result = await bus.InvokeAsync<Result<MusicTrackDto>>(new ResumeMusic(guildId.Value, vcId, isMod));
        await FollowupAsync(result.IsSuccess
            ? EmbedTheme.SuccessCard("▶️ Возобновлено", $"Продолжаем слушать: **`{result.Value.Title}`**")
            : EmbedTheme.ErrorCard(result, "Возобновление", ephemeral: false));
    }

    [SlashCommand("skip", "Пропустить один или несколько треков в очереди")]
    public async Task SkipAsync(
        [SlashCommandParameter(Name = "count", Description = "Сколько треков пропустить (по умолчанию: 1)")] int count = 1)
    {
        var (guildId, vcId, isMod) = await DeferAndResolveAsync();
        if (guildId is null) return;

        var clamped = Math.Clamp(count, 1, 100);
        var result = await bus.InvokeAsync<Result<(MusicTrackDto Skipped, MusicTrackDto? Next)>>(
            new SkipMusic(guildId.Value, clamped, vcId, isMod));

        if (result.IsFailed)
        {
            await FollowupAsync(EmbedTheme.ErrorCard(result, "Пропуск трека", ephemeral: false));
            return;
        }

        var desc = clamped == 1
            ? $"Пропущен трек: **`{result.Value.Skipped.Title}`**"
            : $"Пропущено треков: **`{clamped}`**";

        desc += result.Value.Next is { } next
            ? $"\n\n▶️ **Сейчас играет:** `{next.Title}` ({next.Author})"
            : "\n\n_Очередь воспроизведения завершена._";

        await FollowupAsync(EmbedTheme.SuccessCard("⏭️ Трек пропущен", desc));
    }

    [SlashCommand("stop", "Остановить воспроизведение, очистить очередь и отключить бота")]
    public async Task StopAsync()
    {
        var (guildId, vcId, isMod) = await DeferAndResolveAsync();
        if (guildId is null) return;

        var result = await bus.InvokeAsync<Result>(new StopMusic(guildId.Value, vcId, isMod));
        await FollowupAsync(result.IsSuccess
            ? EmbedTheme.Card("⏹️ Воспроизведение остановлено", "Очередь очищена, бот покинул голосовой канал.", EmbedTheme.Warning)
            : EmbedTheme.ErrorCard(result, "Остановка плеера", ephemeral: false));
    }

    [SlashCommand("shuffle", "Перемешать треки в очереди в случайном порядке")]
    public async Task ShuffleAsync()
    {
        var (guildId, vcId, isMod) = await DeferAndResolveAsync();
        if (guildId is null) return;

        var result = await bus.InvokeAsync<Result<int>>(new ShuffleMusic(guildId.Value, vcId, isMod));
        await FollowupAsync(result.IsSuccess
            ? EmbedTheme.SuccessCard("🔀 Очередь перемешана", $"Перемешано треков: **`{result.Value}`**")
            : EmbedTheme.ErrorCard(result, "Перемешивание очереди", ephemeral: false));
    }

    [SlashCommand("repeat", "Режим зацикливания воспроизведения (off, track, queue)")]
    public async Task RepeatAsync(
        [SlashCommandParameter(Name = "mode", Description = "Режим повтора: off, track (трек), queue (очередь)")] string mode)
    {
        var (guildId, vcId, isMod) = await DeferAndResolveAsync();
        if (guildId is null) return;

        var target = MusicQuerySanitizer.ParseRepeatMode(mode);
        var result = await bus.InvokeAsync<Result<MusicRepeatMode>>(new SetMusicRepeat(guildId.Value, target, vcId, isMod));
        await FollowupAsync(result.IsSuccess
            ? EmbedTheme.SuccessCard("🔁 Режим повтора изменён", $"Текущий режим: **`{MusicCardBuilder.FormatRepeatMode(result.Value)}`**")
            : EmbedTheme.ErrorCard(result, "Режим повтора", ephemeral: false));
    }

    [SlashCommand("volume", "Установить громкость музыки (от 1 до 150%)")]
    public async Task VolumeAsync(
        [SlashCommandParameter(Name = "level", Description = "Уровень громкости от 1 до 150")] int level)
    {
        var (guildId, vcId, isMod) = await DeferAndResolveAsync();
        if (guildId is null) return;

        var result = await bus.InvokeAsync<Result<int>>(new SetMusicVolume(guildId.Value, level, vcId, isMod));
        await FollowupAsync(result.IsSuccess
            ? EmbedTheme.SuccessCard("🔊 Громкость изменена", $"Установлена громкость: **`{result.Value}%`**")
            : EmbedTheme.ErrorCard(result, "Громкость", ephemeral: false));
    }

    [SlashCommand("seek", "Перемотать трек на нужную позицию (например 1:30, +30, -15)")]
    public async Task SeekAsync(
        [SlashCommandParameter(Name = "position", Description = "Время: 1:30, 90 (абсолютно) или +30 / -15 (относительно)")] string position)
    {
        var (guildId, vcId, isMod) = await DeferAndResolveAsync();
        if (guildId is null) return;

        var result = await bus.InvokeAsync<Result<(MusicTrackDto Track, TimeSpan NewPosition)>>(
            new SeekMusic(guildId.Value, position, vcId, isMod));

        await FollowupAsync(result.IsSuccess
            ? EmbedTheme.SuccessCard(
                "⏩ Перемотка выполнена",
                $"**`{result.Value.Track.Title}`** → позиция `{MusicCardBuilder.FormatDuration(result.Value.NewPosition, false)}`")
            : EmbedTheme.ErrorCard(result, "Ошибка перемотки", ephemeral: false));
    }

    [SlashCommand("filter", "Включить аудио-эффект эквалайзера (bassboost, nightcore, vaporwave, 8d, lofi, off)")]
    public async Task FilterAsync(
        [SlashCommandParameter(Name = "preset", Description = "Пресет: off, bassboost, nightcore, vaporwave, 8d, lofi, karaoke, tremolo")] string preset)
    {
        var (guildId, vcId, isMod) = await DeferAndResolveAsync();
        if (guildId is null) return;

        var parsed = MusicQuerySanitizer.ParseFilterPreset(preset);
        var result = await bus.InvokeAsync<Result<MusicFilterPreset>>(new ApplyMusicFilter(guildId.Value, parsed, vcId, isMod));
        await FollowupAsync(result.IsSuccess
            ? EmbedTheme.SuccessCard("🎛️ Аудио-фильтр применён", $"Активный эффект: **`{MusicQuerySanitizer.FormatFilterName(result.Value)}`**")
            : EmbedTheme.ErrorCard(result, "Ошибка применения фильтра", ephemeral: false));
    }

    [SlashCommand("remove", "Удалить конкретный трек из очереди по его номеру")]
    public async Task RemoveAsync(
        [SlashCommandParameter(Name = "index", Description = "Номер трека в списке /queue (начиная с 1)")] int index)
    {
        var (guildId, vcId, isMod) = await DeferAndResolveAsync();
        if (guildId is null) return;

        var result = await bus.InvokeAsync<Result<MusicTrackDto>>(new RemoveQueueTrack(guildId.Value, index, vcId, isMod));
        await FollowupAsync(result.IsSuccess
            ? EmbedTheme.SuccessCard("🗑️ Удалено из очереди", $"Удалён трек `#{index}`: **`{result.Value.Title}`**")
            : EmbedTheme.ErrorCard(result, "Удаление трека", ephemeral: false));
    }

    [SlashCommand("clear-queue", "Очистить очередь будущих треков, не прерывая текущую песню")]
    public async Task ClearQueueAsync()
    {
        var (guildId, vcId, isMod) = await DeferAndResolveAsync();
        if (guildId is null) return;

        var result = await bus.InvokeAsync<Result<int>>(new ClearMusicQueue(guildId.Value, vcId, isMod));
        await FollowupAsync(result.IsSuccess
            ? EmbedTheme.SuccessCard("🧹 Очередь очищена", $"Удалено треков из очереди: **`{result.Value}`**")
            : EmbedTheme.ErrorCard(result, "Очистка очереди", ephemeral: false));
    }
}

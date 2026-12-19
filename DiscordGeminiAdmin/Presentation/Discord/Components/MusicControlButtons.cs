using DiscordGeminiAdmin.Application.Dependencies.Audio;
using DiscordGeminiAdmin.Application.UseCases.Music;
using DiscordGeminiAdmin.SharedKernel;
using FluentResults;
using NetCord;
using NetCord.Rest;
using NetCord.Services.ComponentInteractions;
using Wolverine;

namespace DiscordGeminiAdmin.Presentation.Discord.Components;

/// <summary>
/// Интерактивные кнопки управления плеером под карточкой воспроизведения.
/// Доступны всем слушателям в том же голосовом канале (а также модераторам сервера).
/// </summary>
public sealed class MusicControlButtons(IMessageBus bus)
    : ComponentInteractionModule<ButtonInteractionContext>
{
    private async ValueTask<(GuildId? GuildId, ulong? VoiceChannelId, bool IsMod)> ResolveContextAsync(bool ephemeralDefer = true)
    {
        if (Context.Guild is null)
        {
            await RespondAsync(InteractionCallback.Message(EmbedTheme.ErrorCard("Плеер работает только на сервере.")));
            return (null, null, false);
        }

        await RespondAsync(InteractionCallback.DeferredMessage(ephemeralDefer ? MessageFlags.Ephemeral : default));

        var isMod = await ModeratorGuard.IsModeratorAsync(Context.User, Context.Guild, Context.Guild.Id, Context.Client.Rest);
        var voiceChannelId = ModeratorGuard.TryGetUserVoiceChannelId(Context.Guild, Context.User.Id);
        return (GuildId.From(Context.Guild.Id), voiceChannelId, isMod);
    }

    [ComponentInteraction("music-toggle")]
    public async Task TogglePauseAsync()
    {
        var (guildId, vcId, isMod) = await ResolveContextAsync(ephemeralDefer: false);
        if (guildId is null) return;

        var result = await bus.InvokeAsync<Result<(bool IsPaused, MusicTrackDto Track)>>(
            new TogglePauseMusic(guildId.Value, vcId, isMod));

        if (result.IsFailed)
        {
            await FollowupAsync(EmbedTheme.ErrorCard(result, "Управление плеером"));
            return;
        }

        var (isPaused, track) = result.Value;
        await FollowupAsync(isPaused
            ? EmbedTheme.Card("⏸️ Пауза", $"Приостановлено: **`{track.Title}`** (@{Context.User.Username})", EmbedTheme.Warning)
            : EmbedTheme.SuccessCard("▶️ Продолжено", $"Играет: **`{track.Title}`** (@{Context.User.Username})"));
    }

    [ComponentInteraction("music-skip")]
    public async Task SkipAsync()
    {
        var (guildId, vcId, isMod) = await ResolveContextAsync(ephemeralDefer: false);
        if (guildId is null) return;

        var result = await bus.InvokeAsync<Result<(MusicTrackDto Skipped, MusicTrackDto? Next)>>(
            new SkipMusic(guildId.Value, 1, vcId, isMod));

        if (result.IsFailed)
        {
            await FollowupAsync(EmbedTheme.ErrorCard(result, "Пропуск трека"));
            return;
        }

        var nextLabel = result.Value.Next is { } next
            ? $"▶️ Далее играет: **`{next.Title}`** ({next.Author})"
            : "_Очередь подошла к концу._";

        await FollowupAsync(EmbedTheme.Card(
            "⏭️ Трек пропущен",
            $"Пропущен: **`{result.Value.Skipped.Title}`**\n{nextLabel}",
            EmbedTheme.Primary));
    }

    [ComponentInteraction("music-shuffle")]
    public async Task ShuffleAsync()
    {
        var (guildId, vcId, isMod) = await ResolveContextAsync(ephemeralDefer: false);
        if (guildId is null) return;

        var result = await bus.InvokeAsync<Result<int>>(new ShuffleMusic(guildId.Value, vcId, isMod));
        await FollowupAsync(result.IsSuccess
            ? EmbedTheme.SuccessCard("🔀 Очередь перемешана", $"Перемешано треков: **`{result.Value}`**")
            : EmbedTheme.ErrorCard(result, "Перемешивание очереди"));
    }

    [ComponentInteraction("music-repeat")]
    public async Task RepeatCycleAsync()
    {
        var (guildId, vcId, isMod) = await ResolveContextAsync(ephemeralDefer: false);
        if (guildId is null) return;

        var result = await bus.InvokeAsync<Result<MusicRepeatMode>>(new CycleMusicRepeat(guildId.Value, vcId, isMod));
        await FollowupAsync(result.IsSuccess
            ? EmbedTheme.SuccessCard("🔁 Режим повтора", $"Установлен режим: **`{MusicCardBuilder.FormatRepeatMode(result.Value)}`**")
            : EmbedTheme.ErrorCard(result, "Режим повтора"));
    }

    [ComponentInteraction("music-voldown")]
    public async Task VolumeDownAsync()
    {
        var (guildId, vcId, isMod) = await ResolveContextAsync(ephemeralDefer: true);
        if (guildId is null) return;

        var result = await bus.InvokeAsync<Result<int>>(new AdjustMusicVolume(guildId.Value, -15, vcId, isMod));
        await FollowupAsync(result.IsSuccess
            ? EmbedTheme.SuccessCard("🔉 Громкость уменьшена", $"Текущая громкость: **`{result.Value}%`**", ephemeral: true)
            : EmbedTheme.ErrorCard(result, "Громкость"));
    }

    [ComponentInteraction("music-volup")]
    public async Task VolumeUpAsync()
    {
        var (guildId, vcId, isMod) = await ResolveContextAsync(ephemeralDefer: true);
        if (guildId is null) return;

        var result = await bus.InvokeAsync<Result<int>>(new AdjustMusicVolume(guildId.Value, +15, vcId, isMod));
        await FollowupAsync(result.IsSuccess
            ? EmbedTheme.SuccessCard("🔊 Громкость увеличена", $"Текущая громкость: **`{result.Value}%`**", ephemeral: true)
            : EmbedTheme.ErrorCard(result, "Громкость"));
    }

    [ComponentInteraction("music-bass")]
    public async Task ToggleBassBoostAsync()
    {
        var (guildId, vcId, isMod) = await ResolveContextAsync(ephemeralDefer: false);
        if (guildId is null) return;

        var state = await bus.InvokeAsync<Result<MusicPlayerStateDto>>(new GetMusicState(guildId.Value));
        var nextPreset = state.IsSuccess && state.Value.ActiveFilter == MusicFilterPreset.BassBoost
            ? MusicFilterPreset.Off
            : MusicFilterPreset.BassBoost;

        var result = await bus.InvokeAsync<Result<MusicFilterPreset>>(new ApplyMusicFilter(guildId.Value, nextPreset, vcId, isMod));
        await FollowupAsync(result.IsSuccess
            ? EmbedTheme.SuccessCard("🎛️ Аудио-фильтр", $"Активный пресет: **`{MusicQuerySanitizer.FormatFilterName(result.Value)}`**")
            : EmbedTheme.ErrorCard(result, "Аудио-фильтр"));
    }

    [ComponentInteraction("music-queue")]
    public async Task QueueAsync()
    {
        var (guildId, _, _) = await ResolveContextAsync(ephemeralDefer: true);
        if (guildId is null) return;

        var stateRes = await bus.InvokeAsync<Result<MusicPlayerStateDto>>(new GetMusicState(guildId.Value, 1));
        if (stateRes.IsFailed || (!stateRes.Value.IsConnected && stateRes.Value.TotalQueueCount == 0))
        {
            await FollowupAsync(EmbedTheme.Card("📜 Очередь пуста", "Добавьте музыку с помощью `/play` или `/radio`.", EmbedTheme.Secondary, ephemeral: true));
            return;
        }

        await FollowupAsync(MusicCardBuilder.BuildQueueCard(stateRes.Value, ephemeral: true));
    }

    [ComponentInteraction("music-stop")]
    public async Task StopAsync()
    {
        var (guildId, vcId, isMod) = await ResolveContextAsync(ephemeralDefer: false);
        if (guildId is null) return;

        var result = await bus.InvokeAsync<Result>(new StopMusic(guildId.Value, vcId, isMod));
        await FollowupAsync(result.IsSuccess
            ? EmbedTheme.Card("⏹️ Воспроизведение остановлено", $"Очередь очищена, бот покинул голосовой канал (@{Context.User.Username}).", EmbedTheme.Warning)
            : EmbedTheme.ErrorCard(result, "Остановка плеера"));
    }
}

using System.Text.RegularExpressions;
using DiscordGeminiAdmin.Application.Dependencies.Audio;
using DiscordGeminiAdmin.Application.Dependencies.Discord;
using DiscordGeminiAdmin.Application.UseCases.Assistant.Ask;
using DiscordGeminiAdmin.Application.UseCases.Moderation.AdminActions;
using DiscordGeminiAdmin.Application.UseCases.Moderation.IngestMessage;
using DiscordGeminiAdmin.Application.UseCases.Music;
using DiscordGeminiAdmin.Application.UseCases.News.PublishNews;
using DiscordGeminiAdmin.Application.UseCases.News.SetupNews;
using DiscordGeminiAdmin.Application.UseCases.Structure.Analyze;
using DiscordGeminiAdmin.Domain.Structure;
using DiscordGeminiAdmin.Presentation.Discord.Commands;
using DiscordGeminiAdmin.Presentation.Discord.Components;
using DiscordGeminiAdmin.SharedKernel;
using FluentResults;
using NetCord.Gateway;
using NetCord.Hosting.Gateway;
using NetCord.Rest;
using Wolverine;

namespace DiscordGeminiAdmin.Presentation.Discord.Events;

/// <summary>
/// Обрабатывает входящие сообщения в каналах:
/// 1) Выполняет текстовые команды (!play, !radio, !skip, !stop, !now, !queue, !help, !server, !ask, !code, !news) и прямые упоминания бота.
/// 2) Всегда буферизует обычные (и неавторизованные) сообщения участников для часового ИИ-анализа без обхода модерации.
/// </summary>
public sealed partial class MessageCreateGatewayHandler(
    IServiceScopeFactory scopeFactory,
    RestClient restClient,
    GatewayClient gatewayClient,
    ILogger<MessageCreateGatewayHandler> logger) : IMessageCreateGatewayHandler
{
    private static readonly DateTime StartedAtUtc = DateTime.UtcNow;

    [GeneratedRegex(@"^<@!?(\d+)>\s*", RegexOptions.CultureInvariant)]
    private static partial Regex LeadingUserMentionRegex();

    public async ValueTask HandleAsync(Message message)
    {
        if (message.Author.IsBot || message.GuildId is null || string.IsNullOrWhiteSpace(message.Content))
            return;

        if (!GuildId.TryFrom(message.GuildId.Value, out var guildId)
            || !ChannelId.TryFrom(message.ChannelId, out var channelId)
            || !MemberId.TryFrom(message.Author.Id, out var authorId)
            || !MessageId.TryFrom(message.Id, out var discordMessageId))
        {
            return;
        }

        await using var scope = scopeFactory.CreateAsyncScope();
        var bus = scope.ServiceProvider.GetRequiredService<IMessageBus>();

        var raw = message.Content.Trim();
        var handled = false;
        try
        {
            handled = await TryHandleTextCommandOrBotMentionAsync(message, raw, guildId, channelId, bus);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Ошибка обработки текстовой команды в канале {ChannelId}", message.ChannelId);
            try
            {
                var errCard = EmbedTheme.ExceptionCard(ex, "Ошибка выполнения текстовой команды", ephemeral: false);
                await restClient.SendMessageAsync(message.ChannelId, EmbedTheme.ToChannelMessage(errCard));
            }
            catch (Exception sendEx)
            {
                logger.LogWarning(sendEx, "Не удалось отправить карточку ошибки в канал {ChannelId}", message.ChannelId);
            }
        }

        if (!handled)
        {
            await bus.InvokeAsync<Result>(new IngestMessage(
                guildId,
                channelId,
                authorId,
                discordMessageId,
                message.Author.Username,
                message.Content));
        }
    }

    private async ValueTask<bool> TryHandleTextCommandOrBotMentionAsync(
        Message message,
        string raw,
        GuildId guildId,
        ChannelId channelId,
        IMessageBus bus)
    {
        var lower = raw.ToLowerInvariant();
        gatewayClient.Cache.Guilds.TryGetValue(guildId.Value, out var cachedGuild);
        var userVoiceChannelId = ModeratorGuard.TryGetUserVoiceChannelId(cachedGuild, message.Author.Id);

        // === 1. Публичные музыкальные команды (!play, !radio, !now, !queue, !pause, !resume, !skip, !stop, !shuffle, !volume, !filter) ===
        if (MatchesCommand(lower, "!play") || MatchesCommand(lower, "/play"))
        {
            var arg = ExtractArg(raw);
            if (string.IsNullOrWhiteSpace(arg))
            {
                await SendCardAsync(message.ChannelId, EmbedTheme.ErrorCard("Укажите название трека или ссылку: `!play Linkin Park`", ephemeral: false));
                return true;
            }

            var res = await bus.InvokeAsync<Result<MusicPlayResultDto>>(new PlayMusic(guildId, userVoiceChannelId, arg));
            await SendCardAsync(message.ChannelId, res.IsSuccess
                ? MusicCardBuilder.BuildPlayResultCard(res.Value, message.Author.Username)
                : EmbedTheme.ErrorCard(res, "Не удалось включить музыку", ephemeral: false));
            return true;
        }

        if (MatchesCommand(lower, "!radio") || MatchesCommand(lower, "/radio"))
        {
            var arg = ExtractArg(raw);
            var res = await bus.InvokeAsync<Result<(RadioStationPreset Station, MusicPlayResultDto PlayResult)>>(
                new PlayRadio(guildId, userVoiceChannelId, string.IsNullOrWhiteSpace(arg) ? "lofi" : arg));
            await SendCardAsync(message.ChannelId, res.IsSuccess
                ? MusicCardBuilder.BuildPlayResultCard(res.Value.PlayResult, message.Author.Username, res.Value.Station.DisplayName)
                : EmbedTheme.ErrorCard(res, "Не удалось запустить радио", ephemeral: false));
            return true;
        }

        if (lower is "!now" or "/now")
        {
            var state = await bus.InvokeAsync<Result<MusicPlayerStateDto>>(new GetMusicState(guildId));
            await SendCardAsync(message.ChannelId, state.IsSuccess && state.Value.CurrentTrack is not null
                ? MusicCardBuilder.BuildNowPlayingCard(state.Value)
                : EmbedTheme.Card("🎵 Сейчас ничего не играет", "Включите трек командой `/play` или `!play`.", EmbedTheme.Secondary));
            return true;
        }

        if (MatchesCommand(lower, "!queue") || MatchesCommand(lower, "/queue"))
        {
            var page = int.TryParse(ExtractArg(raw), out var p) ? p : 1;
            var state = await bus.InvokeAsync<Result<MusicPlayerStateDto>>(new GetMusicState(guildId, page));
            await SendCardAsync(message.ChannelId, state.IsSuccess && (state.Value.CurrentTrack is not null || state.Value.TotalQueueCount > 0)
                ? MusicCardBuilder.BuildQueueCard(state.Value)
                : EmbedTheme.Card("📜 Очередь пуста", "Добавьте музыку через `/play` или `!play`.", EmbedTheme.Secondary));
            return true;
        }

        if (lower is "!pause" or "/pause" or "!resume" or "/resume" or "!stop" or "/stop" or "!shuffle" or "/shuffle"
            || MatchesCommand(lower, "!skip") || MatchesCommand(lower, "/skip")
            || MatchesCommand(lower, "!volume") || MatchesCommand(lower, "/volume")
            || MatchesCommand(lower, "!filter") || MatchesCommand(lower, "/filter"))
        {
            var isMod = await ModeratorGuard.IsModeratorAsync(message.Author, cachedGuild, guildId.Value, restClient);

            if (lower is "!pause" or "/pause")
            {
                var r = await bus.InvokeAsync<Result<MusicTrackDto>>(new PauseMusic(guildId, userVoiceChannelId, isMod));
                await SendCardAsync(message.ChannelId, r.IsSuccess
                    ? EmbedTheme.Card("⏸️ Пауза", $"Приостановлено: **`{r.Value.Title}`**", EmbedTheme.Warning)
                    : EmbedTheme.ErrorCard(r, "Пауза", ephemeral: false));
                return true;
            }

            if (lower is "!resume" or "/resume")
            {
                var r = await bus.InvokeAsync<Result<MusicTrackDto>>(new ResumeMusic(guildId, userVoiceChannelId, isMod));
                await SendCardAsync(message.ChannelId, r.IsSuccess
                    ? EmbedTheme.SuccessCard("▶️ Возобновлено", $"Играет: **`{r.Value.Title}`**")
                    : EmbedTheme.ErrorCard(r, "Возобновление", ephemeral: false));
                return true;
            }

            if (lower is "!stop" or "/stop")
            {
                var r = await bus.InvokeAsync<Result>(new StopMusic(guildId, userVoiceChannelId, isMod));
                await SendCardAsync(message.ChannelId, r.IsSuccess
                    ? EmbedTheme.Card("⏹️ Плеер остановлен", "Очередь очищена, бот покинул голосовой канал.", EmbedTheme.Warning)
                    : EmbedTheme.ErrorCard(r, "Остановка плеера", ephemeral: false));
                return true;
            }

            if (lower is "!shuffle" or "/shuffle")
            {
                var r = await bus.InvokeAsync<Result<int>>(new ShuffleMusic(guildId, userVoiceChannelId, isMod));
                await SendCardAsync(message.ChannelId, r.IsSuccess
                    ? EmbedTheme.SuccessCard("🔀 Очередь перемешана", $"Перемешано треков: **`{r.Value}`**")
                    : EmbedTheme.ErrorCard(r, "Шаффл", ephemeral: false));
                return true;
            }

            if (MatchesCommand(lower, "!skip") || MatchesCommand(lower, "/skip"))
            {
                var count = int.TryParse(ExtractArg(raw), out var c) ? c : 1;
                var r = await bus.InvokeAsync<Result<(MusicTrackDto Skipped, MusicTrackDto? Next)>>(new SkipMusic(guildId, count, userVoiceChannelId, isMod));
                await SendCardAsync(message.ChannelId, r.IsSuccess
                    ? EmbedTheme.SuccessCard("⏭️ Трек пропущен", $"Пропущен: **`{r.Value.Skipped.Title}`**")
                    : EmbedTheme.ErrorCard(r, "Пропуск трека", ephemeral: false));
                return true;
            }

            if (MatchesCommand(lower, "!volume") || MatchesCommand(lower, "/volume"))
            {
                if (!int.TryParse(ExtractArg(raw), out var vol))
                {
                    await SendCardAsync(message.ChannelId, EmbedTheme.ErrorCard("Укажите число от 1 до 150: `!volume 80`", ephemeral: false));
                    return true;
                }
                var r = await bus.InvokeAsync<Result<int>>(new SetMusicVolume(guildId, vol, userVoiceChannelId, isMod));
                await SendCardAsync(message.ChannelId, r.IsSuccess
                    ? EmbedTheme.SuccessCard("🔊 Громкость", $"Установлена громкость: **`{r.Value}%`**")
                    : EmbedTheme.ErrorCard(r, "Громкость", ephemeral: false));
                return true;
            }

            if (MatchesCommand(lower, "!filter") || MatchesCommand(lower, "/filter"))
            {
                var preset = MusicQuerySanitizer.ParseFilterPreset(ExtractArg(raw));
                var r = await bus.InvokeAsync<Result<MusicFilterPreset>>(new ApplyMusicFilter(guildId, preset, userVoiceChannelId, isMod));
                await SendCardAsync(message.ChannelId, r.IsSuccess
                    ? EmbedTheme.SuccessCard("🎛️ Аудио-фильтр", $"Активный эффект: **`{MusicQuerySanitizer.FormatFilterName(r.Value)}`**")
                    : EmbedTheme.ErrorCard(r, "Фильтр", ephemeral: false));
                return true;
            }
        }

        // === 2. Публичная справка и статус (!help, !server, !status) ===
        if (MatchesCommand(lower, "!help") || MatchesCommand(lower, "/help") || lower is "!помощь" or "/помощь")
        {
            var section = ExtractArg(raw);
            await SendCardAsync(message.ChannelId, HelpSectionBuilder.BuildMessage(string.IsNullOrWhiteSpace(section) ? "overview" : section, ephemeral: false));
            return true;
        }

        if (lower is "/server" or "!server" or "/status" or "!status" or "/info" or "!info")
        {
            await SendStatusCardAsync(message.ChannelId, guildId, bus);
            return true;
        }

        // === 3. Публичный безопасный ИИ-ассистент (!ask, !code, !history, !ai и прямое упоминание ИМЕННО БОТА) ===
        var botId = gatewayClient.Cache.User?.Id ?? gatewayClient.Id;
        var mentionMatch = LeadingUserMentionRegex().Match(raw);
        var isBotMention = mentionMatch.Success
                           && ulong.TryParse(mentionMatch.Groups[1].Value, out var mentionedId)
                           && botId != 0
                           && mentionedId == botId;

        if (isBotMention
            || MatchesCommand(lower, "!ask") || MatchesCommand(lower, "/ask")
            || MatchesCommand(lower, "!code") || MatchesCommand(lower, "/code")
            || MatchesCommand(lower, "!history") || MatchesCommand(lower, "/history")
            || MatchesCommand(lower, "!ai") || MatchesCommand(lower, "/ai"))
        {
            var prompt = isBotMention
                ? raw[mentionMatch.Length..].Trim()
                : ExtractArg(raw);

            if (string.IsNullOrWhiteSpace(prompt)
                || prompt.Equals("help", StringComparison.OrdinalIgnoreCase)
                || prompt.Equals("помощь", StringComparison.OrdinalIgnoreCase)
                || prompt.Equals("команды", StringComparison.OrdinalIgnoreCase)
                || prompt.Equals("привет", StringComparison.OrdinalIgnoreCase))
            {
                await SendCardAsync(message.ChannelId, HelpSectionBuilder.BuildMessage("overview", ephemeral: false));
                return true;
            }

            if (!CommandRateLimiter.TryAcquire(message.Author.Id, "ai", TimeSpan.FromSeconds(4), out var retrySec))
            {
                await SendCardAsync(message.ChannelId, EmbedTheme.ErrorCard($"Подождите {retrySec} сек. перед следующим запросом к ИИ.", ephemeral: false));
                return true;
            }

            var includeHistory = MatchesCommand(lower, "!history") || MatchesCommand(lower, "/history");
            if (includeHistory && string.IsNullOrWhiteSpace(prompt))
                prompt = "Сделай краткую сводку последних сообщений в этом чате.";

            var aiRes = await bus.InvokeAsync<Result<string>>(new AskAssistant(
                guildId,
                prompt,
                channelId,
                IncludeChannelHistory: includeHistory,
                IncludeKnowledge: true));

            await SendCardAsync(message.ChannelId, aiRes.IsSuccess
                ? EmbedTheme.Card("🤖 Ответ Code-Guru AI", aiRes.Value, EmbedTheme.Purple)
                : EmbedTheme.ErrorCard(aiRes, "Ошибка ответа ИИ", ephemeral: false));
            return true;
        }

        // === 4. Административные текстовые команды (!news, !setup, !reset-setup, !organize) ===
        // ВАЖНО: если пишет НЕ администратор/модератор — возвращаем false, чтобы сообщение попало в IngestMessage!
        if (MatchesCommand(lower, "!news") || MatchesCommand(lower, "/news")
            || MatchesCommand(lower, "!новости") || MatchesCommand(lower, "/новости"))
        {
            if (!await ModeratorGuard.IsModeratorAsync(message.Author, cachedGuild, guildId.Value, restClient))
                return false;

            if (!CommandRateLimiter.TryAcquire(message.Author.Id, "news", TimeSpan.FromSeconds(15), out var retrySec))
            {
                await SendCardAsync(message.ChannelId, EmbedTheme.ErrorCard($"Подождите {retrySec} сек. перед следующим выпуском новостей.", ephemeral: false));
                return true;
            }

            var rawArg = ExtractArg(raw);
            if (rawArg.Equals("setup", StringComparison.OrdinalIgnoreCase))
            {
                if (!await ModeratorGuard.IsAdminAsync(message.Author, cachedGuild, guildId.Value, restClient))
                    return false;

                var setupResult = await bus.InvokeAsync<Result<ChannelId>>(new SetupNewsChannel(guildId));
                await SendCardAsync(message.ChannelId, setupResult.IsSuccess
                    ? EmbedTheme.SuccessCard("Канал новостей готов!", $"Канал <#{setupResult.Value.Value}> сохранён для публикации новостей.")
                    : EmbedTheme.ErrorCard(setupResult, "Не удалось настроить канал новостей", ephemeral: false));
                return true;
            }

            var inCurrentChannel = false;
            string? topic = null;
            if (rawArg.StartsWith("thread", StringComparison.OrdinalIgnoreCase))
            {
                inCurrentChannel = true;
                topic = rawArg["thread".Length..].Trim();
            }
            else if (!string.IsNullOrWhiteSpace(rawArg))
            {
                topic = rawArg;
            }

            var pubResult = await bus.InvokeAsync<Result<NewsPublicationResult>>(new PublishNews(
                guildId,
                TargetChannelId: inCurrentChannel ? channelId : null,
                Topic: string.IsNullOrWhiteSpace(topic) ? null : topic,
                InNewThread: true));

            if (pubResult.IsFailed)
            {
                await SendCardAsync(message.ChannelId, EmbedTheme.ErrorCard(pubResult, "Не удалось опубликовать новости", ephemeral: false));
                return true;
            }

            var threadNotice = pubResult.Value.ThreadId is not null ? $"\n💬 Ветка обсуждения: <#{pubResult.Value.ThreadId.Value}>" : string.Empty;
            await SendCardAsync(message.ChannelId, EmbedTheme.SuccessCard("📰 Новости опубликованы!", $"Дайджест опубликован в <#{pubResult.Value.ChannelId.Value}>.{threadNotice}"));
            return true;
        }

        if (MatchesCommand(lower, "!reset-setup") || MatchesCommand(lower, "/reset-setup"))
        {
            if (!await ModeratorGuard.IsOwnerOrAdministratorAsync(message.Author, cachedGuild, guildId.Value, restClient))
                return false;

            var theme = ExtractArg(raw).Trim(' ', '"', '\'');
            var confirmCard = OrganizeCommands.BuildResetConfirmationCard(
                guildId.Value,
                message.ChannelId,
                message.Author.Id,
                string.IsNullOrWhiteSpace(theme) ? null : theme,
                ephemeral: false);
            await SendCardAsync(message.ChannelId, confirmCard);
            return true;
        }

        if (MatchesCommand(lower, "!setup") || MatchesCommand(lower, "/setup"))
        {
            if (!await ModeratorGuard.IsAdminAsync(message.Author, cachedGuild, guildId.Value, restClient))
                return false;

            var theme = ExtractArg(raw).Replace("theme:", string.Empty, StringComparison.OrdinalIgnoreCase).Trim(' ', '"', '\'');
            if (string.IsNullOrWhiteSpace(theme))
                theme = "IT и разработка";

            var goal = $"Подними и организуй сервер под тематику «{theme}»: создай категории, текстовые каналы с описаниями, голосовые комнаты и базовые роли.";
            var result = await bus.InvokeAsync<Result<StructureProposal>>(
                new AnalyzeGuildStructure(guildId, goal, channelId, ApplyImmediately: true, NewTheme: theme));

            await SendCardAsync(message.ChannelId, result.IsSuccess
                ? OrganizeCommands.BuildAppliedStructureCard($"🚀 Сервер настроен под тематику: {theme}", result.Value)
                : EmbedTheme.ErrorCard(result, "Не удалось поднять структуру сервера", ephemeral: false));
            return true;
        }

        if (MatchesCommand(lower, "!organize") || MatchesCommand(lower, "/organize"))
        {
            if (!await ModeratorGuard.IsAdminAsync(message.Author, cachedGuild, guildId.Value, restClient))
                return false;

            var goal = ExtractArg(raw);
            if (string.IsNullOrWhiteSpace(goal))
                goal = "Предложи улучшения категорий и каналов сервера";

            var result = await bus.InvokeAsync<Result<StructureProposal>>(
                new AnalyzeGuildStructure(guildId, goal, channelId, ApplyImmediately: false));

            await SendCardAsync(message.ChannelId, result.IsSuccess
                ? EmbedTheme.SuccessCard("План структуры создан", $"Предложение (`{result.Value.Changes.Count}` шагов) отправлено в закрытый мод-канал для одобрения.")
                : EmbedTheme.ErrorCard(result, "Ошибка подготовки плана", ephemeral: false));
            return true;
        }

        return false;
    }

    private static bool MatchesCommand(string lowerMessage, string trigger) =>
        lowerMessage.Equals(trigger, StringComparison.Ordinal)
        || lowerMessage.StartsWith(trigger + " ", StringComparison.Ordinal);

    private static string ExtractArg(string raw)
    {
        var idx = raw.IndexOf(' ');
        return idx < 0 ? string.Empty : raw[(idx + 1)..].Trim();
    }

    private async ValueTask SendCardAsync(ulong rawChannelId, InteractionMessageProperties card)
    {
        await restClient.SendMessageAsync(rawChannelId, EmbedTheme.ToChannelMessage(card));
    }

    private async ValueTask SendStatusCardAsync(ulong rawChannelId, GuildId guildId, IMessageBus bus)
    {
        var dashboardRes = await bus.InvokeAsync<Result<GuildDashboardReport>>(new GetGuildDashboard(guildId));
        var uptime = DateTime.UtcNow - StartedAtUtc;
        var memMb = Environment.WorkingSet / (1024 * 1024);
        var profile = dashboardRes.IsSuccess ? dashboardRes.Value.Profile : null;
        var structure = dashboardRes.IsSuccess ? dashboardRes.Value.Structure : null;

        var card = EmbedTheme.Card(
            $"📊 Статус сервера: {structure?.GuildName ?? "Discord"}",
            $"**Тематика сервера:** `{profile?.Theme.Value ?? "не задана (/setup)"}`\n**Правил в RAG:** `{dashboardRes.ValueOrDefault?.RulesCount ?? 0}`",
            EmbedTheme.Success,
            [
                new EmbedFieldProperties
                {
                    Name = "🏗️ Структура",
                    Value = $"• Групп: `{structure?.Categories.Count ?? 0}`\n• Голосовых: `{structure?.Channels.Count(c => c.IsVoice) ?? 0}`\n• Текстовых: `{structure?.Channels.Count(c => !c.IsVoice) ?? 0}`\n• Ролей: `{structure?.Roles.Count ?? 0}`",
                    Inline = true
                },
                new EmbedFieldProperties
                {
                    Name = "⚙️ Движок",
                    Value = $"• Аптайм: `{(int)uptime.TotalHours}ч {uptime.Minutes}м`\n• RAM: `{memMb} MB`\n• Аудио: `Lavalink v4.3 (DAVE)`",
                    Inline = true
                }
            ]);

        await SendCardAsync(rawChannelId, card);
    }
}

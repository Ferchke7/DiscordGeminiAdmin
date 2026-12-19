using System.Text;
using DiscordGeminiAdmin.Application.UseCases.Guilds.Setup;
using DiscordGeminiAdmin.Application.UseCases.Guilds.UpdateSettings;
using DiscordGeminiAdmin.Application.UseCases.Moderation.AdminActions;
using DiscordGeminiAdmin.Application.UseCases.Moderation.ChannelActions;
using DiscordGeminiAdmin.Application.UseCases.Moderation.RunHourly;
using DiscordGeminiAdmin.Application.UseCases.Moderation.ScanMember;
using DiscordGeminiAdmin.Domain.Moderation;
using DiscordGeminiAdmin.Presentation.Discord.Components;
using DiscordGeminiAdmin.SharedKernel;
using FluentResults;
using NetCord;
using NetCord.Rest;
using NetCord.Services.ApplicationCommands;
using Wolverine;

namespace DiscordGeminiAdmin.Presentation.Discord.Commands;

/// <summary>
/// Настройка ИИ-модератора, точечное сканирование нарушителей, история страйков и защита каналов (slowmode/lock).
/// </summary>
public sealed class ModerationCommands(IMessageBus bus) : ApplicationCommandModule<ApplicationCommandContext>
{
    [SlashCommand("mod-setup", "Назначить закрытый канал модераторских отчётов и тематику сервера", DefaultGuildPermissions = Permissions.ManageGuild)]
    public async Task SetupModerationAsync(
        [SlashCommandParameter(Name = "mod-channel", Description = "Закрытый текстовый канал для дайджестов и логов модерации")] TextGuildChannel modChannel,
        [SlashCommandParameter(Name = "theme", Description = "Тематика сообщества")] string theme = "IT и Discord-сообщество",
        [SlashCommandParameter(Name = "dry-run", Description = "Тестовый режим без реальных авто-банов (рекомендуется вначале)")] bool dryRun = true)
    {
        if (Context.Guild is null)
        {
            await RespondAsync(InteractionCallback.Message(EmbedTheme.ErrorCard("Команда доступна только на сервере.")));
            return;
        }

        await RespondAsync(InteractionCallback.DeferredMessage(MessageFlags.Ephemeral));

        if (!await ModeratorGuard.IsAdminAsync(Context.User, Context.Guild, Context.Guild.Id, Context.Client.Rest))
        {
            await FollowupAsync(ModeratorGuard.AccessDeniedCard("администраторов с правом «Управление сервером»"));
            return;
        }

        var result = await bus.InvokeAsync<Result>(new SetupGuild(
            GuildId.From(Context.Guild.Id),
            theme,
            ChannelId.From(modChannel.Id),
            dryRun));

        await FollowupAsync(result.IsSuccess
            ? EmbedTheme.SuccessCard(
                "🛡️ ИИ-модератор настроен",
                $"• **Канал отчётов:** <#{modChannel.Id}>\n• **Тематика:** `{theme}`\n• **Режим авто-бана:** `{(dryRun ? "Dry-Run (только отчёты)" : "Боевой режим")}`",
                ephemeral: true)
            : EmbedTheme.ErrorCard(result, "Ошибка настройки модерации"));
    }

    [SlashCommand("mod-settings", "Изменить пороги уверенности, лимиты и режим Dry-Run авто-бана ИИ", DefaultGuildPermissions = Permissions.ManageGuild)]
    public async Task UpdateSettingsAsync(
        [SlashCommandParameter(Name = "dry-run", Description = "true = только тест в отчёт, false = реальный авто-бан при 95%+")] bool? dryRun = null,
        [SlashCommandParameter(Name = "min-confidence", Description = "Порог уверенности ИИ от 0.50 до 1.00 (по умолчанию 0.95)")] double? minConfidence = null,
        [SlashCommandParameter(Name = "min-evidence", Description = "Минимум сообщений-доказательств (по умолчанию 3)")] int? minEvidence = null,
        [SlashCommandParameter(Name = "max-bans-hour", Description = "Максимум авто-банов в час (по умолчанию 3)")] int? maxBansPerHour = null)
    {
        if (Context.Guild is null)
        {
            await RespondAsync(InteractionCallback.Message(EmbedTheme.ErrorCard("Команда доступна только на сервере.")));
            return;
        }

        await RespondAsync(InteractionCallback.DeferredMessage(MessageFlags.Ephemeral));

        if (!await ModeratorGuard.IsAdminAsync(Context.User, Context.Guild, Context.Guild.Id, Context.Client.Rest))
        {
            await FollowupAsync(ModeratorGuard.AccessDeniedCard("администраторов с правом «Управление сервером»"));
            return;
        }

        var result = await bus.InvokeAsync<Result<ModerationPolicy>>(new UpdateGuildSettings(
            GuildId.From(Context.Guild.Id),
            minConfidence,
            minEvidence,
            maxBansPerHour,
            dryRun));

        if (result.IsFailed)
        {
            await FollowupAsync(EmbedTheme.ErrorCard(result, "Ошибка обновления политики модерации"));
            return;
        }

        var p = result.Value;
        await FollowupAsync(EmbedTheme.SuccessCard(
            "⚙️ Политика авто-модерации обновлена",
            $"• **Dry-Run:** `{p.DryRun}`\n• **Мин. уверенность:** `{p.MinConfidence:P0}`\n• **Мин. доказательств:** `{p.MinEvidenceMessages}` сообщ.\n• **Лимит авто-банов/час:** `{p.MaxAutoBansPerHour}`",
            ephemeral: true));
    }

    [SlashCommand("mod-scan", "Проверить последние сообщения участника через ИИ-аудитор безопасности", DefaultGuildPermissions = Permissions.ModerateUsers)]
    public async Task ScanMemberAsync(
        [SlashCommandParameter(Name = "user", Description = "Участник для проверки")] User user)
    {
        if (Context.Guild is null)
        {
            await RespondAsync(InteractionCallback.Message(EmbedTheme.ErrorCard("Команда доступна только на сервере.")));
            return;
        }

        await RespondAsync(InteractionCallback.DeferredMessage(MessageFlags.Ephemeral));

        if (!await ModeratorGuard.IsModeratorAsync(Context.User, Context.Guild, Context.Guild.Id, Context.Client.Rest))
        {
            await FollowupAsync(ModeratorGuard.AccessDeniedCard());
            return;
        }

        var result = await bus.InvokeAsync<Result<ModerationCase?>>(new ScanMember(
            GuildId.From(Context.Guild.Id),
            MemberId.From(user.Id)));

        if (result.IsFailed)
        {
            await FollowupAsync(EmbedTheme.ErrorCard(result, "Ошибка ИИ-проверки участника"));
            return;
        }

        if (result.Value is null)
        {
            await FollowupAsync(EmbedTheme.SuccessCard(
                "Нарушений не обнаружено",
                $"В буфере сообщений <@{user.Id}> за последние 24 часа подозрительной активности не выявлено.",
                ephemeral: true));
            return;
        }

        var c = result.Value;
        var row = new ActionRowProperties([
            new ButtonProperties($"ban:{c.Id}", "🔨 Бан", ButtonStyle.Danger),
            new ButtonProperties($"kick:{c.Id}", "👢 Кик", ButtonStyle.Primary),
            new ButtonProperties($"timeout:{c.Id}", "🔇 Таймаут 1ч", ButtonStyle.Secondary),
            new ButtonProperties($"dismiss:{c.Id}", "✅ Игнор", ButtonStyle.Success)
        ]);

        await FollowupAsync(EmbedTheme.Card(
            $"🔍 Результат проверки <@{user.Id}>",
            $"**Уверенность в нарушении:** `{c.Assessment.Confidence.Value:P0}`\n**Правило:** `{c.Assessment.Rule?.Value ?? "не указано"}` (`{c.Assessment.EvidenceCount}` сообщ.)\n**Вердикт ИИ:** {c.Assessment.Reason.Value}",
            EmbedTheme.Warning,
            components: [row],
            ephemeral: true));
    }

    [SlashCommand("mod-run", "Запустить внеочередной ИИ-анализ чатов и публикацию дайджеста прямо сейчас", DefaultGuildPermissions = Permissions.ManageGuild)]
    public async Task RunModerationNowAsync()
    {
        if (Context.Guild is null)
        {
            await RespondAsync(InteractionCallback.Message(EmbedTheme.ErrorCard("Команда доступна только на сервере.")));
            return;
        }

        await RespondAsync(InteractionCallback.DeferredMessage(MessageFlags.Ephemeral));

        if (!await ModeratorGuard.IsAdminAsync(Context.User, Context.Guild, Context.Guild.Id, Context.Client.Rest))
        {
            await FollowupAsync(ModeratorGuard.AccessDeniedCard("администраторов с правом «Управление сервером»"));
            return;
        }

        var result = await bus.InvokeAsync<Result<RunHourlyModerationSummary>>(
            new RunHourlyModeration(GuildId.From(Context.Guild.Id)));

        if (result.IsFailed)
        {
            await FollowupAsync(EmbedTheme.ErrorCard(result, "Ошибка прогона модерации"));
            return;
        }

        var s = result.Value;
        await FollowupAsync(EmbedTheme.SuccessCard(
            "📊 Прогон ИИ-модерации завершён",
            $"• **Открыто кейсов:** `{s.CasesOpened}`\n• **Выполнено авто-банов:** `{s.AutoBannedCount}`\n• **Дайджест:** `{(s.DigestId.HasValue ? "опубликован в мод-канал" : "нарушений нет")}`",
            ephemeral: true));
    }

    [SlashCommand("cases", "Посмотреть последние кейсы модерации сервера или историю страйков участника", DefaultGuildPermissions = Permissions.ModerateUsers)]
    public async Task CasesAsync(
        [SlashCommandParameter(Name = "user", Description = "Участник (если не указан — покажет последние кейсы по всему серверу)")] User? user = null)
    {
        if (Context.Guild is null)
        {
            await RespondAsync(InteractionCallback.Message(EmbedTheme.ErrorCard("Команда доступна только на сервере.")));
            return;
        }

        await RespondAsync(InteractionCallback.DeferredMessage(MessageFlags.Ephemeral));

        if (!await ModeratorGuard.IsModeratorAsync(Context.User, Context.Guild, Context.Guild.Id, Context.Client.Rest))
        {
            await FollowupAsync(ModeratorGuard.AccessDeniedCard());
            return;
        }

        IReadOnlyList<ModerationCase> list;
        string title;

        if (user is not null)
        {
            var res = await bus.InvokeAsync<Result<MemberHistoryReport>>(
                new GetMemberHistory(GuildId.From(Context.Guild.Id), MemberId.From(user.Id)));
            if (res.IsFailed)
            {
                await FollowupAsync(EmbedTheme.ErrorCard(res));
                return;
            }
            list = res.Value.Cases;
            title = $"📋 История модерации @{user.Username} ({list.Count})";
        }
        else
        {
            var res = await bus.InvokeAsync<Result<IReadOnlyList<ModerationCase>>>(
                new GetRecentGuildCases(GuildId.From(Context.Guild.Id), 12));
            if (res.IsFailed)
            {
                await FollowupAsync(EmbedTheme.ErrorCard(res));
                return;
            }
            list = res.Value;
            title = $"📋 Последние кейсы модерации сервера ({list.Count})";
        }

        if (list.Count == 0)
        {
            await FollowupAsync(EmbedTheme.Card(title, "Записей о нарушениях не найдено.", EmbedTheme.Secondary, ephemeral: true));
            return;
        }

        var sb = new StringBuilder();
        foreach (var c in list.Take(12))
        {
            sb.AppendLine($"• `{c.OpenedAt:dd.MM HH:mm}` <@{c.MemberId.Value}> — **{c.Status}** (`{c.Assessment.Confidence.Value:P0}`) — {EmbedTheme.Truncate(c.Assessment.Reason.Value, 120)}");
        }

        await FollowupAsync(EmbedTheme.Card(title, sb.ToString(), EmbedTheme.Primary, ephemeral: true));
    }

    [SlashCommand("slowmode", "Установить медленный режим в текущем канале (0 — выключить)", DefaultGuildPermissions = Permissions.ManageChannels)]
    public async Task SlowmodeAsync(
        [SlashCommandParameter(Name = "seconds", Description = "Интервал между сообщениями в секундах (0..21600)")] int seconds,
        [SlashCommandParameter(Name = "reason", Description = "Причина изменения режима")] string reason = "Настройка темпа общения")
    {
        if (Context.Guild is null)
        {
            await RespondAsync(InteractionCallback.Message(EmbedTheme.ErrorCard("Команда доступна только на сервере.")));
            return;
        }

        await RespondAsync(InteractionCallback.DeferredMessage(MessageFlags.Ephemeral));

        if (!await ModeratorGuard.HasGuildPermissionsAsync(Context.User, Context.Guild, Context.Guild.Id, Context.Client.Rest, Permissions.ManageChannels | Permissions.ManageGuild))
        {
            await FollowupAsync(ModeratorGuard.AccessDeniedCard("модераторов с правом «Управление каналами»"));
            return;
        }

        var result = await bus.InvokeAsync<Result>(new SetChannelSlowmode(
            GuildId.From(Context.Guild.Id),
            ChannelId.From(Context.Channel.Id),
            MemberId.From(Context.User.Id),
            seconds,
            reason));

        await FollowupAsync(result.IsSuccess
            ? EmbedTheme.SuccessCard("🐢 Медленный режим обновлён", seconds <= 0 ? "Медленный режим отключён." : $"Установлена задержка **`{Math.Clamp(seconds, 0, 21600)} сек.`** между сообщениями.", ephemeral: true)
            : EmbedTheme.ErrorCard(result, "Ошибка slowmode"));
    }

    [SlashCommand("lock", "Временно закрыть текущий канал для отправки сообщений (анти-рейд)", DefaultGuildPermissions = Permissions.ManageChannels)]
    public async Task LockAsync(
        [SlashCommandParameter(Name = "reason", Description = "Причина блокировки канала")] string reason = "Модерация чата")
    {
        if (Context.Guild is null)
        {
            await RespondAsync(InteractionCallback.Message(EmbedTheme.ErrorCard("Команда доступна только на сервере.")));
            return;
        }

        await RespondAsync(InteractionCallback.DeferredMessage(MessageFlags.Ephemeral));

        if (!await ModeratorGuard.HasGuildPermissionsAsync(Context.User, Context.Guild, Context.Guild.Id, Context.Client.Rest, Permissions.ManageChannels | Permissions.ManageGuild))
        {
            await FollowupAsync(ModeratorGuard.AccessDeniedCard("модераторов с правом «Управление каналами»"));
            return;
        }

        var result = await bus.InvokeAsync<Result>(new LockUnlockChannel(
            GuildId.From(Context.Guild.Id),
            ChannelId.From(Context.Channel.Id),
            MemberId.From(Context.User.Id),
            Locked: true,
            reason));

        await FollowupAsync(result.IsSuccess
            ? EmbedTheme.SuccessCard("🔒 Канал закрыт", $"Отправка сообщений в <#{Context.Channel.Id}> приостановлена.", ephemeral: true)
            : EmbedTheme.ErrorCard(result, "Ошибка блокировки канала"));
    }

    [SlashCommand("unlock", "Снять временную блокировку отправки сообщений с текущего канала", DefaultGuildPermissions = Permissions.ManageChannels)]
    public async Task UnlockAsync(
        [SlashCommandParameter(Name = "reason", Description = "Комментарий к открытию канала")] string reason = "Общение возобновлено")
    {
        if (Context.Guild is null)
        {
            await RespondAsync(InteractionCallback.Message(EmbedTheme.ErrorCard("Команда доступна только на сервере.")));
            return;
        }

        await RespondAsync(InteractionCallback.DeferredMessage(MessageFlags.Ephemeral));

        if (!await ModeratorGuard.HasGuildPermissionsAsync(Context.User, Context.Guild, Context.Guild.Id, Context.Client.Rest, Permissions.ManageChannels | Permissions.ManageGuild))
        {
            await FollowupAsync(ModeratorGuard.AccessDeniedCard("модераторов с правом «Управление каналами»"));
            return;
        }

        var result = await bus.InvokeAsync<Result>(new LockUnlockChannel(
            GuildId.From(Context.Guild.Id),
            ChannelId.From(Context.Channel.Id),
            MemberId.From(Context.User.Id),
            Locked: false,
            reason));

        await FollowupAsync(result.IsSuccess
            ? EmbedTheme.SuccessCard("🔓 Канал открыт", $"Отправка сообщений в <#{Context.Channel.Id}> снова доступна.", ephemeral: true)
            : EmbedTheme.ErrorCard(result, "Ошибка разблокировки канала"));
    }

    [SlashCommand("summarize", "Сделать ИИ-саммари переписки в этом канале за последние часы")]
    public async Task SummarizeAsync(
        [SlashCommandParameter(Name = "hours", Description = "За сколько часов собрать сводку (от 1 до 48)")] int hours = 12)
    {
        if (Context.Guild is null)
        {
            await RespondAsync(InteractionCallback.Message(EmbedTheme.ErrorCard("Команда доступна только на сервере.")));
            return;
        }

        if (!CommandRateLimiter.TryAcquire(Context.User.Id, "ai", TimeSpan.FromSeconds(5), out var retrySec))
        {
            await RespondAsync(InteractionCallback.Message(EmbedTheme.ErrorCard($"Подождите {retrySec} сек. перед следующим саммари.")));
            return;
        }

        await RespondAsync(InteractionCallback.DeferredMessage());

        var channelName = (Context.Channel as IGuildChannel)?.Name ?? "chat";
        var result = await bus.InvokeAsync<Result<string>>(new SummarizeChannelMessages(
            GuildId.From(Context.Guild.Id),
            ChannelId.From(Context.Channel.Id),
            channelName,
            hours));

        await FollowupAsync(result.IsSuccess
            ? EmbedTheme.Card($"📝 ИИ-сводка чата за {Math.Clamp(hours, 1, 48)} ч.", result.Value, EmbedTheme.Cyan)
            : EmbedTheme.ErrorCard(result, "Ошибка генерации саммари", ephemeral: false));
    }
}

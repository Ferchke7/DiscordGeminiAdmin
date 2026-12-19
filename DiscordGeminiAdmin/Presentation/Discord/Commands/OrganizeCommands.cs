using System.Text;
using DiscordGeminiAdmin.Application.UseCases.Assistant.Ask;
using DiscordGeminiAdmin.Application.UseCases.Moderation.AdminActions;
using DiscordGeminiAdmin.Application.UseCases.Moderation.ChannelActions;
using DiscordGeminiAdmin.Application.UseCases.Structure.Analyze;
using DiscordGeminiAdmin.Domain.Structure;
using DiscordGeminiAdmin.Presentation.Discord.Components;
using DiscordGeminiAdmin.SharedKernel;
using FluentResults;
using NetCord;
using NetCord.Rest;
using NetCord.Services.ApplicationCommands;
using Wolverine;

namespace DiscordGeminiAdmin.Presentation.Discord.Commands;

/// <summary>
/// Команды ИИ-ассистента (/ask, /code, /history, /ai) и организации структуры сервера (/setup, /organize, /voice, /group, /channel, /role, /server).
/// </summary>
public sealed class OrganizeCommands(IMessageBus bus) : ApplicationCommandModule<ApplicationCommandContext>
{
    private static readonly TimeSpan AiCooldown = TimeSpan.FromSeconds(4);

    [SlashCommand("setup", "Поднять структуру сервера под тематику (категории, каналы с описаниями и роли)", DefaultGuildPermissions = Permissions.ManageGuild)]
    public async Task SetupAsync(
        [SlashCommandParameter(Name = "theme", Description = "Тематика и пожелания (например: IT-сообщество, бэкенд, созвоны)")] string theme,
        [SlashCommandParameter(Name = "reset", Description = "Очистить старые каналы и роли (потребует подтверждения кнопкой)")] bool reset = false)
    {
        if (Context.Guild is null)
        {
            await RespondAsync(InteractionCallback.Message(EmbedTheme.ErrorCard("Команда доступна только на сервере.")));
            return;
        }

        if (reset)
        {
            await RespondAsync(InteractionCallback.DeferredMessage(MessageFlags.Ephemeral));
            if (!await ModeratorGuard.IsOwnerOrAdministratorAsync(Context.User, Context.Guild, Context.Guild.Id, Context.Client.Rest))
            {
                await FollowupAsync(ModeratorGuard.AccessDeniedCard("владельца сервера или полного Администратора"));
                return;
            }

            await FollowupAsync(BuildResetConfirmationCard(Context.Guild.Id, Context.Channel.Id, Context.User.Id, theme));
            return;
        }

        await RespondAsync(InteractionCallback.DeferredMessage());

        if (!await ModeratorGuard.IsAdminAsync(Context.User, Context.Guild, Context.Guild.Id, Context.Client.Rest))
        {
            await FollowupAsync(ModeratorGuard.AccessDeniedCard("администраторов с правом «Управление сервером»"));
            return;
        }

        var goal = $"Подними и организуй сервер под тематику «{theme}»: создай удобные категории, текстовые каналы с подробными описаниями и правилами внутри каждого канала, голосовые комнаты для общения и базовые роли.";
        var result = await bus.InvokeAsync<Result<StructureProposal>>(new AnalyzeGuildStructure(
            GuildId.From(Context.Guild.Id),
            Goal: goal,
            FallbackChannelId: ChannelId.From(Context.Channel.Id),
            ApplyImmediately: true,
            NewTheme: theme,
            ResetExisting: false));

        if (result.IsFailed)
        {
            await FollowupAsync(EmbedTheme.ErrorCard(result, "Не удалось поднять структуру сервера", ephemeral: false));
            return;
        }

        await FollowupAsync(BuildAppliedStructureCard($"🚀 Сервер настроен под тематику: {theme}", result.Value));
    }

    [SlashCommand("reset-setup", "Безопасно очистить старые каналы/роли и пересобрать сервер с подтверждением", DefaultGuildPermissions = Permissions.Administrator)]
    public async Task ResetSetupAsync(
        [SlashCommandParameter(Name = "theme", Description = "Новая тематика (пусто — пересобрать по текущей тематике)")] string? theme = null)
    {
        if (Context.Guild is null)
        {
            await RespondAsync(InteractionCallback.Message(EmbedTheme.ErrorCard("Команда доступна только на сервере.")));
            return;
        }

        await RespondAsync(InteractionCallback.DeferredMessage(MessageFlags.Ephemeral));

        if (!await ModeratorGuard.IsOwnerOrAdministratorAsync(Context.User, Context.Guild, Context.Guild.Id, Context.Client.Rest))
        {
            await FollowupAsync(ModeratorGuard.AccessDeniedCard("владельца сервера или полного Администратора"));
            return;
        }

        await FollowupAsync(BuildResetConfirmationCard(Context.Guild.Id, Context.Channel.Id, Context.User.Id, theme));
    }

    [SlashCommand("organize", "Сгенерировать план улучшения каналов и ролей с кнопками одобрения", DefaultGuildPermissions = Permissions.ManageGuild)]
    public async Task OrganizePreviewAsync(
        [SlashCommandParameter(Name = "goal", Description = "Что добавить или улучшить в структуре сервера")] string goal)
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

        var result = await bus.InvokeAsync<Result<StructureProposal>>(new AnalyzeGuildStructure(
            GuildId.From(Context.Guild.Id),
            Goal: goal,
            FallbackChannelId: ChannelId.From(Context.Channel.Id),
            ApplyImmediately: false));

        if (result.IsFailed)
        {
            await FollowupAsync(EmbedTheme.ErrorCard(result, "Не удалось подготовить план структуры"));
            return;
        }

        await FollowupAsync(EmbedTheme.SuccessCard(
            "План структуры подготовлен",
            $"Предложение (`{result.Value.Changes.Count}` шагов) отправлено в канал модерации для просмотра и подтверждения кнопкой.",
            ephemeral: true));
    }

    [SlashCommand("ai", "ИИ-помощник: ответит на вопрос, разберёт код или найдёт детали в переписке")]
    public async Task AiAssistantAsync(
        [SlashCommandParameter(Name = "prompt", Description = "Ваш запрос к ИИ-помощнику")] string prompt)
    {
        if (Context.Guild is null)
        {
            await RespondAsync(InteractionCallback.Message(EmbedTheme.ErrorCard("Команда доступна только на сервере.")));
            return;
        }

        if (!CommandRateLimiter.TryAcquire(Context.User.Id, "ai", AiCooldown, out var retrySec))
        {
            await RespondAsync(InteractionCallback.Message(EmbedTheme.ErrorCard($"Подождите {retrySec} сек. перед следующим запросом к ИИ.")));
            return;
        }

        await RespondAsync(InteractionCallback.DeferredMessage());

        var result = await bus.InvokeAsync<Result<string>>(new AskAssistant(
            GuildId.From(Context.Guild.Id),
            Prompt: prompt,
            ChannelId: ChannelId.From(Context.Channel.Id)));

        await FollowupAsync(result.IsSuccess
            ? EmbedTheme.Card("🤖 Ответ Code-Guru AI", result.Value, EmbedTheme.Purple)
            : EmbedTheme.ErrorCard(result, "Ошибка запроса к ИИ", ephemeral: false));
    }

    [SlashCommand("code", "Попросить ИИ написать код, решить задачу или разобрать баг")]
    public async Task CodeAsync(
        [SlashCommandParameter(Name = "task", Description = "Что нужно написать или исправить")] string task,
        [SlashCommandParameter(Name = "language", Description = "Язык программирования (C#, Python, TypeScript, Go, SQL и др.)")] string? language = null)
    {
        if (Context.Guild is null)
        {
            await RespondAsync(InteractionCallback.Message(EmbedTheme.ErrorCard("Команда доступна только на сервере.")));
            return;
        }

        if (!CommandRateLimiter.TryAcquire(Context.User.Id, "ai", AiCooldown, out var retrySec))
        {
            await RespondAsync(InteractionCallback.Message(EmbedTheme.ErrorCard($"Подождите {retrySec} сек. перед следующим запросом.")));
            return;
        }

        await RespondAsync(InteractionCallback.DeferredMessage());

        var langPart = string.IsNullOrWhiteSpace(language) ? string.Empty : $" (язык: {language})";
        var prompt = $"Напиши чистый, рабочий код с кратким объяснением{langPart}: {task}";

        var result = await bus.InvokeAsync<Result<string>>(new AskAssistant(
            GuildId.From(Context.Guild.Id),
            Prompt: prompt,
            IncludeKnowledge: false));

        await FollowupAsync(result.IsSuccess
            ? EmbedTheme.Card($"💻 Код и решение{(string.IsNullOrWhiteSpace(language) ? string.Empty : $" ({language})")}", result.Value, EmbedTheme.Purple)
            : EmbedTheme.ErrorCard(result, "Ошибка генерации кода", ephemeral: false));
    }

    [SlashCommand("ask", "Задать вопрос ИИ с учётом правил и базы знаний сервера (RAG pgvector)")]
    public async Task AskAsync(
        [SlashCommandParameter(Name = "question", Description = "Ваш вопрос по серверу, правилам или технологиям")] string question)
    {
        if (Context.Guild is null)
        {
            await RespondAsync(InteractionCallback.Message(EmbedTheme.ErrorCard("Команда доступна только на сервере.")));
            return;
        }

        if (!CommandRateLimiter.TryAcquire(Context.User.Id, "ai", AiCooldown, out var retrySec))
        {
            await RespondAsync(InteractionCallback.Message(EmbedTheme.ErrorCard($"Подождите {retrySec} сек. перед следующим вопросом.")));
            return;
        }

        await RespondAsync(InteractionCallback.DeferredMessage());

        var result = await bus.InvokeAsync<Result<string>>(new AskAssistant(
            GuildId.From(Context.Guild.Id),
            Prompt: question,
            IncludeKnowledge: true));

        await FollowupAsync(result.IsSuccess
            ? EmbedTheme.Card($"🧠 Ответ ИИ: {EmbedTheme.Truncate(question, 80)}", result.Value, EmbedTheme.Primary)
            : EmbedTheme.ErrorCard(result, "Ошибка ответа ИИ", ephemeral: false));
    }

    [SlashCommand("history", "Найти сообщение/тему в истории этого чата или сделать сводку переписки")]
    public async Task HistoryAsync(
        [SlashCommandParameter(Name = "query", Description = "Что найти в истории чата (пусто — общая сводка переписки)")] string? query = null)
    {
        if (Context.Guild is null)
        {
            await RespondAsync(InteractionCallback.Message(EmbedTheme.ErrorCard("Команда доступна только на сервере.")));
            return;
        }

        if (!CommandRateLimiter.TryAcquire(Context.User.Id, "ai", AiCooldown, out var retrySec))
        {
            await RespondAsync(InteractionCallback.Message(EmbedTheme.ErrorCard($"Подождите {retrySec} сек. перед следующим запросом.")));
            return;
        }

        await RespondAsync(InteractionCallback.DeferredMessage());

        var goal = string.IsNullOrWhiteSpace(query)
            ? "Проанализируй историю сообщений этого канала (<channel_history>) и сделай краткую, понятную сводку: о чём общались участники, какие вопросы и выводы были."
            : $"Найди в истории сообщений этого канала (<channel_history>) информацию по запросу: «{query}». Укажи, кто, когда и что именно писал.";

        var result = await bus.InvokeAsync<Result<string>>(new AskAssistant(
            GuildId.From(Context.Guild.Id),
            Prompt: goal,
            ChannelId: ChannelId.From(Context.Channel.Id),
            IncludeChannelHistory: true,
            IncludeKnowledge: false));

        await FollowupAsync(result.IsSuccess
            ? EmbedTheme.Card(
                string.IsNullOrWhiteSpace(query) ? "📜 Сводка истории чата" : $"🔍 Поиск по истории: {EmbedTheme.Truncate(query, 70)}",
                result.Value,
                EmbedTheme.Cyan)
            : EmbedTheme.ErrorCard(result, "Ошибка поиска по истории", ephemeral: false));
    }

    [SlashCommand("voice", "Создать голосовой канал в нужной категории", DefaultGuildPermissions = Permissions.ManageChannels)]
    public async Task CreateVoiceAsync(
        [SlashCommandParameter(Name = "name", Description = "Название голосового канала (например: 🎙️ Общий созвон)")] string name,
        [SlashCommandParameter(Name = "group", Description = "Название категории (если нет — создастся автоматически)")] string? group = "🔊 Голосовые каналы")
    {
        if (Context.Guild is null)
        {
            await RespondAsync(InteractionCallback.Message(EmbedTheme.ErrorCard("Команда доступна только на сервере.")));
            return;
        }

        await RespondAsync(InteractionCallback.DeferredMessage());

        if (!await ModeratorGuard.HasGuildPermissionsAsync(Context.User, Context.Guild, Context.Guild.Id, Context.Client.Rest, Permissions.ManageChannels | Permissions.ManageGuild))
        {
            await FollowupAsync(ModeratorGuard.AccessDeniedCard("модераторов с правом «Управление каналами»"));
            return;
        }

        var result = await bus.InvokeAsync<Result<ChannelId>>(new CreateServerChannel(
            GuildId.From(Context.Guild.Id),
            MemberId.From(Context.User.Id),
            name,
            group,
            Topic: null,
            IsVoice: true));

        await FollowupAsync(result.IsSuccess
            ? EmbedTheme.SuccessCard(
                "🔊 Голосовой канал создан",
                $"Создан голосовой канал <#{result.Value.Value}>{(string.IsNullOrWhiteSpace(group) ? string.Empty : $" в группе **`{group}`**")}.")
            : EmbedTheme.ErrorCard(result, "Ошибка создания голосового канала", ephemeral: false));
    }

    [SlashCommand("group", "Создать группу (категорию) и сразу добавить в неё каналы", DefaultGuildPermissions = Permissions.ManageChannels)]
    public async Task CreateGroupAsync(
        [SlashCommandParameter(Name = "name", Description = "Название новой категории (например: 💻 Разработка)")] string name,
        [SlashCommandParameter(Name = "text-channels", Description = "Текстовые каналы через запятую")] string? textChannels = null,
        [SlashCommandParameter(Name = "voice-channels", Description = "Голосовые каналы через запятую")] string? voiceChannels = null)
    {
        if (Context.Guild is null)
        {
            await RespondAsync(InteractionCallback.Message(EmbedTheme.ErrorCard("Команда доступна только на сервере.")));
            return;
        }

        await RespondAsync(InteractionCallback.DeferredMessage());

        if (!await ModeratorGuard.HasGuildPermissionsAsync(Context.User, Context.Guild, Context.Guild.Id, Context.Client.Rest, Permissions.ManageChannels | Permissions.ManageGuild))
        {
            await FollowupAsync(ModeratorGuard.AccessDeniedCard("модераторов с правом «Управление каналами»"));
            return;
        }

        var result = await bus.InvokeAsync<Result<int>>(new CreateServerGroup(
            GuildId.From(Context.Guild.Id),
            name,
            textChannels,
            voiceChannels));

        await FollowupAsync(result.IsSuccess
            ? EmbedTheme.SuccessCard(
                $"📁 Группа «{name}» создана",
                $"Успешно создана группа **`{name}`**"
                + (string.IsNullOrWhiteSpace(textChannels) ? string.Empty : $"\n💬 **Текстовые:** `{textChannels}`")
                + (string.IsNullOrWhiteSpace(voiceChannels) ? string.Empty : $"\n🔊 **Голосовые:** `{voiceChannels}`"))
            : EmbedTheme.ErrorCard(result, "Ошибка создания группы каналов", ephemeral: false));
    }

    [SlashCommand("channel", "Создать текстовый канал в нужной группе", DefaultGuildPermissions = Permissions.ManageChannels)]
    public async Task CreateTextChannelAsync(
        [SlashCommandParameter(Name = "name", Description = "Название текстового канала (например: новости)")] string name,
        [SlashCommandParameter(Name = "group", Description = "Название категории (если нет — создастся автоматически)")] string? group = null,
        [SlashCommandParameter(Name = "topic", Description = "Описание канала")] string? topic = null)
    {
        if (Context.Guild is null)
        {
            await RespondAsync(InteractionCallback.Message(EmbedTheme.ErrorCard("Команда доступна только на сервере.")));
            return;
        }

        await RespondAsync(InteractionCallback.DeferredMessage());

        if (!await ModeratorGuard.HasGuildPermissionsAsync(Context.User, Context.Guild, Context.Guild.Id, Context.Client.Rest, Permissions.ManageChannels | Permissions.ManageGuild))
        {
            await FollowupAsync(ModeratorGuard.AccessDeniedCard("модераторов с правом «Управление каналами»"));
            return;
        }

        var result = await bus.InvokeAsync<Result<ChannelId>>(new CreateServerChannel(
            GuildId.From(Context.Guild.Id),
            MemberId.From(Context.User.Id),
            name,
            group,
            topic,
            IsVoice: false));

        await FollowupAsync(result.IsSuccess
            ? EmbedTheme.SuccessCard(
                "💬 Текстовый канал создан",
                $"Создан канал <#{result.Value.Value}>{(string.IsNullOrWhiteSpace(group) ? string.Empty : $" в группе **`{group}`**")}.")
            : EmbedTheme.ErrorCard(result, "Ошибка создания текстового канала", ephemeral: false));
    }

    [SlashCommand("role", "Создать новую роль на сервере (и по желанию сразу выдать участнику)", DefaultGuildPermissions = Permissions.ManageRoles)]
    public async Task CreateOrAssignRoleAsync(
        [SlashCommandParameter(Name = "name", Description = "Название роли (например: Разработчик)")] string name,
        [SlashCommandParameter(Name = "user", Description = "Участник, которому сразу выдать эту роль")] User? user = null)
    {
        if (Context.Guild is null)
        {
            await RespondAsync(InteractionCallback.Message(EmbedTheme.ErrorCard("Команда доступна только на сервере.")));
            return;
        }

        await RespondAsync(InteractionCallback.DeferredMessage());

        if (!await ModeratorGuard.HasGuildPermissionsAsync(Context.User, Context.Guild, Context.Guild.Id, Context.Client.Rest, Permissions.ManageRoles | Permissions.ManageGuild))
        {
            await FollowupAsync(ModeratorGuard.AccessDeniedCard("администраторов с правом «Управление ролями»"));
            return;
        }

        var result = await bus.InvokeAsync<Result<ulong>>(new CreateOrAssignServerRole(
            GuildId.From(Context.Guild.Id),
            name,
            user is not null ? MemberId.From(user.Id) : null,
            ModeratorId: MemberId.From(Context.User.Id)));

        if (result.IsFailed)
        {
            await FollowupAsync(EmbedTheme.ErrorCard(result, "Ошибка создания или выдачи роли", ephemeral: false));
            return;
        }

        var desc = user is not null
            ? $"Роль <@&{result.Value}> готова и выдана участнику <@{user.Id}>."
            : $"Роль <@&{result.Value}> успешно создана на сервере.";

        await FollowupAsync(EmbedTheme.SuccessCard("🎭 Роль готова", desc));
    }

    [SlashCommand("server", "Показать текущую структуру сервера: категории, каналы, роли и базу знаний")]
    public async Task ServerOverviewAsync()
    {
        if (Context.Guild is null)
        {
            await RespondAsync(InteractionCallback.Message(EmbedTheme.ErrorCard("Команда доступна только на сервере.")));
            return;
        }

        await RespondAsync(InteractionCallback.DeferredMessage());

        var result = await bus.InvokeAsync<Result<GuildDashboardReport>>(
            new GetGuildDashboard(GuildId.From(Context.Guild.Id)));

        if (result.IsFailed)
        {
            await FollowupAsync(EmbedTheme.ErrorCard(result, ephemeral: false));
            return;
        }

        var d = result.Value;
        var textChannels = d.Structure?.Channels.Where(c => !c.IsVoice).Select(c => $"#{c.Name}").ToList() ?? [];
        var voiceChannels = d.Structure?.Channels.Where(c => c.IsVoice).Select(c => $"🔊 {c.Name}").ToList() ?? [];
        var categories = d.Structure?.Categories ?? [];
        var roles = d.Structure?.Roles ?? [];

        await FollowupAsync(EmbedTheme.Card(
            $"📊 Сервер: {d.Structure?.GuildName ?? Context.Guild.Name}",
            $"**Тематика:** `{d.Profile?.Theme.Value ?? "Не задана (вызовите /setup)"}`\n**Документов в RAG базе знаний:** `{d.RulesCount}` • **Режим авто-бана:** `{(d.Profile?.ModerationPolicy.DryRun ?? true ? "Dry-Run (тест)" : "Активен")}`",
            EmbedTheme.Primary,
            [
                new EmbedFieldProperties
                {
                    Name = $"📁 Группы ({categories.Count})",
                    Value = categories.Count > 0 ? string.Join(", ", categories.Take(15).Select(c => $"`{c}`")) : "`нет групп`",
                    Inline = false
                },
                new EmbedFieldProperties
                {
                    Name = $"🔊 Голосовые каналы ({voiceChannels.Count})",
                    Value = voiceChannels.Count > 0 ? string.Join(", ", voiceChannels.Take(15).Select(c => $"`{c}`")) : "`нет голосовых`",
                    Inline = false
                },
                new EmbedFieldProperties
                {
                    Name = $"💬 Текстовые каналы ({textChannels.Count})",
                    Value = textChannels.Count > 0 ? string.Join(", ", textChannels.Take(20).Select(c => $"`{c}`")) : "`нет каналов`",
                    Inline = false
                },
                new EmbedFieldProperties
                {
                    Name = $"🎭 Роли ({roles.Count})",
                    Value = roles.Count > 0 ? string.Join(", ", roles.Take(15).Select(r => $"`{r}`")) : "`нет ролей`",
                    Inline = false
                }
            ]));
    }

    internal static InteractionMessageProperties BuildResetConfirmationCard(
        ulong guildId,
        ulong channelId,
        ulong userId,
        string? theme,
        bool ephemeral = true)
    {
        var pending = ResetConfirmationStore.Create(guildId, channelId, userId, theme);
        var themeInfo = pending.Theme is not null ? $"\n**Новая тематика:** `{pending.Theme}`" : string.Empty;

        var row = new ActionRowProperties([
            new ButtonProperties($"reset-confirm:{pending.Id}", "⚠️ Да, удалить всё и пересобрать", ButtonStyle.Danger),
            new ButtonProperties($"reset-cancel:{pending.Id}", "Отмена", ButtonStyle.Secondary)
        ]);

        return EmbedTheme.Card(
            "⚠️ Подтверждение полного сброса сервера",
            $"Вы собираетесь **удалить существующие текстовые/голосовые каналы, категории и обычные роли** и заново собрать сервер.{themeInfo}\n\n🛡️ **Защита от сбоев:** ИИ сначала подготовит и проверит новый план, и если Gemini недоступен — ни один старый канал не пострадает.\n⏱️ Кнопка действует **60 секунд**.",
            EmbedTheme.Danger,
            components: [row],
            ephemeral: ephemeral);
    }

    internal static InteractionMessageProperties BuildAppliedStructureCard(string title, StructureProposal proposal)
    {
        if (proposal.Changes.Count == 0)
        {
            return EmbedTheme.Card(
                title,
                EmbedTheme.Truncate(proposal.Summary, 3900),
                EmbedTheme.Purple);
        }

        var sb = new StringBuilder();
        sb.AppendLine(EmbedTheme.Truncate(proposal.Summary, 1600));
        sb.AppendLine();
        sb.AppendLine($"**Выполнено действий на сервере (`{proposal.Changes.Count}`):**");

        foreach (var change in proposal.Changes.Take(20))
        {
            var icon = change.Kind switch
            {
                ProposedChangeKind.CreateCategory => "📁 Группа:",
                ProposedChangeKind.CreateVoiceChannel => "🔊 Голосовой:",
                ProposedChangeKind.CreateTextChannel => "💬 Канал:",
                ProposedChangeKind.CreateRole => "🎭 Роль:",
                ProposedChangeKind.RenameChannel => "✏️ Переименован:",
                ProposedChangeKind.UpdateChannelTopic => "📝 Описание:",
                _ => "•"
            };
            var groupInfo = !string.IsNullOrWhiteSpace(change.ParentCategory)
                ? $" _(в `{EmbedTheme.Truncate(change.ParentCategory, 45)}`)_"
                : string.Empty;
            sb.AppendLine($"{icon} **`{EmbedTheme.Truncate(change.TargetName, 60)}`**{groupInfo}");
        }

        return EmbedTheme.Card(
            title,
            EmbedTheme.Truncate(sb.ToString(), 3900),
            EmbedTheme.Success);
    }
}

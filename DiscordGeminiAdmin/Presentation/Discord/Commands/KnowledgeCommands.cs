using System.Text;
using DiscordGeminiAdmin.Application.UseCases.Knowledge.IndexDocument;
using DiscordGeminiAdmin.Application.UseCases.Knowledge.Manage;
using DiscordGeminiAdmin.Application.UseCases.Knowledge.ReindexGuild;
using DiscordGeminiAdmin.Domain.Knowledge;
using DiscordGeminiAdmin.Presentation.Discord.Components;
using DiscordGeminiAdmin.SharedKernel;
using FluentResults;
using NetCord;
using NetCord.Rest;
using NetCord.Services.ApplicationCommands;
using Wolverine;

namespace DiscordGeminiAdmin.Presentation.Discord.Commands;

/// <summary>
/// Управление векторной базой знаний сервера (PostgreSQL + pgvector) для ИИ-модерации и ответов /ask.
/// </summary>
public sealed class KnowledgeCommands(IMessageBus bus) : ApplicationCommandModule<ApplicationCommandContext>
{
    [SlashCommand("kb-add", "Добавить или обновить правило/FAQ в векторную базу знаний RAG сервера", DefaultGuildPermissions = Permissions.ManageGuild)]
    public async Task AddRuleAsync(
        [SlashCommandParameter(Name = "code", Description = "Код правила (например: rules#1, spam, faq#voice)")] string code,
        [SlashCommandParameter(Name = "title", Description = "Краткий заголовок правила или раздела")] string title,
        [SlashCommandParameter(Name = "content", Description = "Текст правила или статьи базы знаний")] string content,
        [SlashCommandParameter(Name = "type", Description = "Тип документа: rules (правило) или faq (справка)")] string type = "rules")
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

        var sourceType = type.Equals("faq", StringComparison.OrdinalIgnoreCase)
            ? KnowledgeSourceType.ChannelGuide
            : KnowledgeSourceType.Rules;

        var result = await bus.InvokeAsync<Result<IndexDocumentResult>>(new IndexDocument(
            GuildId.From(Context.Guild.Id),
            code.Trim(),
            sourceType,
            title.Trim(),
            content.Trim()));

        if (result.IsFailed)
        {
            await FollowupAsync(EmbedTheme.ErrorCard(result, "Ошибка индексации документа"));
            return;
        }

        var msg = result.Value.WasSkippedUnchanged
            ? $"Документ **`{code}`** не изменился (SHA-256 совпал) — пересчёт эмбеддингов не потребовался."
            : $"Документ **`{code}`** ({title}) проиндексирован в `pgvector` (чанков: **`{result.Value.ChunksIndexed}`**). ИИ-модератор и `/ask` уже используют его!";

        await FollowupAsync(EmbedTheme.SuccessCard("📚 База знаний обновлена", msg, ephemeral: true));
    }

    [SlashCommand("kb-list", "Показать все правила, статьи и прецеденты в базе знаний RAG сервера", DefaultGuildPermissions = Permissions.ModerateUsers)]
    public async Task ListRulesAsync()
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

        var result = await bus.InvokeAsync<Result<IReadOnlyList<KnowledgeDocument>>>(
            new ListKnowledgeDocuments(GuildId.From(Context.Guild.Id)));

        if (result.IsFailed)
        {
            await FollowupAsync(EmbedTheme.ErrorCard(result));
            return;
        }

        if (result.Value.Count == 0)
        {
            await FollowupAsync(EmbedTheme.Card(
                "📚 База знаний пуста",
                "На сервере пока нет проиндексированных правил. Добавьте первое правило через `/kb-add` (например, `code: rules#1`, `title: Анти-спам`), чтобы включить точную ИИ-модерацию!",
                EmbedTheme.Secondary,
                ephemeral: true));
            return;
        }

        var sb = new StringBuilder();
        foreach (var doc in result.Value.Take(25))
        {
            var badge = doc.SourceType switch
            {
                KnowledgeSourceType.Rules => "📜 Правило",
                KnowledgeSourceType.Precedent => "⚖️ Прецедент",
                _ => "📘 Справка"
            };
            sb.AppendLine($"• **`{doc.RuleCode.Value}`** ({badge}) — {EmbedTheme.Truncate(doc.Title, 80)}");
        }

        await FollowupAsync(EmbedTheme.Card(
            $"📚 Документы базы знаний ({result.Value.Count})",
            sb.ToString(),
            EmbedTheme.Primary,
            ephemeral: true));
    }

    [SlashCommand("kb-delete", "Удалить правило или документ из базы знаний RAG по его коду", DefaultGuildPermissions = Permissions.ManageGuild)]
    public async Task DeleteRuleAsync(
        [SlashCommandParameter(Name = "code", Description = "Код документа для удаления (из /kb-list)")] string code)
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

        var result = await bus.InvokeAsync<Result>(new DeleteKnowledgeDocument(GuildId.From(Context.Guild.Id), code));
        await FollowupAsync(result.IsSuccess
            ? EmbedTheme.SuccessCard("🗑️ Документ удалён", $"Правило **`{code}`** и его векторные чанки удалены из базы знаний.", ephemeral: true)
            : EmbedTheme.ErrorCard(result, "Удаление документа"));
    }

    [SlashCommand("kb-reindex", "Пересчитать векторные эмбеддинги всех правил сервера", DefaultGuildPermissions = Permissions.ManageGuild)]
    public async Task ReindexAsync()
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

        var result = await bus.InvokeAsync<Result<int>>(new ReindexGuild(GuildId.From(Context.Guild.Id)));
        await FollowupAsync(result.IsSuccess
            ? EmbedTheme.SuccessCard("🔄 Переиндексация завершена", $"Успешно переиндексировано чанков в `pgvector`: **`{result.Value}`**.", ephemeral: true)
            : EmbedTheme.ErrorCard(result, "Ошибка переиндексации"));
    }
}

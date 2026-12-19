using DiscordGeminiAdmin.Application.UseCases.Moderation.Ban;
using DiscordGeminiAdmin.Application.UseCases.Moderation.Dismiss;
using DiscordGeminiAdmin.Application.UseCases.Moderation.Kick;
using DiscordGeminiAdmin.Application.UseCases.Moderation.RevertBan;
using DiscordGeminiAdmin.Application.UseCases.Moderation.Timeout;
using DiscordGeminiAdmin.Domain.Moderation;
using DiscordGeminiAdmin.SharedKernel;
using FluentResults;
using NetCord;
using NetCord.Rest;
using NetCord.Services.ComponentInteractions;
using Wolverine;

namespace DiscordGeminiAdmin.Presentation.Discord.Components;

/// <summary>Обработчики кнопок часового дайджеста, сканирования и карточки авто-бана.</summary>
public sealed class DigestButtons(IMessageBus bus) : ComponentInteractionModule<ButtonInteractionContext>
{
    private async ValueTask<GuildId?> AuthorizeAndDeferAsync(Permissions required)
    {
        if (Context.Guild is null)
        {
            await RespondAsync(InteractionCallback.Message(EmbedTheme.ErrorCard("Доступно только на сервере.")));
            return null;
        }

        await RespondAsync(InteractionCallback.DeferredMessage(MessageFlags.Ephemeral));

        if (!await ModeratorGuard.HasGuildPermissionsAsync(Context.User, Context.Guild, Context.Guild.Id, Context.Client.Rest, required))
        {
            await FollowupAsync(ModeratorGuard.AccessDeniedCard("модераторов с соответствующим правом"));
            return null;
        }

        return GuildId.From(Context.Guild.Id);
    }

    [ComponentInteraction("ban")]
    public async Task BanAsync(Guid caseId)
    {
        var guildId = await AuthorizeAndDeferAsync(Permissions.BanUsers | Permissions.ManageGuild);
        if (guildId is null) return;

        var result = await bus.InvokeAsync<Result>(new BanMember(caseId, BanSource.Moderator, guildId.Value));
        await FollowupAsync(Reply(result, "Участник забанен", "Кейс закрыт, а прецедент нарушения сохранён в векторную базу RAG."));
    }

    [ComponentInteraction("kick")]
    public async Task KickAsync(Guid caseId)
    {
        var guildId = await AuthorizeAndDeferAsync(Permissions.KickUsers | Permissions.BanUsers | Permissions.ManageGuild);
        if (guildId is null) return;

        var result = await bus.InvokeAsync<Result>(new KickMember(caseId, guildId.Value));
        await FollowupAsync(Reply(result, "Участник кикнут", "Участник исключён с сервера по решению модератора."));
    }

    [ComponentInteraction("timeout")]
    public async Task TimeoutAsync(Guid caseId)
    {
        var guildId = await AuthorizeAndDeferAsync(Permissions.ModerateUsers | Permissions.BanUsers | Permissions.ManageGuild);
        if (guildId is null) return;

        var result = await bus.InvokeAsync<Result>(new TimeoutMember(caseId, TimeSpan.FromHours(1), guildId.Value));
        await FollowupAsync(Reply(result, "Выдан таймаут на 1 час", "Участник временно переведён в режим чтения."));
    }

    [ComponentInteraction("dismiss")]
    public async Task DismissAsync(Guid caseId)
    {
        var guildId = await AuthorizeAndDeferAsync(ModeratorGuard.AnyModeratorPermissions);
        if (guildId is null) return;

        var result = await bus.InvokeAsync<Result>(new DismissCase(caseId, guildId.Value));
        await FollowupAsync(Reply(result, "Кейс отклонён (Игнор)", "Ложное срабатывание записано в RAG — ИИ учтёт это при следующих проверках."));
    }

    [ComponentInteraction("unban")]
    public async Task UnbanAsync(Guid caseId)
    {
        var guildId = await AuthorizeAndDeferAsync(Permissions.BanUsers | Permissions.ManageGuild);
        if (guildId is null) return;

        var result = await bus.InvokeAsync<Result>(new RevertBan(caseId, guildId.Value));
        await FollowupAsync(Reply(result, "Бан снят", "Пользователь разблокирован, а отмена бана сохранена в прецеденты RAG."));
    }

    private static InteractionMessageProperties Reply(Result result, string title, string okText) =>
        result.IsSuccess
            ? EmbedTheme.SuccessCard(title, okText, ephemeral: true)
            : EmbedTheme.ErrorCard(result, title, ephemeral: true);
}

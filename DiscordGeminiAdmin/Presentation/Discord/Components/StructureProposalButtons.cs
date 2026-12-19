using System.Text;
using DiscordGeminiAdmin.Application.UseCases.Structure.Analyze;
using DiscordGeminiAdmin.Application.UseCases.Structure.Approve;
using DiscordGeminiAdmin.Application.UseCases.Structure.Reject;
using DiscordGeminiAdmin.Domain.Structure;
using DiscordGeminiAdmin.Presentation.Discord.Commands;
using DiscordGeminiAdmin.SharedKernel;
using FluentResults;
using NetCord;
using NetCord.Rest;
using NetCord.Services.ComponentInteractions;
using Wolverine;

namespace DiscordGeminiAdmin.Presentation.Discord.Components;

/// <summary>Кнопки одобрения/отклонения плана структуры, двухэтапного сброса сервера, голосований и справки.</summary>
public sealed class StructureProposalButtons(IMessageBus bus) : ComponentInteractionModule<ButtonInteractionContext>
{
    [ComponentInteraction("proposal-approve")]
    public async Task ApproveAsync(Guid proposalId)
    {
        if (Context.Guild is null)
        {
            await RespondAsync(InteractionCallback.Message(EmbedTheme.ErrorCard("Доступно только на сервере.")));
            return;
        }

        await RespondAsync(InteractionCallback.DeferredMessage(MessageFlags.Ephemeral));

        if (!await ModeratorGuard.IsAdminAsync(Context.User, Context.Guild, Context.Guild.Id, Context.Client.Rest))
        {
            await FollowupAsync(ModeratorGuard.AccessDeniedCard("администраторов с правом «Управление сервером»"));
            return;
        }

        var result = await bus.InvokeAsync<Result>(new ApproveProposal(proposalId, GuildId.From(Context.Guild.Id)));
        await FollowupAsync(result.IsSuccess
            ? EmbedTheme.SuccessCard(
                "План структуры применён",
                "Категории, каналы и роли сервера успешно обновлены по утверждённому плану.",
                ephemeral: true)
            : EmbedTheme.ErrorCard(result, "Ошибка применения плана", ephemeral: true));
    }

    [ComponentInteraction("proposal-reject")]
    public async Task RejectAsync(Guid proposalId)
    {
        if (Context.Guild is null)
        {
            await RespondAsync(InteractionCallback.Message(EmbedTheme.ErrorCard("Доступно только на сервере.")));
            return;
        }

        await RespondAsync(InteractionCallback.DeferredMessage(MessageFlags.Ephemeral));

        if (!await ModeratorGuard.IsAdminAsync(Context.User, Context.Guild, Context.Guild.Id, Context.Client.Rest))
        {
            await FollowupAsync(ModeratorGuard.AccessDeniedCard("администраторов с правом «Управление сервером»"));
            return;
        }

        var result = await bus.InvokeAsync<Result>(new RejectProposal(proposalId, GuildId.From(Context.Guild.Id)));
        await FollowupAsync(result.IsSuccess
            ? EmbedTheme.Card("✖️ План структуры отклонён", "Изменения не были применены к серверу.", EmbedTheme.Warning, ephemeral: true)
            : EmbedTheme.ErrorCard(result, "Ошибка отклонения плана", ephemeral: true));
    }

    [ComponentInteraction("reset-confirm")]
    public async Task ConfirmResetSetupAsync(Guid token)
    {
        if (Context.Guild is null)
        {
            await RespondAsync(InteractionCallback.Message(EmbedTheme.ErrorCard("Доступно только на сервере.")));
            return;
        }

        await RespondAsync(InteractionCallback.DeferredMessage());

        if (!await ModeratorGuard.IsOwnerOrAdministratorAsync(Context.User, Context.Guild, Context.Guild.Id, Context.Client.Rest))
        {
            await FollowupAsync(ModeratorGuard.AccessDeniedCard("владельца сервера или полного Администратора"));
            return;
        }

        if (!ResetConfirmationStore.TryConsume(token, Context.Guild.Id, Context.User.Id, out var pending) || pending is null)
        {
            await FollowupAsync(EmbedTheme.ErrorCard("Запрос на сброс сервера истёк (60 сек.) или был открыт другим администратором."));
            return;
        }

        var goal = pending.Theme is not null
            ? $"Полностью пересобери сервер с нуля под тематику «{pending.Theme}»: создай категории, текстовые каналы с подробными правилами и описаниями внутри каждого канала, голосовые комнаты и роли."
            : "Полностью пересобери сервер с нуля под его тематику: создай категории, текстовые каналы с подробными правилами и описаниями внутри каждого канала, голосовые комнаты и роли.";

        var result = await bus.InvokeAsync<Result<StructureProposal>>(new AnalyzeGuildStructure(
            GuildId.From(pending.GuildId),
            Goal: goal,
            FallbackChannelId: ChannelId.From(pending.ChannelId),
            ApplyImmediately: true,
            NewTheme: pending.Theme,
            ResetExisting: true));

        if (result.IsFailed)
        {
            await FollowupAsync(EmbedTheme.ErrorCard(result, "Сброс отменён: старые каналы сохранены", ephemeral: false));
            return;
        }

        await FollowupAsync(OrganizeCommands.BuildAppliedStructureCard(
            $"🔄 Сервер безопасно очищен и пересобран{(pending.Theme is not null ? $": {pending.Theme}" : string.Empty)}",
            result.Value));
    }

    [ComponentInteraction("reset-cancel")]
    public Task CancelResetSetupAsync(Guid token)
    {
        var cancelled = ResetConfirmationStore.Cancel(token, Context.User.Id);
        return RespondAsync(InteractionCallback.Message(cancelled
            ? EmbedTheme.Card("✋ Сброс сервера отменён", "Все существующие каналы, группы и роли остались без изменений.", EmbedTheme.Secondary, ephemeral: true)
            : EmbedTheme.ErrorCard("Подтверждение уже неактивно или создано другим пользователем.")));
    }

    [ComponentInteraction("help-tab")]
    public Task SwitchHelpTabAsync(string section)
    {
        var card = HelpSectionBuilder.BuildMessage(section, ephemeral: true);
        return RespondAsync(InteractionCallback.ModifyMessage(opts =>
        {
            opts.Embeds = card.Embeds;
            opts.Components = card.Components;
        }));
    }

    [ComponentInteraction("poll-vote")]
    public async Task VotePollAsync(Guid pollId, int optionIndex)
    {
        if (Context.Guild is null)
        {
            await RespondAsync(InteractionCallback.Message(EmbedTheme.ErrorCard("Доступно только на сервере.")));
            return;
        }

        var poll = LivePollStore.Get(pollId, Context.Guild.Id);
        if (poll is null || optionIndex < 0 || optionIndex >= poll.Options.Count)
        {
            await RespondAsync(InteractionCallback.Message(EmbedTheme.ErrorCard("Это голосование уже завершено или не найдено.")));
            return;
        }

        poll.VotesByUser[Context.User.Id] = optionIndex;
        var updatedCard = InfoCommands.BuildPollMessage(poll);

        await RespondAsync(InteractionCallback.ModifyMessage(opts =>
        {
            opts.Embeds = updatedCard.Embeds;
            opts.Components = updatedCard.Components;
        }));
    }
}

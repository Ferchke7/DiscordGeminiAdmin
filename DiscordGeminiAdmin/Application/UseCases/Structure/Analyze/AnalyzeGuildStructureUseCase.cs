using DiscordGeminiAdmin.Application.Dependencies.Ai;
using DiscordGeminiAdmin.Application.Dependencies.Discord;
using DiscordGeminiAdmin.Application.Dependencies.Knowledge;
using DiscordGeminiAdmin.Application.Dependencies.Persistence;
using DiscordGeminiAdmin.Domain.Guilds;
using DiscordGeminiAdmin.Domain.Guilds.Repositories;
using DiscordGeminiAdmin.Domain.Moderation;
using DiscordGeminiAdmin.Domain.Structure;
using DiscordGeminiAdmin.Domain.Structure.Repositories;
using DiscordGeminiAdmin.SharedKernel;
using FluentResults;

namespace DiscordGeminiAdmin.Application.UseCases.Structure.Analyze;

public sealed record AnalyzeGuildStructure(
    GuildId GuildId,
    string? Goal,
    ChannelId? FallbackChannelId = null,
    bool ApplyImmediately = false,
    string? NewTheme = null,
    bool IncludeChannelHistory = false,
    bool ResetExisting = false);

public static class AnalyzeGuildStructureUseCase
{
    public static async ValueTask<Result<StructureProposal>> Handle(
        AnalyzeGuildStructure command,
        IUnitOfWork unitOfWork,
        IGuildProfileRepository guilds,
        IStructureProposalRepository proposals,
        IGuildGateway gateway,
        IKnowledgeIndex knowledgeIndex,
        IStructureAdvisorAi advisorAi,
        IDiscordNotifier notifier,
        ModerationPolicy defaultPolicy,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var profile = await guilds.GetByGuildIdAsync(command.GuildId, cancellationToken);
        if (profile is null && command.FallbackChannelId is null)
            return Result.Fail(GuildErrors.NotConfigured());

        var structureSnapshot = await gateway.GetGuildStructureAsync(command.GuildId, cancellationToken);
        if (structureSnapshot.IsFailed)
            return structureSnapshot.ToResult();

        var theme = !string.IsNullOrWhiteSpace(command.NewTheme)
            ? command.NewTheme.Trim()
            : profile?.Theme.Value ?? command.Goal ?? "Современное IT и Discord-сообщество";

        var effectiveSnapshot = command.ResetExisting
            ? new GuildStructureSnapshot(command.GuildId, structureSnapshot.Value.GuildName, [], [], [])
            : structureSnapshot.Value;

        var knowledge = await knowledgeIndex.GetRulesAndPrecedentsAsync(command.GuildId, 20, cancellationToken);

        IReadOnlyList<string>? recentHistory = null;
        var wantsHistory = !command.ResetExisting && (command.IncludeChannelHistory || ContainsHistoryKeywords(command.Goal));
        if (wantsHistory && command.FallbackChannelId is { } historyChannelId)
        {
            var historyRes = await gateway.GetRecentChannelHistoryAsync(historyChannelId, 35, cancellationToken);
            if (historyRes.IsSuccess)
                recentHistory = historyRes.Value;
        }

        // ВАЖНО: сначала генерируем и валидируем план у Gemini, и ТОЛЬКО ПОСЛЕ успеха удаляем старую структуру!
        var adviceResult = await advisorAi.ProposeStructureAsync(
            new GuildStructureContext(
                command.GuildId,
                theme,
                command.Goal,
                effectiveSnapshot,
                knowledge,
                recentHistory),
            cancellationToken);
        if (adviceResult.IsFailed)
            return adviceResult.ToResult();

        if (command.ResetExisting && adviceResult.Value.Changes.Count == 0)
            return Result.Fail(StructureErrors.EmptyProposal);

        var proposalResult = StructureProposal.Create(
            command.GuildId,
            adviceResult.Value.Summary,
            adviceResult.Value.Changes,
            now);
        if (proposalResult.IsFailed)
            return proposalResult;

        if (command.ResetExisting)
        {
            var resetResult = await gateway.ResetGuildStructureAsync(command.GuildId, command.FallbackChannelId, cancellationToken);
            if (resetResult.IsFailed)
                return resetResult.ToResult<StructureProposal>();
        }

        // Настраиваем или обновляем профиль гильдии с выделенным закрытым каналом модерации
        if (!string.IsNullOrWhiteSpace(command.NewTheme) || command.ResetExisting)
        {
            var rawTheme = !string.IsNullOrWhiteSpace(command.NewTheme)
                ? command.NewTheme.Trim()
                : profile?.Theme.Value ?? "Современное IT и Discord-сообщество";
            var trimmedTheme = rawTheme.Length > 500 ? rawTheme[..500] : rawTheme;

            if (ServerTheme.TryFrom(trimmedTheme, out var parsedTheme))
            {
                ChannelId modChannel;
                if (profile is not null && !command.ResetExisting)
                {
                    modChannel = profile.ModChannelId;
                }
                else
                {
                    var ensuredMod = await gateway.EnsureModChannelAsync(command.GuildId, cancellationToken);
                    modChannel = ensuredMod.IsSuccess
                        ? ensuredMod.Value
                        : command.FallbackChannelId ?? profile?.ModChannelId ?? ChannelId.From(1);
                }

                if (profile is null)
                {
                    profile = GuildProfile.Create(command.GuildId, parsedTheme, modChannel, defaultPolicy, now);
                    guilds.Add(profile);
                }
                else
                {
                    profile.UpdateConfiguration(parsedTheme, modChannel, profile.ModerationPolicy, now);
                }
            }
        }

        var targetChannelId = profile?.ModChannelId ?? command.FallbackChannelId!.Value;
        var proposal = proposalResult.Value;
        proposals.Add(proposal);

        if (command.ApplyImmediately)
        {
            proposal.Approve(now);
            var applyRes = await gateway.ApplyStructureChangesAsync(command.GuildId, proposal.Changes, cancellationToken);
            if (applyRes.IsFailed)
            {
                proposal.MarkFailed(now);
                await unitOfWork.SaveAsync(cancellationToken);
                return applyRes.ToResult<StructureProposal>();
            }

            proposal.MarkApplied(now);
            await unitOfWork.SaveAsync(cancellationToken);
            return Result.Ok(proposal);
        }

        await unitOfWork.SaveAsync(cancellationToken);
        await notifier.SendStructureProposalAsync(targetChannelId, proposal, cancellationToken);
        return Result.Ok(proposal);
    }

    private static bool ContainsHistoryKeywords(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var lower = text.ToLowerInvariant();
        return lower.Contains("истори")
               || lower.Contains("чат")
               || lower.Contains("переписк")
               || lower.Contains("писал")
               || lower.Contains("говорил")
               || lower.Contains("обсужд")
               || lower.Contains("саммари")
               || lower.Contains("сводк")
               || lower.Contains("выжимк")
               || lower.Contains("выше")
               || lower.Contains("ранее");
    }
}

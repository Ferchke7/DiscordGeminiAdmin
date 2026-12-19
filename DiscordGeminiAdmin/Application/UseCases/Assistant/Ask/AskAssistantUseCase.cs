using DiscordGeminiAdmin.Application.Dependencies.Ai;
using DiscordGeminiAdmin.Application.Dependencies.Discord;
using DiscordGeminiAdmin.Application.Dependencies.Knowledge;
using DiscordGeminiAdmin.Domain.Guilds.Repositories;
using DiscordGeminiAdmin.SharedKernel;
using FluentResults;

namespace DiscordGeminiAdmin.Application.UseCases.Assistant.Ask;

public sealed record AskAssistant(
    GuildId GuildId,
    string Prompt,
    ChannelId? ChannelId = null,
    bool IncludeChannelHistory = false,
    bool IncludeKnowledge = true);

public static class AskAssistantUseCase
{
    public static async ValueTask<Result<string>> Handle(
        AskAssistant query,
        IGuildProfileRepository guilds,
        IEmbeddingService embeddings,
        IKnowledgeIndex knowledgeIndex,
        IGuildGateway gateway,
        IAssistantAi assistantAi,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(query.Prompt))
            return Result.Fail("Запрос к ИИ не может быть пустым.");

        var profile = await guilds.GetByGuildIdAsync(query.GuildId, cancellationToken);
        var theme = profile?.Theme.Value ?? "Современное IT и Discord-сообщество";

        IReadOnlyList<KnowledgeHitDto>? chunks = null;
        if (query.IncludeKnowledge)
        {
            var emb = await embeddings.EmbedQueryAsync(query.Prompt, cancellationToken);
            if (emb is { IsSuccess: true })
            {
                chunks = await knowledgeIndex.SearchAsync(query.GuildId, emb.Value, 5, cancellationToken);
            }
        }

        IReadOnlyList<string>? recentMessages = null;
        if ((query.IncludeChannelHistory || WantsChannelHistory(query.Prompt)) && query.ChannelId is { } channelId)
        {
            var hist = await gateway.GetRecentChannelHistoryAsync(channelId, 40, cancellationToken);
            if (hist is { IsSuccess: true })
                recentMessages = hist.Value;
        }

        return await assistantAi.AskAsync(
            new AssistantQueryContext(theme, query.Prompt.Trim(), chunks, recentMessages),
            cancellationToken);
    }

    private static bool WantsChannelHistory(string text)
    {
        var lower = text.ToLowerInvariant();
        return lower.Contains("истори")
               || lower.Contains("переписк")
               || lower.Contains("в чате")
               || lower.Contains("писал")
               || lower.Contains("обсужд")
               || lower.Contains("саммари")
               || lower.Contains("сводк")
               || lower.Contains("выжимк")
               || lower.Contains("выше");
    }
}

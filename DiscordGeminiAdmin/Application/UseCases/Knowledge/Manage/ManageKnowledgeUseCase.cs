using DiscordGeminiAdmin.Application.Dependencies.Knowledge;
using DiscordGeminiAdmin.Application.Dependencies.Persistence;
using DiscordGeminiAdmin.Domain.Knowledge;
using DiscordGeminiAdmin.Domain.Knowledge.Repositories;
using DiscordGeminiAdmin.SharedKernel;
using FluentResults;

namespace DiscordGeminiAdmin.Application.UseCases.Knowledge.Manage;

public sealed record ListKnowledgeDocuments(GuildId GuildId);
public sealed record DeleteKnowledgeDocument(GuildId GuildId, string RuleCode);

public static class ManageKnowledgeUseCase
{
    public static async ValueTask<Result<IReadOnlyList<KnowledgeDocument>>> Handle(
        ListKnowledgeDocuments query,
        IKnowledgeDocumentRepository documents,
        CancellationToken ct)
    {
        var items = await documents.GetAllByGuildAsync(query.GuildId, ct);
        return Result.Ok(items);
    }

    public static async ValueTask<Result> Handle(
        DeleteKnowledgeDocument command,
        IKnowledgeDocumentRepository documents,
        IKnowledgeIndex knowledgeIndex,
        IUnitOfWork unitOfWork,
        CancellationToken ct)
    {
        if (!RuleCode.TryFrom(command.RuleCode.Trim(), out var ruleCode))
            return Result.Fail(KnowledgeErrors.EmptyDocument);

        var existing = await documents.GetByRuleCodeAsync(command.GuildId, ruleCode, ct);
        if (existing is null)
            return Result.Fail(KnowledgeErrors.DocumentNotFound());

        await knowledgeIndex.ReplaceDocumentChunksAsync(existing.Id, command.GuildId, [], ct);
        documents.Remove(existing);
        await unitOfWork.SaveAsync(ct);
        return Result.Ok();
    }
}

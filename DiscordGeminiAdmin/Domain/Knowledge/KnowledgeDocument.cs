using DiscordGeminiAdmin.SharedKernel;
using FluentResults;

namespace DiscordGeminiAdmin.Domain.Knowledge;

/// <summary>Документ базы знаний гильдии (правила, описание тематики, гайд по каналам, прецеденты).</summary>
public sealed class KnowledgeDocument : AggregationRoot<Guid>
{
    private KnowledgeDocument() : base(Guid.Empty)
    {
        Title = string.Empty;
        Content = string.Empty;
    }

    private KnowledgeDocument(
        Guid id,
        GuildId guildId,
        RuleCode ruleCode,
        KnowledgeSourceType sourceType,
        string title,
        string content,
        ContentHash contentHash,
        DateTime updatedAt) : base(id)
    {
        GuildId = guildId;
        RuleCode = ruleCode;
        SourceType = sourceType;
        Title = title;
        Content = content;
        ContentHash = contentHash;
        UpdatedAt = updatedAt;
    }

    public GuildId GuildId { get; private set; }
    public RuleCode RuleCode { get; private set; }
    public KnowledgeSourceType SourceType { get; private set; }
    public string Title { get; private set; }
    public string Content { get; private set; }
    public ContentHash ContentHash { get; private set; }
    public DateTime UpdatedAt { get; private set; }

    public static Result<KnowledgeDocument> Create(
        GuildId guildId,
        RuleCode ruleCode,
        KnowledgeSourceType sourceType,
        string title,
        string content,
        DateTime now)
    {
        if (string.IsNullOrWhiteSpace(content))
            return Result.Fail(KnowledgeErrors.EmptyDocument);
        if (content.Length > KnowledgeErrors.MaxContentLength)
            return Result.Fail(KnowledgeErrors.DocumentTooLarge);

        var safeTitle = string.IsNullOrWhiteSpace(title) ? ruleCode.Value : title.Trim();
        if (safeTitle.Length > 300)
            safeTitle = safeTitle[..300];

        return new KnowledgeDocument(
            Guid.CreateVersion7(),
            guildId,
            ruleCode,
            sourceType,
            safeTitle,
            content.Trim(),
            ContentHash.Compute(content),
            now);
    }

    /// <summary>Обновляет текст документа. Возвращает false в Value, если ContentHash не изменился.</summary>
    public Result<bool> TryUpdateContent(string title, string content, DateTime now)
    {
        if (string.IsNullOrWhiteSpace(content))
            return Result.Fail(KnowledgeErrors.EmptyDocument);
        if (content.Length > KnowledgeErrors.MaxContentLength)
            return Result.Fail(KnowledgeErrors.DocumentTooLarge);

        var newHash = ContentHash.Compute(content);
        var safeTitle = string.IsNullOrWhiteSpace(title) ? Title : title.Trim();
        if (safeTitle.Length > 300)
            safeTitle = safeTitle[..300];

        if (newHash == ContentHash && string.Equals(safeTitle, Title, StringComparison.Ordinal))
            return Result.Ok(false);

        Title = safeTitle;
        Content = content.Trim();
        ContentHash = newHash;
        UpdatedAt = now;
        return Result.Ok(true);
    }
}

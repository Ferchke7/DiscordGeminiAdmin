using DiscordGeminiAdmin.Domain.Moderation;
using DiscordGeminiAdmin.SharedKernel;
using FluentResults;

namespace DiscordGeminiAdmin.Domain.Guilds;

/// <summary>Профиль и настройки модерации конкретного Discord-сервера.</summary>
public sealed class GuildProfile : AggregationRoot<Guid>
{
    private GuildProfile() : base(Guid.Empty)
    {
        ModerationPolicy = null!;
    }

    private GuildProfile(
        Guid id,
        GuildId guildId,
        ServerTheme theme,
        ChannelId modChannelId,
        ModerationPolicy moderationPolicy,
        DateTime updatedAt) : base(id)
    {
        GuildId = guildId;
        Theme = theme;
        ModChannelId = modChannelId;
        ModerationPolicy = moderationPolicy;
        UpdatedAt = updatedAt;
    }

    public GuildId GuildId { get; private set; }
    public ServerTheme Theme { get; private set; }
    public ChannelId ModChannelId { get; private set; }
    public ChannelId? NewsChannelId { get; private set; }
    public ModerationPolicy ModerationPolicy { get; private set; }
    public DateTime? LastModeratedAt { get; private set; }
    public DateTime UpdatedAt { get; private set; }

    public static GuildProfile Create(
        GuildId guildId,
        ServerTheme theme,
        ChannelId modChannelId,
        ModerationPolicy policy,
        DateTime now) =>
        new(Guid.CreateVersion7(), guildId, theme, modChannelId, policy, now);

    public Result UpdateConfiguration(
        ServerTheme theme,
        ChannelId modChannelId,
        ModerationPolicy policy,
        DateTime now)
    {
        if (policy.MinConfidence is < 0.5 or > 1.0)
            return Result.Fail(GuildErrors.InvalidSettings("Порог уверенности авто-бана должен быть в диапазоне 0.5..1.0"));
        if (policy.MinEvidenceMessages < 1)
            return Result.Fail(GuildErrors.InvalidSettings("Минимум сообщений-доказательств не может быть меньше 1"));
        if (policy.MaxAutoBansPerHour < 0)
            return Result.Fail(GuildErrors.InvalidSettings("Часовой лимит авто-банов не может быть отрицательным"));

        Theme = theme;
        ModChannelId = modChannelId;
        ModerationPolicy = policy;
        UpdatedAt = now;
        return Result.Ok();
    }

    public void SetNewsChannel(ChannelId newsChannelId, DateTime now)
    {
        NewsChannelId = newsChannelId;
        UpdatedAt = now;
    }

    public void MarkModerated(DateTime periodEnd)
    {
        LastModeratedAt = periodEnd;
        UpdatedAt = periodEnd;
    }
}

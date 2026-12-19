using System.Collections.Concurrent;
using NetCord;
using NetCord.Gateway;
using NetCord.Rest;

namespace DiscordGeminiAdmin.Presentation.Discord.Components;

/// <summary>
/// Строгая проверка глобальных прав уровня гильдии (без уязвимых проверок по названию роли и без учёта локальных Permission Overwrites канала),
/// а также in-memory защита от спама (cooldowns) и двухэтапное подтверждение опасных операций.
/// </summary>
internal static class ModeratorGuard
{
    public const Permissions AnyModeratorPermissions =
        Permissions.Administrator |
        Permissions.ManageGuild |
        Permissions.BanUsers |
        Permissions.KickUsers |
        Permissions.ModerateUsers |
        Permissions.ManageMessages |
        Permissions.ManageChannels;

    public const Permissions AdminPermissions =
        Permissions.Administrator |
        Permissions.ManageGuild;

    public static InteractionMessageProperties AccessDeniedCard(string requiredScope = "модераторов и администраторов") =>
        EmbedTheme.Card(
            "⛔ Недостаточно прав",
            $"Эта команда доступна только для **{requiredScope}** сервера (проверяются реальные права ролей на уровне гильдии).",
            EmbedTheme.Danger,
            ephemeral: true);

    public static ValueTask<bool> IsModeratorAsync(
        User user,
        Guild? cachedGuild,
        ulong? guildId,
        RestClient restClient,
        Permissions requiredPermissions = AnyModeratorPermissions) =>
        HasGuildPermissionsAsync(user, cachedGuild, guildId, restClient, requiredPermissions);

    public static ValueTask<bool> IsAdminAsync(
        User user,
        Guild? cachedGuild,
        ulong? guildId,
        RestClient restClient) =>
        HasGuildPermissionsAsync(user, cachedGuild, guildId, restClient, AdminPermissions);

    public static ValueTask<bool> IsOwnerOrAdministratorAsync(
        User user,
        Guild? cachedGuild,
        ulong? guildId,
        RestClient restClient) =>
        HasGuildPermissionsAsync(user, cachedGuild, guildId, restClient, Permissions.Administrator);

    public static async ValueTask<bool> HasGuildPermissionsAsync(
        User user,
        Guild? cachedGuild,
        ulong? guildId,
        RestClient restClient,
        Permissions requiredPermissions)
    {
        if (user.IsBot)
            return false;

        if (cachedGuild is not null)
        {
            if (cachedGuild.OwnerId == user.Id)
                return true;

            if (user is GuildUser guildUser)
            {
                var guildPerms = ComputeGuildLevelPermissions(cachedGuild, guildUser.RoleIds);
                return (guildPerms & Permissions.Administrator) != 0
                       || (guildPerms & requiredPermissions) != 0;
            }

            if (cachedGuild.Users.TryGetValue(user.Id, out var cachedMember))
            {
                var guildPerms = ComputeGuildLevelPermissions(cachedGuild, cachedMember.RoleIds);
                return (guildPerms & Permissions.Administrator) != 0
                       || (guildPerms & requiredPermissions) != 0;
            }
        }

        var targetGuildId = cachedGuild?.Id ?? guildId;
        if (targetGuildId is null)
            return false;

        try
        {
            var restGuild = await restClient.GetGuildAsync(targetGuildId.Value);
            if (restGuild.OwnerId == user.Id)
                return true;

            var member = await restClient.GetGuildUserAsync(targetGuildId.Value, user.Id);
            var perms = ComputeGuildLevelPermissions(restGuild, member.RoleIds);
            return (perms & Permissions.Administrator) != 0
                   || (perms & requiredPermissions) != 0;
        }
        catch
        {
            return false;
        }
    }

    public static ulong? TryGetUserVoiceChannelId(Guild? guild, ulong userId) =>
        guild is not null && guild.VoiceStates.TryGetValue(userId, out var vs)
            ? vs.ChannelId
            : null;

    private static Permissions ComputeGuildLevelPermissions(RestGuild guild, IReadOnlyList<ulong> memberRoleIds)
    {
        Permissions total = default;
        if (guild.Roles.TryGetValue(guild.Id, out var everyoneRole))
            total |= everyoneRole.Permissions;

        foreach (var roleId in memberRoleIds)
        {
            if (guild.Roles.TryGetValue(roleId, out var role))
                total |= role.Permissions;
        }

        return total;
    }
}

/// <summary>Защита от спама дорогостоящими ИИ/новостными командами.</summary>
internal static class CommandRateLimiter
{
    private static readonly ConcurrentDictionary<(ulong UserId, string Bucket), DateTimeOffset> NextAllowedAt = new();
    private static int _cleanupCounter;

    public static bool TryAcquire(ulong userId, string bucket, TimeSpan cooldown, out int retryAfterSeconds)
    {
        var now = DateTimeOffset.UtcNow;

        if (Interlocked.Increment(ref _cleanupCounter) % 200 == 0)
        {
            foreach (var kv in NextAllowedAt)
            {
                if (kv.Value <= now)
                    NextAllowedAt.TryRemove(kv.Key, out _);
            }
        }

        var key = (userId, bucket);
        if (NextAllowedAt.TryGetValue(key, out var until) && until > now)
        {
            retryAfterSeconds = Math.Max(1, (int)Math.Ceiling((until - now).TotalSeconds));
            return false;
        }

        NextAllowedAt[key] = now.Add(cooldown);
        retryAfterSeconds = 0;
        return true;
    }
}

/// <summary>Хранит одноразовые подтверждения на полный сброс структуры сервера (/reset-setup) со сроком жизни 60 секунд.</summary>
internal static class ResetConfirmationStore
{
    public sealed record PendingReset(
        Guid Id,
        ulong GuildId,
        ulong ChannelId,
        ulong RequesterId,
        string? Theme,
        DateTimeOffset ExpiresAt);

    private static readonly ConcurrentDictionary<Guid, PendingReset> Pending = new();

    public static PendingReset Create(ulong guildId, ulong channelId, ulong requesterId, string? theme)
    {
        CleanupExpired();
        var item = new PendingReset(
            Guid.CreateVersion7(),
            guildId,
            channelId,
            requesterId,
            string.IsNullOrWhiteSpace(theme) ? null : theme.Trim(),
            DateTimeOffset.UtcNow.AddSeconds(60));
        Pending[item.Id] = item;
        return item;
    }

    public static bool TryConsume(Guid id, ulong guildId, ulong userId, out PendingReset? reset)
    {
        CleanupExpired();
        if (!Pending.TryGetValue(id, out var found))
        {
            reset = null;
            return false;
        }

        if (found.GuildId != guildId || found.RequesterId != userId || found.ExpiresAt <= DateTimeOffset.UtcNow)
        {
            reset = null;
            return false;
        }

        Pending.TryRemove(id, out _);
        reset = found;
        return true;
    }

    public static bool Cancel(Guid id, ulong userId)
    {
        if (Pending.TryGetValue(id, out var found) && found.RequesterId == userId)
        {
            return Pending.TryRemove(id, out _);
        }

        return false;
    }

    private static void CleanupExpired()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var kv in Pending)
        {
            if (kv.Value.ExpiresAt <= now)
                Pending.TryRemove(kv.Key, out _);
        }
    }
}

/// <summary>Хранит активные интерактивные голосования (/poll).</summary>
internal static class LivePollStore
{
    public sealed class PollSession(
        Guid id,
        ulong guildId,
        ulong authorId,
        string question,
        IReadOnlyList<string> options,
        DateTimeOffset createdAt)
    {
        public Guid Id { get; } = id;
        public ulong GuildId { get; } = guildId;
        public ulong AuthorId { get; } = authorId;
        public string Question { get; } = question;
        public IReadOnlyList<string> Options { get; } = options;
        public DateTimeOffset CreatedAt { get; } = createdAt;
        public ConcurrentDictionary<ulong, int> VotesByUser { get; } = new();
    }

    private static readonly ConcurrentDictionary<Guid, PollSession> Polls = new();

    public static PollSession Create(ulong guildId, ulong authorId, string question, IReadOnlyList<string> options)
    {
        if (Polls.Count > 500)
        {
            var cutoff = DateTimeOffset.UtcNow.AddHours(-24);
            foreach (var kv in Polls)
            {
                if (kv.Value.CreatedAt < cutoff)
                    Polls.TryRemove(kv.Key, out _);
            }
        }

        var session = new PollSession(Guid.CreateVersion7(), guildId, authorId, question, options, DateTimeOffset.UtcNow);
        Polls[session.Id] = session;
        return session;
    }

    public static PollSession? Get(Guid pollId, ulong guildId) =>
        Polls.TryGetValue(pollId, out var session) && session.GuildId == guildId ? session : null;
}

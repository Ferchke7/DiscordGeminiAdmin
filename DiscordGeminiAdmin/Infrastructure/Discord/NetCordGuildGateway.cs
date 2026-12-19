using DiscordGeminiAdmin.Application.Dependencies.Ai;
using DiscordGeminiAdmin.Application.Dependencies.Discord;
using DiscordGeminiAdmin.Domain.Moderation;
using DiscordGeminiAdmin.Domain.Structure;
using DiscordGeminiAdmin.SharedKernel;
using FluentResults;
using NetCord;
using NetCord.Rest;

namespace DiscordGeminiAdmin.Infrastructure.Discord;

internal sealed class NetCordGuildGateway(
    RestClient rest,
    TimeProvider timeProvider,
    ILogger<NetCordGuildGateway> logger) : IGuildGateway
{
    private const Permissions StaffPermissions =
        Permissions.Administrator | Permissions.ManageGuild | Permissions.BanUsers |
        Permissions.KickUsers | Permissions.ModerateUsers | Permissions.ManageMessages;

    private const Permissions PrivilegedRolePermissions =
        Permissions.Administrator | Permissions.ManageGuild | Permissions.ManageRoles |
        Permissions.ManageChannels | Permissions.BanUsers | Permissions.KickUsers |
        Permissions.ModerateUsers | Permissions.ManageWebhooks;

    public async Task<Result<MemberProfile>> GetMemberProfileAsync(
        GuildId guildId,
        MemberId memberId,
        CancellationToken ct)
    {
        try
        {
            var guild = await rest.GetGuildAsync(guildId.Value, cancellationToken: ct);
            var member = await rest.GetGuildUserAsync(guildId.Value, memberId.Value, cancellationToken: ct);
            var self = await rest.GetCurrentUserAsync(cancellationToken: ct);
            var bot = await rest.GetGuildUserAsync(guildId.Value, self.Id, cancellationToken: ct);

            var memberRoles = member.RoleIds.Select(id => guild.Roles.GetValueOrDefault(id)).OfType<Role>().ToList();
            var botRoles = bot.RoleIds.Select(id => guild.Roles.GetValueOrDefault(id)).OfType<Role>().ToList();

            var everyoneRole = guild.Roles.GetValueOrDefault(guild.Id);
            var isStaff = (everyoneRole is not null && (everyoneRole.Permissions & StaffPermissions) != 0)
                          || memberRoles.Any(r => (r.Permissions & StaffPermissions) != 0);
            var memberTop = memberRoles.Select(r => r.Position).DefaultIfEmpty().Max();
            var botTop = botRoles.Select(r => r.Position).DefaultIfEmpty().Max();

            return Result.Ok(new MemberProfile(
                IsOwner: guild.OwnerId == memberId.Value,
                IsBot: member.IsBot,
                IsStaff: isStaff,
                OutranksBot: memberTop.CompareTo(botTop) >= 0));
        }
        catch (RestException ex)
        {
            logger.LogWarning(ex, "Не удалось получить профиль участника {MemberId}", memberId.Value);
            return Result.Fail($"Не удалось получить участника из Discord: {ex.Message}");
        }
    }

    public async Task<Result<GuildMemberDetailsDto>> GetMemberDetailsAsync(
        GuildId guildId,
        MemberId memberId,
        CancellationToken ct)
    {
        try
        {
            var guild = await rest.GetGuildAsync(guildId.Value, cancellationToken: ct);
            var member = await rest.GetGuildUserAsync(guildId.Value, memberId.Value, cancellationToken: ct);
            var roles = member.RoleIds
                .Select(id => guild.Roles.GetValueOrDefault(id))
                .OfType<Role>()
                .OrderByDescending(r => r.Position)
                .ToList();

            var isStaff = guild.OwnerId == memberId.Value || roles.Any(r => (r.Permissions & StaffPermissions) != 0);

            return Result.Ok(new GuildMemberDetailsDto(
                memberId,
                member.Username,
                member.Nickname ?? member.GlobalName,
                member.IsBot,
                guild.OwnerId == memberId.Value,
                isStaff,
                member.CreatedAt,
                member.JoinedAt,
                member.TimeOutUntil,
                roles.Select(r => r.Name).ToList()));
        }
        catch (RestException ex)
        {
            logger.LogWarning(ex, "Не удалось загрузить информацию об участнике {MemberId}", memberId.Value);
            return Result.Fail($"Не удалось получить карточку участника: {ex.Message}");
        }
    }

    public async Task<Result> BanAsync(GuildId guildId, MemberId memberId, string reason, CancellationToken ct)
    {
        try
        {
            await rest.BanGuildUserAsync(
                guildId.Value,
                memberId.Value,
                0,
                AuditReason(reason),
                ct);
            return Result.Ok();
        }
        catch (RestException ex)
        {
            logger.LogWarning(ex, "Discord отклонил бан {MemberId}", memberId.Value);
            return Result.Fail($"Discord отклонил бан (проверьте права и иерархию ролей бота): {ex.Message}");
        }
    }

    public async Task<Result> UnbanAsync(GuildId guildId, MemberId memberId, string reason, CancellationToken ct)
    {
        try
        {
            await rest.UnbanGuildUserAsync(
                guildId.Value,
                memberId.Value,
                AuditReason(reason),
                ct);
            return Result.Ok();
        }
        catch (RestException ex)
        {
            logger.LogWarning(ex, "Discord отклонил разбан {MemberId}", memberId.Value);
            return Result.Fail($"Discord отклонил разбан (возможно, пользователь не в бане): {ex.Message}");
        }
    }

    public async Task<Result> KickAsync(GuildId guildId, MemberId memberId, string reason, CancellationToken ct)
    {
        try
        {
            await rest.KickGuildUserAsync(
                guildId.Value,
                memberId.Value,
                AuditReason(reason),
                ct);
            return Result.Ok();
        }
        catch (RestException ex)
        {
            logger.LogWarning(ex, "Discord отклонил кик {MemberId}", memberId.Value);
            return Result.Fail($"Discord отклонил кик (проверьте иерархию ролей бота): {ex.Message}");
        }
    }

    public async Task<Result> TimeoutAsync(
        GuildId guildId,
        MemberId memberId,
        TimeSpan duration,
        string reason,
        CancellationToken ct)
    {
        try
        {
            var until = timeProvider.GetUtcNow().Add(duration);
            await rest.ModifyGuildUserAsync(
                guildId.Value,
                memberId.Value,
                opts => opts.TimeOutUntil = until,
                AuditReason(reason),
                ct);
            return Result.Ok();
        }
        catch (RestException ex)
        {
            logger.LogWarning(ex, "Discord отклонил таймаут {MemberId}", memberId.Value);
            return Result.Fail($"Discord отклонил таймаут (проверьте права Moderate Members): {ex.Message}");
        }
    }

    public async Task<Result> RemoveTimeoutAsync(
        GuildId guildId,
        MemberId memberId,
        string reason,
        CancellationToken ct)
    {
        try
        {
            await rest.ModifyGuildUserAsync(
                guildId.Value,
                memberId.Value,
                opts => opts.TimeOutUntil = null,
                AuditReason(reason),
                ct);
            return Result.Ok();
        }
        catch (RestException ex)
        {
            logger.LogWarning(ex, "Discord отклонил снятие таймаута {MemberId}", memberId.Value);
            return Result.Fail($"Discord отклонил снятие таймаута: {ex.Message}");
        }
    }

    public async Task<Result<int>> PurgeMessagesAsync(
        ChannelId channelId,
        int count,
        MemberId? authorFilter,
        string reason,
        CancellationToken ct)
    {
        try
        {
            var clampedCount = Math.Clamp(count, 1, 100);
            var cutoff = timeProvider.GetUtcNow().AddDays(-14).AddMinutes(1);
            var idsToDelete = new List<ulong>(clampedCount);
            var scanned = 0;

            await foreach (var msg in rest.GetMessagesAsync(channelId.Value).WithCancellation(ct))
            {
                if (msg.CreatedAt < cutoff || ++scanned > 300)
                    break;

                if (authorFilter is not null && msg.Author.Id != authorFilter.Value.Value)
                    continue;

                idsToDelete.Add(msg.Id);
                if (idsToDelete.Count >= clampedCount)
                    break;
            }

            if (idsToDelete.Count == 0)
                return Result.Ok(0);

            var props = AuditReason(reason);
            if (idsToDelete.Count == 1)
            {
                await rest.DeleteMessageAsync(channelId.Value, idsToDelete[0], props, ct);
            }
            else
            {
                await rest.DeleteMessagesAsync(channelId.Value, idsToDelete, props, ct);
            }

            return Result.Ok(idsToDelete.Count);
        }
        catch (RestException ex)
        {
            logger.LogWarning(ex, "Ошибка очистки сообщений в канале {ChannelId}", channelId.Value);
            return Result.Fail($"Discord отклонил удаление сообщений (проверьте право Manage Messages): {ex.Message}");
        }
    }

    public async Task<Result> SetSlowmodeAsync(
        ChannelId channelId,
        int seconds,
        string reason,
        CancellationToken ct)
    {
        try
        {
            var clamped = Math.Clamp(seconds, 0, 21600);
            await rest.ModifyGuildChannelAsync(
                channelId.Value,
                opts => opts.Slowmode = clamped,
                AuditReason(reason),
                ct);
            return Result.Ok();
        }
        catch (RestException ex)
        {
            logger.LogWarning(ex, "Ошибка установки slowmode в канале {ChannelId}", channelId.Value);
            return Result.Fail($"Не удалось изменить медленный режим канала: {ex.Message}");
        }
    }

    public async Task<Result> SetChannelLockAsync(
        GuildId guildId,
        ChannelId channelId,
        bool locked,
        string reason,
        CancellationToken ct)
    {
        try
        {
            Permissions existingAllowed = default;
            Permissions existingDenied = default;

            var channel = await rest.GetChannelAsync(channelId.Value, cancellationToken: ct);
            if (channel is TextGuildChannel textChannel
                && textChannel.PermissionOverwrites.TryGetValue(guildId.Value, out var existingOverwrite))
            {
                existingAllowed = existingOverwrite.Allowed;
                existingDenied = existingOverwrite.Denied;
            }

            var nextAllowed = locked
                ? existingAllowed & ~Permissions.SendMessages
                : existingAllowed;
            var nextDenied = locked
                ? existingDenied | Permissions.SendMessages
                : existingDenied & ~Permissions.SendMessages;

            var overwrite = new PermissionOverwriteProperties(guildId.Value, PermissionOverwriteType.Role)
            {
                Allowed = nextAllowed,
                Denied = nextDenied
            };

            await rest.ModifyGuildChannelPermissionsAsync(
                channelId.Value,
                overwrite,
                AuditReason(reason),
                ct);

            var safeReason = Truncate(reason, 1500);
            var embed = new EmbedProperties
            {
                Title = locked ? "🔒 Канал временно закрыт" : "🔓 Канал снова открыт",
                Description = locked
                    ? $"Отправка сообщений временно приостановлена модератором.\n**Причина:** {safeReason}"
                    : $"Ограничение на отправку сообщений снято.\n**Комментарий:** {safeReason}",
                Color = new Color(locked ? 0xE74C3C : 0x2ECC71)
            };

            await rest.SendMessageAsync(
                channelId.Value,
                new MessageProperties
                {
                    Embeds = [embed],
                    AllowedMentions = AllowedMentionsProperties.None
                },
                cancellationToken: ct);

            return Result.Ok();
        }
        catch (RestException ex)
        {
            logger.LogWarning(ex, "Ошибка блокировки/разблокировки канала {ChannelId}", channelId.Value);
            return Result.Fail($"Не удалось изменить права доступа канала: {ex.Message}");
        }
    }

    public async Task<Result> AssignRoleAsync(
        GuildId guildId,
        MemberId memberId,
        ulong roleId,
        string reason,
        CancellationToken ct,
        MemberId? moderatorId = null)
    {
        try
        {
            var hierarchyCheck = await ValidateRoleAssignmentSafetyAsync(guildId, roleId, moderatorId, ct);
            if (hierarchyCheck.IsFailed)
                return hierarchyCheck;

            await rest.AddGuildUserRoleAsync(
                guildId.Value,
                memberId.Value,
                roleId,
                AuditReason(reason),
                ct);
            return Result.Ok();
        }
        catch (RestException ex)
        {
            logger.LogWarning(ex, "Не удалось выдать роль {RoleId} участнику {MemberId}", roleId, memberId.Value);
            return Result.Fail($"Discord отклонил выдачу роли (роль бота должна быть выше выдаваемой роли): {ex.Message}");
        }
    }

    public async Task<Result> RemoveRoleAsync(
        GuildId guildId,
        MemberId memberId,
        ulong roleId,
        string reason,
        CancellationToken ct,
        MemberId? moderatorId = null)
    {
        try
        {
            var hierarchyCheck = await ValidateRoleAssignmentSafetyAsync(guildId, roleId, moderatorId, ct);
            if (hierarchyCheck.IsFailed)
                return hierarchyCheck;

            await rest.RemoveGuildUserRoleAsync(
                guildId.Value,
                memberId.Value,
                roleId,
                AuditReason(reason),
                ct);
            return Result.Ok();
        }
        catch (RestException ex)
        {
            logger.LogWarning(ex, "Не удалось снять роль {RoleId} у участника {MemberId}", roleId, memberId.Value);
            return Result.Fail($"Discord отклонил снятие роли: {ex.Message}");
        }
    }

    public async Task<Result> SendAnnouncementAsync(
        ChannelId channelId,
        string title,
        string message,
        string style,
        ulong? mentionRoleId,
        CancellationToken ct)
    {
        try
        {
            var (color, icon) = style.ToLowerInvariant() switch
            {
                "warning" or "important" => (0xE74C3C, "🚨"),
                "event" => (0x9B59B6, "🎉"),
                "rules" => (0x2ECC71, "📜"),
                _ => (0x5865F2, "📢")
            };

            var embed = new EmbedProperties
            {
                Title = Truncate($"{icon} {title}", 250),
                Description = Truncate(message, 3950),
                Color = new Color(color),
                Timestamp = timeProvider.GetUtcNow(),
                Footer = new EmbedFooterProperties { Text = "Официальное объявление администрации сервера" }
            };

            var props = new MessageProperties
            {
                Content = mentionRoleId.HasValue ? $"<@&{mentionRoleId.Value}>" : null,
                Embeds = [embed],
                AllowedMentions = mentionRoleId.HasValue
                    ? new AllowedMentionsProperties { AllowedRoles = [mentionRoleId.Value] }
                    : AllowedMentionsProperties.None
            };

            await rest.SendMessageAsync(channelId.Value, props, cancellationToken: ct);
            return Result.Ok();
        }
        catch (RestException ex)
        {
            logger.LogWarning(ex, "Не удалось отправить объявление в канал {ChannelId}", channelId.Value);
            return Result.Fail($"Не удалось опубликовать объявление в указанный канал: {ex.Message}");
        }
    }

    public async Task<Result<ChannelId>> CreateQuickChannelAsync(
        GuildId guildId,
        string name,
        string? categoryName,
        string? topic,
        bool isVoice,
        string reason,
        CancellationToken ct)
    {
        try
        {
            var cleanName = Truncate(name.Trim(), 95);
            if (string.IsNullOrWhiteSpace(cleanName))
                return Result.Fail("Название канала не может быть пустым.");

            var auditProps = AuditReason(reason);
            ulong? parentId = null;

            if (!string.IsNullOrWhiteSpace(categoryName))
            {
                var cleanCat = Truncate(categoryName.Trim(), 95);
                var channels = await rest.GetGuildChannelsAsync(guildId.Value, cancellationToken: ct);
                var existingCat = channels
                    .OfType<CategoryGuildChannel>()
                    .FirstOrDefault(c => string.Equals(c.Name, cleanCat, StringComparison.OrdinalIgnoreCase));

                if (existingCat is not null)
                {
                    parentId = existingCat.Id;
                }
                else
                {
                    var createdCat = await rest.CreateGuildChannelAsync(
                        guildId.Value,
                        new GuildChannelProperties(cleanCat, ChannelType.CategoryChannel),
                        auditProps,
                        ct);
                    parentId = createdCat.Id;
                }
            }

            var topicText = isVoice ? null : FormatChannelTopic(topic, reason);
            var props = new GuildChannelProperties(
                cleanName,
                isVoice ? ChannelType.VoiceGuildChannel : ChannelType.TextGuildChannel)
            {
                ParentId = parentId,
                Topic = topicText
            };

            var created = await rest.CreateGuildChannelAsync(
                guildId.Value,
                props,
                auditProps,
                ct);

            if (!isVoice)
            {
                await SendChannelDescriptionCardAsync(
                    created.Id,
                    cleanName,
                    categoryName,
                    topic,
                    reason,
                    ct);
            }

            return Result.Ok(ChannelId.From(created.Id));
        }
        catch (RestException ex)
        {
            logger.LogWarning(ex, "Ошибка создания канала {ChannelName} в гильдии {GuildId}", name, guildId.Value);
            return Result.Fail($"Discord отклонил создание канала (проверьте право Manage Channels): {ex.Message}");
        }
    }

    public async Task<Result<ulong>> CreateOrAssignRoleAsync(
        GuildId guildId,
        string roleName,
        MemberId? assignToMember,
        string reason,
        CancellationToken ct,
        MemberId? moderatorId = null)
    {
        try
        {
            var cleanRoleName = Truncate(roleName.Trim(), 95);
            if (string.IsNullOrWhiteSpace(cleanRoleName))
                return Result.Fail("Название роли не может быть пустым.");

            var auditProps = AuditReason(reason);
            var guild = await rest.GetGuildAsync(guildId.Value, cancellationToken: ct);
            var existingRole = guild.Roles.Values.FirstOrDefault(
                r => r.Id != guild.Id && string.Equals(r.Name, cleanRoleName, StringComparison.OrdinalIgnoreCase));

            ulong roleId;
            if (existingRole is not null)
            {
                if (existingRole.Managed)
                    return Result.Fail("Эта роль управляется интеграцией Discord и не может выдаваться вручную.");

                if ((existingRole.Permissions & PrivilegedRolePermissions) != 0)
                    return Result.Fail("В целях безопасности команда `/role` не выдаёт привилегированные админ/модераторские роли. Назначьте их вручную в настройках сервера.");

                if (moderatorId is { } modId && modId.Value != guild.OwnerId)
                {
                    var modMember = await rest.GetGuildUserAsync(guildId.Value, modId.Value, cancellationToken: ct);
                    var modTop = modMember.RoleIds
                        .Select(id => guild.Roles.GetValueOrDefault(id))
                        .OfType<Role>()
                        .Select(r => r.Position)
                        .DefaultIfEmpty()
                        .Max();

                    if (existingRole.Position.CompareTo(modTop) >= 0)
                        return Result.Fail("Нельзя управлять ролью, которая находится выше или наравне с вашей собственной ролью.");
                }

                roleId = existingRole.Id;
            }
            else
            {
                var created = await rest.CreateGuildRoleAsync(
                    guildId.Value,
                    new RoleProperties { Name = cleanRoleName, Mentionable = false },
                    auditProps,
                    ct);
                roleId = created.Id;
            }

            if (assignToMember is not null)
            {
                await rest.AddGuildUserRoleAsync(
                    guildId.Value,
                    assignToMember.Value.Value,
                    roleId,
                    auditProps,
                    ct);
            }

            return Result.Ok(roleId);
        }
        catch (RestException ex)
        {
            logger.LogWarning(ex, "Ошибка создания/выдачи роли {RoleName} в гильдии {GuildId}", roleName, guildId.Value);
            return Result.Fail($"Discord отклонил создание или выдачу роли (проверьте право Manage Roles): {ex.Message}");
        }
    }

    public async Task<Result<IReadOnlyList<string>>> GetRecentChannelHistoryAsync(
        ChannelId channelId,
        int limit,
        CancellationToken ct)
    {
        try
        {
            var clamped = Math.Clamp(limit, 1, 100);
            var messages = new List<string>(clamped);

            await foreach (var msg in rest.GetMessagesAsync(channelId.Value).WithCancellation(ct))
            {
                if (!string.IsNullOrWhiteSpace(msg.Content))
                {
                    var content = msg.Content.Length > 400 ? msg.Content[..400] + "..." : msg.Content;
                    messages.Add($"[{msg.CreatedAt:dd.MM HH:mm}] @{msg.Author.Username}: {content}");
                }
                else if (msg.Embeds.Count > 0 && !string.IsNullOrWhiteSpace(msg.Embeds[0].Title))
                {
                    var desc = msg.Embeds[0].Description;
                    if (desc is not null && desc.Length > 200)
                        desc = desc[..200] + "...";
                    messages.Add($"[{msg.CreatedAt:dd.MM HH:mm}] @{msg.Author.Username} [Карточка]: {msg.Embeds[0].Title} — {desc}");
                }

                if (messages.Count >= clamped)
                    break;
            }

            messages.Reverse();
            return Result.Ok<IReadOnlyList<string>>(messages);
        }
        catch (RestException ex)
        {
            logger.LogWarning(ex, "Не удалось получить историю сообщений канала {ChannelId}", channelId.Value);
            return Result.Fail($"Не удалось прочитать историю канала: {ex.Message}");
        }
    }

    public async Task<Result<GuildStructureSnapshot>> GetGuildStructureAsync(GuildId guildId, CancellationToken ct)
    {
        try
        {
            var guild = await rest.GetGuildAsync(guildId.Value, cancellationToken: ct);
            var channels = await rest.GetGuildChannelsAsync(guildId.Value, cancellationToken: ct);

            var categoryById = channels
                .OfType<CategoryGuildChannel>()
                .ToDictionary(c => c.Id, c => c.Name);

            var channelSnapshots = new List<GuildChannelSnapshot>();
            foreach (var ch in channels.Where(c => c is not CategoryGuildChannel))
            {
                if (!ChannelId.TryFrom(ch.Id, out var channelId))
                    continue;

                var parentId = (ch as TextGuildChannel)?.ParentId
                               ?? (ch as IVoiceGuildChannel)?.ParentId
                               ?? (ch as ForumGuildChannel)?.ParentId;
                var categoryName = parentId.HasValue ? categoryById.GetValueOrDefault(parentId.Value) : null;
                var topic = (ch as TextGuildChannel)?.Topic;
                var isVoice = ch is VoiceGuildChannel;

                channelSnapshots.Add(new GuildChannelSnapshot(
                    channelId,
                    ch.Name,
                    categoryName,
                    topic,
                    isVoice));
            }

            var roles = guild.Roles.Values
                .Where(r => r.Id != guild.Id)
                .OrderByDescending(r => r.Position)
                .Select(r => r.Name)
                .ToList();

            return Result.Ok(new GuildStructureSnapshot(
                guildId,
                guild.Name,
                categoryById.Values.OrderBy(x => x).ToList(),
                channelSnapshots,
                roles));
        }
        catch (RestException ex)
        {
            logger.LogWarning(ex, "Не удалось получить структуру гильдии {GuildId}", guildId.Value);
            return Result.Fail($"Не удалось загрузить структуру сервера из Discord: {ex.Message}");
        }
    }

    public async Task<Result<int>> ResetGuildStructureAsync(
        GuildId guildId,
        ChannelId? keepChannelId,
        CancellationToken ct)
    {
        try
        {
            var removedCount = 0;
            var auditProps = AuditReason("Полный сброс и пересборка сервера (/reset-setup)");
            var channels = (await rest.GetGuildChannelsAsync(guildId.Value, cancellationToken: ct)).ToList();

            foreach (var ch in channels.Where(c => c is not CategoryGuildChannel && c.Id != keepChannelId?.Value))
            {
                try
                {
                    await rest.DeleteChannelAsync(ch.Id, auditProps, ct);
                    removedCount++;
                }
                catch (RestException ex)
                {
                    logger.LogWarning(ex, "Пропущено удаление защищённого канала {ChannelId}", ch.Id);
                }
            }

            if (keepChannelId.HasValue)
            {
                try
                {
                    await rest.ModifyGuildChannelAsync(
                        keepChannelId.Value.Value,
                        opts => opts.ParentId = null,
                        auditProps,
                        ct);
                }
                catch (RestException)
                {
                    // Игнорируем, если канал не в категории
                }
            }

            foreach (var cat in channels.OfType<CategoryGuildChannel>())
            {
                try
                {
                    await rest.DeleteChannelAsync(cat.Id, auditProps, ct);
                    removedCount++;
                }
                catch (RestException ex)
                {
                    logger.LogWarning(ex, "Пропущено удаление категории {CategoryId}", cat.Id);
                }
            }

            var guild = await rest.GetGuildAsync(guildId.Value, cancellationToken: ct);
            var self = await rest.GetCurrentUserAsync(cancellationToken: ct);
            var botMember = await rest.GetGuildUserAsync(guildId.Value, self.Id, cancellationToken: ct);
            var botTopPosition = botMember.RoleIds
                .Select(id => guild.Roles.GetValueOrDefault(id))
                .OfType<Role>()
                .Select(r => r.Position)
                .DefaultIfEmpty()
                .Max();

            foreach (var role in guild.Roles.Values.Where(r =>
                         r.Id != guild.Id
                         && !r.Managed
                         && r.Position.CompareTo(botTopPosition) < 0
                         && (r.Permissions & StaffPermissions) == 0))
            {
                try
                {
                    await rest.DeleteGuildRoleAsync(guildId.Value, role.Id, auditProps, ct);
                    removedCount++;
                }
                catch (RestException ex)
                {
                    logger.LogWarning(ex, "Пропущено удаление роли {RoleId}", role.Id);
                }
            }

            return Result.Ok(removedCount);
        }
        catch (RestException ex)
        {
            logger.LogWarning(ex, "Ошибка сброса структуры гильдии {GuildId}", guildId.Value);
            return Result.Fail($"Не удалось очистить старую структуру сервера: {ex.Message}");
        }
    }

    public async Task<Result> ApplyStructureChangesAsync(
        GuildId guildId,
        IReadOnlyList<ProposedChange> changes,
        CancellationToken ct)
    {
        try
        {
            var guild = await rest.GetGuildAsync(guildId.Value, cancellationToken: ct);
            var existingChannels = (await rest.GetGuildChannelsAsync(guildId.Value, cancellationToken: ct)).ToList();
            var categoriesByName = existingChannels
                .OfType<CategoryGuildChannel>()
                .GroupBy(c => c.Name.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.OrdinalIgnoreCase);

            var existingRoleNames = new HashSet<string>(
                guild.Roles.Values.Select(r => r.Name.Trim()),
                StringComparer.OrdinalIgnoreCase);

            foreach (var step in changes)
            {
                var auditProps = AuditReason(step.Rationale);
                var targetName = Truncate(step.TargetName.Trim(), 95);
                if (string.IsNullOrWhiteSpace(targetName))
                    continue;

                switch (step.Kind)
                {
                    case ProposedChangeKind.CreateCategory:
                    {
                        if (!categoriesByName.ContainsKey(targetName))
                        {
                            var created = await rest.CreateGuildChannelAsync(
                                guildId.Value,
                                new GuildChannelProperties(targetName, ChannelType.CategoryChannel),
                                auditProps,
                                ct);
                            categoriesByName[targetName] = created.Id;
                        }
                        break;
                    }
                    case ProposedChangeKind.CreateTextChannel:
                    case ProposedChangeKind.CreateVoiceChannel:
                    {
                        var isVoice = step.Kind == ProposedChangeKind.CreateVoiceChannel;
                        ulong? parentId = null;

                        if (!string.IsNullOrWhiteSpace(step.ParentCategory))
                        {
                            var catName = Truncate(step.ParentCategory.Trim(), 95);
                            if (!categoriesByName.TryGetValue(catName, out var existingCatId))
                            {
                                var createdCat = await rest.CreateGuildChannelAsync(
                                    guildId.Value,
                                    new GuildChannelProperties(catName, ChannelType.CategoryChannel),
                                    auditProps,
                                    ct);
                                existingCatId = createdCat.Id;
                                categoriesByName[catName] = existingCatId;
                            }
                            parentId = existingCatId;
                        }

                        var normalizedTarget = NormalizeChannelName(targetName);
                        var existingMatch = existingChannels.FirstOrDefault(c =>
                            c is not CategoryGuildChannel
                            && (isVoice ? c is VoiceGuildChannel : c is TextGuildChannel)
                            && (string.Equals(c.Name.Trim(), targetName, StringComparison.OrdinalIgnoreCase)
                                || string.Equals(NormalizeChannelName(c.Name), normalizedTarget, StringComparison.OrdinalIgnoreCase)));

                        var topicText = isVoice ? null : FormatChannelTopic(step.NewNameOrTopic, step.Rationale);

                        if (existingMatch is not null)
                        {
                            if (parentId.HasValue || (!isVoice && !string.IsNullOrWhiteSpace(topicText)))
                            {
                                await rest.ModifyGuildChannelAsync(
                                    existingMatch.Id,
                                    opts =>
                                    {
                                        if (parentId.HasValue)
                                            opts.ParentId = parentId.Value;
                                        if (!isVoice && !string.IsNullOrWhiteSpace(topicText))
                                            opts.Topic = topicText;
                                    },
                                    auditProps,
                                    ct);
                            }

                            if (!isVoice)
                            {
                                await SendChannelDescriptionCardAsync(
                                    existingMatch.Id,
                                    existingMatch.Name,
                                    step.ParentCategory,
                                    step.NewNameOrTopic,
                                    step.Rationale,
                                    ct);
                            }
                            break;
                        }

                        var type = isVoice
                            ? ChannelType.VoiceGuildChannel
                            : ChannelType.TextGuildChannel;
                        var props = new GuildChannelProperties(targetName, type)
                        {
                            ParentId = parentId,
                            Topic = topicText
                        };
                        var createdCh = await rest.CreateGuildChannelAsync(guildId.Value, props, auditProps, ct);
                        existingChannels.Add(createdCh);

                        if (!isVoice)
                        {
                            await SendChannelDescriptionCardAsync(
                                createdCh.Id,
                                createdCh.Name,
                                step.ParentCategory,
                                step.NewNameOrTopic,
                                step.Rationale,
                                ct);
                        }
                        break;
                    }
                    case ProposedChangeKind.UpdateChannelTopic:
                    {
                        var normalizedTarget = NormalizeChannelName(targetName);
                        var target = existingChannels.FirstOrDefault(c =>
                            c is TextGuildChannel
                            && (string.Equals(c.Name, targetName, StringComparison.OrdinalIgnoreCase)
                                || string.Equals(NormalizeChannelName(c.Name), normalizedTarget, StringComparison.OrdinalIgnoreCase)));

                        if (target is not null)
                        {
                            var topicText = FormatChannelTopic(step.NewNameOrTopic, step.Rationale);
                            if (!string.IsNullOrWhiteSpace(topicText))
                            {
                                await rest.ModifyGuildChannelAsync(
                                    target.Id,
                                    opts => opts.Topic = topicText,
                                    auditProps,
                                    ct);
                            }

                            await SendChannelDescriptionCardAsync(
                                target.Id,
                                target.Name,
                                step.ParentCategory,
                                step.NewNameOrTopic,
                                step.Rationale,
                                ct);
                        }
                        break;
                    }
                    case ProposedChangeKind.RenameChannel:
                    {
                        var target = existingChannels.FirstOrDefault(
                            c => string.Equals(c.Name, targetName, StringComparison.OrdinalIgnoreCase));
                        if (target is not null && !string.IsNullOrWhiteSpace(step.NewNameOrTopic))
                        {
                            var newName = Truncate(step.NewNameOrTopic.Trim(), 95);
                            await rest.ModifyGuildChannelAsync(
                                target.Id,
                                opts => opts.Name = newName,
                                auditProps,
                                ct);
                        }
                        break;
                    }
                    case ProposedChangeKind.CreateRole:
                    {
                        if (!existingRoleNames.Contains(targetName))
                        {
                            await rest.CreateGuildRoleAsync(
                                guildId.Value,
                                new RoleProperties { Name = targetName, Mentionable = false },
                                auditProps,
                                ct);
                            existingRoleNames.Add(targetName);
                        }
                        break;
                    }
                }
            }

            return Result.Ok();
        }
        catch (RestException ex)
        {
            logger.LogWarning(ex, "Ошибка применения плана структуры для гильдии {GuildId}", guildId.Value);
            return Result.Fail($"Discord отклонил одно из изменений структуры: {ex.Message}");
        }
    }

    public async Task<Result<ChannelId>> EnsureModChannelAsync(GuildId guildId, CancellationToken ct)
    {
        try
        {
            var channels = await rest.GetGuildChannelsAsync(guildId.Value, cancellationToken: ct);
            var existing = channels.OfType<TextGuildChannel>().FirstOrDefault(c =>
                string.Equals(c.Name, "модерация-ии", StringComparison.OrdinalIgnoreCase)
                || string.Equals(c.Name, "mod-log", StringComparison.OrdinalIgnoreCase)
                || string.Equals(c.Name, "аудит-модерации", StringComparison.OrdinalIgnoreCase));

            if (existing is not null)
                return Result.Ok(ChannelId.From(existing.Id));

            var self = await rest.GetCurrentUserAsync(cancellationToken: ct);
            var props = new GuildChannelProperties("модерация-ии", ChannelType.TextGuildChannel)
            {
                Topic = "🛡️ Закрытый журнал ИИ-модератора: часовые дайджесты, кейсы и аудит действий",
                PermissionOverwrites =
                [
                    new PermissionOverwriteProperties(guildId.Value, PermissionOverwriteType.Role)
                    {
                        Denied = Permissions.ViewChannel
                    },
                    new PermissionOverwriteProperties(self.Id, PermissionOverwriteType.User)
                    {
                        Allowed = Permissions.ViewChannel | Permissions.SendMessages | Permissions.EmbedLinks | Permissions.ReadMessageHistory
                    }
                ]
            };

            var created = await rest.CreateGuildChannelAsync(
                guildId.Value,
                props,
                AuditReason("Создание закрытого канала отчётов ИИ-модератора"),
                ct);

            return Result.Ok(ChannelId.From(created.Id));
        }
        catch (RestException ex)
        {
            logger.LogWarning(ex, "Не удалось создать закрытый мод-канал в гильдии {GuildId}", guildId.Value);
            return Result.Fail($"Не удалось создать закрытый канал модерации: {ex.Message}");
        }
    }

    public async Task<Result<ChannelId>> EnsureNewsChannelAsync(
        GuildId guildId,
        string? channelName,
        string? categoryName,
        CancellationToken ct)
    {
        try
        {
            var targetName = string.IsNullOrWhiteSpace(channelName) ? "новости" : Truncate(NormalizeChannelName(channelName), 95);
            var channels = await rest.GetGuildChannelsAsync(guildId.Value, cancellationToken: ct);

            var exactExisting = channels.OfType<TextGuildChannel>().FirstOrDefault(c =>
                string.Equals(c.Name, targetName, StringComparison.OrdinalIgnoreCase));

            if (exactExisting is not null)
                return Result.Ok(ChannelId.From(exactExisting.Id));

            if (string.IsNullOrWhiteSpace(channelName))
            {
                var publicNews = channels.OfType<TextGuildChannel>().FirstOrDefault(c =>
                    (!c.PermissionOverwrites.TryGetValue(guildId.Value, out var ow) || (ow.Denied & Permissions.ViewChannel) == 0)
                    && (c.Name.Contains("новост", StringComparison.OrdinalIgnoreCase)
                        || c.Name.Contains("news", StringComparison.OrdinalIgnoreCase)
                        || c.Name.Contains("дайджест", StringComparison.OrdinalIgnoreCase)));

                if (publicNews is not null)
                    return Result.Ok(ChannelId.From(publicNews.Id));
            }

            ulong? categoryId = null;
            var targetCatName = Truncate(string.IsNullOrWhiteSpace(categoryName) ? "📰 ИНФО И НОВОСТИ" : categoryName.Trim(), 95);
            var existingCat = channels.OfType<CategoryGuildChannel>().FirstOrDefault(c =>
                string.Equals(c.Name, targetCatName, StringComparison.OrdinalIgnoreCase)
                || c.Name.Contains("новост", StringComparison.OrdinalIgnoreCase)
                || c.Name.Contains("news", StringComparison.OrdinalIgnoreCase)
                || c.Name.Contains("инфо", StringComparison.OrdinalIgnoreCase));

            if (existingCat is not null)
            {
                categoryId = existingCat.Id;
            }
            else
            {
                var createdCat = await rest.CreateGuildChannelAsync(
                    guildId.Value,
                    new GuildChannelProperties(targetCatName, ChannelType.CategoryChannel),
                    AuditReason("Создание категории для новостей сервера"),
                    ct);
                categoryId = createdCat.Id;
            }

            var channelProps = new GuildChannelProperties(targetName, ChannelType.TextGuildChannel)
            {
                ParentId = categoryId,
                Topic = "📰 Свежие новости IT, технологий, разработки ПО и искусственного интеллекта"
            };

            var createdChannel = await rest.CreateGuildChannelAsync(
                guildId.Value,
                channelProps,
                AuditReason("Создание канала для новостей и дайджестов"),
                ct);

            await SendChannelDescriptionCardAsync(
                createdChannel.Id,
                createdChannel.Name,
                targetCatName,
                "📰 Канал свежих новостей и технологических дайджестов",
                "Здесь публикуются самые интересные события, релизы и открытия в IT, разработке и технологиях. Под каждой новостью создаётся ветка для обсуждения!",
                ct);

            return Result.Ok(ChannelId.From(createdChannel.Id));
        }
        catch (RestException ex)
        {
            logger.LogWarning(ex, "Ошибка при подготовке новостного канала на сервере {GuildId}", guildId.Value);
            return Result.Fail($"Не удалось подготовить канал новостей: {ex.Message}");
        }
    }

    public async Task<Result<NewsPublicationResult>> PublishNewsDigestAsync(
        GuildId guildId,
        ChannelId channelId,
        NewsDigestDto digest,
        bool createThread,
        string? customThreadTitle,
        CancellationToken ct)
    {
        try
        {
            var title = Truncate(digest.Headline, 250);
            var intro = Truncate(digest.Introduction, 900);
            var budget = 5500 - title.Length - intro.Length;

            var fields = new List<EmbedFieldProperties>();
            foreach (var item in digest.Items.Take(6))
            {
                var fieldTitle = Truncate(item.Title, 250);
                var sourcePart = !string.IsNullOrWhiteSpace(item.SourceUrl) ? $"\n🔗 [Читать источник]({item.SourceUrl})" : string.Empty;
                var val = Truncate($"{item.Summary}\n\n💡 **Значение:** {item.Significance}{sourcePart}", 1000);

                if (budget - fieldTitle.Length - val.Length < 0)
                    break;

                budget -= fieldTitle.Length + val.Length;
                fields.Add(new EmbedFieldProperties
                {
                    Name = fieldTitle,
                    Value = val,
                    Inline = false
                });
            }

            var embed = new EmbedProperties
            {
                Title = title,
                Description = intro,
                Color = new Color(0x3498DB),
                Timestamp = timeProvider.GetUtcNow(),
                Fields = fields,
                Footer = new EmbedFooterProperties
                {
                    Text = "💬 Обсуждение в ветке • Code-Guru AI News"
                }
            };

            var sent = await rest.SendMessageAsync(
                channelId.Value,
                new MessageProperties
                {
                    Embeds = [embed],
                    AllowedMentions = AllowedMentionsProperties.None
                },
                cancellationToken: ct);

            ulong? threadId = null;
            if (createThread)
            {
                try
                {
                    var threadTitle = !string.IsNullOrWhiteSpace(customThreadTitle)
                        ? customThreadTitle.Trim()
                        : $"💬 Обсуждение: {digest.Headline}";

                    threadTitle = Truncate(threadTitle, 95);

                    var thread = await rest.CreateGuildThreadAsync(
                        channelId.Value,
                        sent.Id,
                        new GuildThreadFromMessageProperties(threadTitle),
                        cancellationToken: ct);

                    threadId = thread.Id;

                    var kickoff = new MessageProperties
                    {
                        Content = Truncate($"👋 **Ветка обсуждения новостей открыта!**\n\n> 💭 *{digest.DiscussionQuestion}*\n\nДелитесь вашими мнениями, вопросами и идеями прямо в этой ветке! 👇", 1900),
                        AllowedMentions = AllowedMentionsProperties.None
                    };
                    await rest.SendMessageAsync(thread.Id, kickoff, cancellationToken: ct);
                }
                catch (RestException threadEx)
                {
                    logger.LogWarning(threadEx, "Не удалось создать ветку обсуждения новостей в канале {ChannelId}", channelId.Value);
                }
            }

            return Result.Ok(new NewsPublicationResult(channelId, sent.Id, threadId));
        }
        catch (RestException ex)
        {
            logger.LogWarning(ex, "Ошибка публикации новостей в канал {ChannelId}", channelId.Value);
            return Result.Fail($"Ошибка отправки новостей в Discord: {ex.Message}");
        }
    }

    private async Task<Result> ValidateRoleAssignmentSafetyAsync(
        GuildId guildId,
        ulong roleId,
        MemberId? moderatorId,
        CancellationToken ct)
    {
        var guild = await rest.GetGuildAsync(guildId.Value, cancellationToken: ct);
        if (!guild.Roles.TryGetValue(roleId, out var role))
            return Result.Fail("Указанная роль не найдена на сервере.");

        if (role.Id == guild.Id || role.Managed)
            return Result.Fail("Эту системную роль нельзя назначать или снимать через бота.");

        if ((role.Permissions & Permissions.Administrator) != 0 && moderatorId?.Value != guild.OwnerId)
            return Result.Fail("Роли с правом Administrator может назначать только владелец сервера.");

        if (moderatorId is { } modId && modId.Value != guild.OwnerId)
        {
            var modMember = await rest.GetGuildUserAsync(guildId.Value, modId.Value, cancellationToken: ct);
            var modTop = modMember.RoleIds
                .Select(id => guild.Roles.GetValueOrDefault(id))
                .OfType<Role>()
                .Select(r => r.Position)
                .DefaultIfEmpty()
                .Max();

            if (role.Position.CompareTo(modTop) >= 0)
                return Result.Fail("Нельзя управлять ролью, которая находится выше или наравне с вашей собственной ролью.");
        }

        return Result.Ok();
    }

    private async Task SendChannelDescriptionCardAsync(
        ulong channelId,
        string channelName,
        string? categoryName,
        string? description,
        string? rationale,
        CancellationToken ct)
    {
        try
        {
            var lowerName = channelName.ToLowerInvariant();
            var (icon, color) = lowerName switch
            {
                _ when lowerName.Contains("правил") || lowerName.Contains("инфо") || lowerName.Contains("rules") || lowerName.Contains("info") => ("📜", 0x2ECC71),
                _ when lowerName.Contains("новост") || lowerName.Contains("анонс") || lowerName.Contains("news") => ("📢", 0x9B59B6),
                _ when lowerName.Contains("работ") || lowerName.Contains("ваканс") || lowerName.Contains("резюме") || lowerName.Contains("фриланс") => ("💼", 0xF1C40F),
                _ when lowerName.Contains("код") || lowerName.Contains("бэкенд") || lowerName.Contains("фронтенд") || lowerName.Contains("devops") || lowerName.Contains("разработ") || lowerName.Contains("проект") => ("💻", 0x5865F2),
                _ => ("📌", 0x5865F2)
            };

            var bodyText = !string.IsNullOrWhiteSpace(description)
                ? description.Trim()
                : !string.IsNullOrWhiteSpace(rationale)
                    ? rationale.Trim()
                    : $"Добро пожаловать в канал **#{channelName}**!";

            if (!string.IsNullOrWhiteSpace(rationale)
                && !string.IsNullOrWhiteSpace(description)
                && !string.Equals(description.Trim(), rationale.Trim(), StringComparison.OrdinalIgnoreCase)
                && !description.Contains(rationale.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                bodyText += $"\n\n> 💡 **Назначение канала:** {rationale.Trim()}";
            }

            var footerText = !string.IsNullOrWhiteSpace(categoryName)
                ? $"Раздел: {Truncate(categoryName.Trim(), 80)} • Настроено Code-Guru AI"
                : "Настроено Code-Guru AI";

            var embed = new EmbedProperties
            {
                Title = Truncate($"{icon} Добро пожаловать в #{channelName}", 250),
                Description = Truncate(bodyText, 3800),
                Color = new Color(color),
                Timestamp = timeProvider.GetUtcNow(),
                Footer = new EmbedFooterProperties { Text = footerText }
            };

            await rest.SendMessageAsync(
                channelId,
                new MessageProperties
                {
                    Embeds = [embed],
                    AllowedMentions = AllowedMentionsProperties.None
                },
                cancellationToken: ct);
        }
        catch (RestException ex)
        {
            logger.LogWarning(ex, "Не удалось отправить стартовое описание в канал {ChannelId}", channelId);
        }
    }

    private static RestRequestProperties AuditReason(string? reason) =>
        new() { AuditLogReason = Truncate(string.IsNullOrWhiteSpace(reason) ? "DiscordGeminiAdmin action" : reason.Trim(), 500) };

    private static string? FormatChannelTopic(string? topic, string? fallbackRationale)
    {
        var raw = !string.IsNullOrWhiteSpace(topic) ? topic.Trim() : fallbackRationale?.Trim();
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        return Truncate(raw, 950);
    }

    private static string NormalizeChannelName(string name) =>
        name.Trim().Replace(' ', '-').ToLowerInvariant();

    private static string Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;

        return value.Length <= maxLength
            ? value
            : value[..(maxLength - 3)] + "...";
    }
}

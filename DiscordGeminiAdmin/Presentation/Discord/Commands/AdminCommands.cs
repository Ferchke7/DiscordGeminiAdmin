using DiscordGeminiAdmin.Application.UseCases.Moderation.AdminActions;
using DiscordGeminiAdmin.Application.UseCases.Moderation.ChannelActions;
using DiscordGeminiAdmin.Presentation.Discord.Components;
using DiscordGeminiAdmin.SharedKernel;
using FluentResults;
using NetCord;
using NetCord.Rest;
using NetCord.Services.ApplicationCommands;
using Wolverine;

namespace DiscordGeminiAdmin.Presentation.Discord.Commands;

/// <summary>
/// Верхнеуровневые команды модерации и очистки чата с гранулярной проверкой реальных прав гильдии.
/// </summary>
public sealed class AdminCommands(IMessageBus bus) : ApplicationCommandModule<ApplicationCommandContext>
{
    private async ValueTask<bool> AuthorizeDeferredAsync(Permissions required, string scopeLabel, bool ephemeral = false)
    {
        if (Context.Guild is null)
        {
            await RespondAsync(InteractionCallback.Message(EmbedTheme.ErrorCard("Команда доступна только на сервере.")));
            return false;
        }

        await RespondAsync(InteractionCallback.DeferredMessage(ephemeral ? MessageFlags.Ephemeral : default));

        if (!await ModeratorGuard.HasGuildPermissionsAsync(Context.User, Context.Guild, Context.Guild.Id, Context.Client.Rest, required))
        {
            await FollowupAsync(ModeratorGuard.AccessDeniedCard(scopeLabel));
            return false;
        }

        return true;
    }

    [SlashCommand("clear", "Очистить последние сообщения в чате (или сообщения выбранного участника)", DefaultGuildPermissions = Permissions.ManageMessages)]
    public async Task ClearAsync(
        [SlashCommandParameter(Name = "count", Description = "Количество сообщений для удаления (1..100)")] int count = 20,
        [SlashCommandParameter(Name = "user", Description = "Удалять только сообщения этого участника")] User? user = null)
    {
        if (!await AuthorizeDeferredAsync(Permissions.ManageMessages | Permissions.ManageGuild, "модераторов с правом «Управление сообщениями»", ephemeral: true))
            return;

        var result = await bus.InvokeAsync<Result<int>>(new PurgeChannelMessages(
            GuildId.From(Context.Guild!.Id),
            ChannelId.From(Context.Channel.Id),
            MemberId.From(Context.User.Id),
            count,
            user is not null ? MemberId.From(user.Id) : null,
            "Очистка чата через /clear"));

        await FollowupAsync(result.IsSuccess
            ? EmbedTheme.SuccessCard(
                "🧹 Чат очищен",
                $"Удалено сообщений в <#{Context.Channel.Id}>: **`{result.Value}`**{(user is not null ? $" (от <@{user.Id}>)" : string.Empty)}.",
                ephemeral: true)
            : EmbedTheme.ErrorCard(result, "Ошибка очистки сообщений"));
    }

    [SlashCommand("remove-messages-user", "Удалить последние сообщения конкретного пользователя", DefaultGuildPermissions = Permissions.ManageMessages)]
    public async Task RemoveMessagesUserAsync(
        [SlashCommandParameter(Description = "Пользователь, чьи сообщения нужно удалить")] User user,
        [SlashCommandParameter(Description = "Максимум удаляемых сообщений (1..100)")] int count = 100)
    {
        if (!await AuthorizeDeferredAsync(Permissions.ManageMessages | Permissions.ManageGuild, "модераторов с правом «Управление сообщениями»", ephemeral: true))
            return;

        var result = await bus.InvokeAsync<Result<int>>(new PurgeChannelMessages(
            GuildId.From(Context.Guild!.Id),
            ChannelId.From(Context.Channel.Id),
            MemberId.From(Context.User.Id),
            count,
            MemberId.From(user.Id),
            $"Удаление сообщений пользователя {user.Username}"));

        await FollowupAsync(result.IsSuccess
            ? EmbedTheme.SuccessCard(
                "Сообщения пользователя удалены",
                $"Удалено сообщений от <@{user.Id}> в <#{Context.Channel.Id}>: **`{result.Value}`**.",
                ephemeral: true)
            : EmbedTheme.ErrorCard(result, "Ошибка удаления сообщений"));
    }

    [SlashCommand("remove-messages-after", "Удалить пачку последних сообщений в текущем канале", DefaultGuildPermissions = Permissions.ManageMessages)]
    public async Task RemoveMessagesAfterAsync(
        [SlashCommandParameter(Description = "Количество последних сообщений для очистки (1..100)")] int count = 50,
        [SlashCommandParameter(Description = "Причина очистки")] string reason = "Очистка последних сообщений")
    {
        if (!await AuthorizeDeferredAsync(Permissions.ManageMessages | Permissions.ManageGuild, "модераторов с правом «Управление сообщениями»", ephemeral: true))
            return;

        var result = await bus.InvokeAsync<Result<int>>(new PurgeChannelMessages(
            GuildId.From(Context.Guild!.Id),
            ChannelId.From(Context.Channel.Id),
            MemberId.From(Context.User.Id),
            count,
            null,
            reason));

        await FollowupAsync(result.IsSuccess
            ? EmbedTheme.SuccessCard(
                "Сообщения удалены",
                $"Удалено последних сообщений в <#{Context.Channel.Id}>: **`{result.Value}`**.",
                ephemeral: true)
            : EmbedTheme.ErrorCard(result, "Ошибка удаления сообщений"));
    }

    [SlashCommand("ban", "Забанить участника на сервере", DefaultGuildPermissions = Permissions.BanUsers)]
    public async Task BanAsync(
        [SlashCommandParameter(Name = "user", Description = "Участник для бана")] User user,
        [SlashCommandParameter(Name = "reason", Description = "Причина бана")] string reason = "Нарушение правил сервера")
    {
        if (!await AuthorizeDeferredAsync(Permissions.BanUsers | Permissions.ManageGuild, "модераторов с правом «Банить участников»"))
            return;

        var result = await bus.InvokeAsync<Result<Guid>>(new AdminBanMember(
            GuildId.From(Context.Guild!.Id),
            MemberId.From(user.Id),
            MemberId.From(Context.User.Id),
            reason));

        await FollowupAsync(result.IsSuccess
            ? EmbedTheme.Card(
                "🔨 Участник забанен",
                $"Участник <@{user.Id}> заблокирован на сервере.\n**Причина:** {EmbedTheme.Truncate(reason, 500)}",
                EmbedTheme.Danger)
            : EmbedTheme.ErrorCard(result, "Не удалось забанить участника", ephemeral: false));
    }

    [SlashCommand("unban", "Разбанить пользователя по его Discord ID", DefaultGuildPermissions = Permissions.BanUsers)]
    public async Task UnbanAsync(
        [SlashCommandParameter(Name = "user-id", Description = "Числовой Discord ID пользователя")] string userId,
        [SlashCommandParameter(Name = "reason", Description = "Причина разбана")] string reason = "Снятие бана администратором")
    {
        if (!ulong.TryParse(userId.Trim(), out var rawId) || !MemberId.TryFrom(rawId, out var targetId))
        {
            await RespondAsync(InteractionCallback.Message(EmbedTheme.ErrorCard("Укажите корректный числовой Discord ID пользователя.")));
            return;
        }

        if (!await AuthorizeDeferredAsync(Permissions.BanUsers | Permissions.ManageGuild, "модераторов с правом «Банить участников»"))
            return;

        var result = await bus.InvokeAsync<Result>(new AdminUnbanMember(
            GuildId.From(Context.Guild!.Id),
            targetId,
            MemberId.From(Context.User.Id),
            reason));

        await FollowupAsync(result.IsSuccess
            ? EmbedTheme.SuccessCard("🔓 Пользователь разбанен", $"Блокировка для <@{rawId}> (`{rawId}`) снята.")
            : EmbedTheme.ErrorCard(result, "Ошибка разбана", ephemeral: false));
    }

    [SlashCommand("kick", "Выгнать (кикнуть) участника с сервера", DefaultGuildPermissions = Permissions.KickUsers)]
    public async Task KickAsync(
        [SlashCommandParameter(Name = "user", Description = "Участник для кика")] User user,
        [SlashCommandParameter(Name = "reason", Description = "Причина кика")] string reason = "Нарушение правил сервера")
    {
        if (!await AuthorizeDeferredAsync(Permissions.KickUsers | Permissions.BanUsers | Permissions.ManageGuild, "модераторов с правом «Выгонять участников»"))
            return;

        var result = await bus.InvokeAsync<Result<Guid>>(new AdminKickMember(
            GuildId.From(Context.Guild!.Id),
            MemberId.From(user.Id),
            MemberId.From(Context.User.Id),
            reason));

        await FollowupAsync(result.IsSuccess
            ? EmbedTheme.Card(
                "👢 Участник исключён",
                $"Участник <@{user.Id}> выгнан с сервера.\n**Причина:** {EmbedTheme.Truncate(reason, 500)}",
                EmbedTheme.Warning)
            : EmbedTheme.ErrorCard(result, "Не удалось кикнуть участника", ephemeral: false));
    }

    [SlashCommand("mute", "Выдать мут (таймаут) участнику на указанное количество минут", DefaultGuildPermissions = Permissions.ModerateUsers)]
    public async Task MuteAsync(
        [SlashCommandParameter(Name = "user", Description = "Участник")] User user,
        [SlashCommandParameter(Name = "minutes", Description = "На сколько минут (например: 10, 60, 1440)")] int minutes = 60,
        [SlashCommandParameter(Name = "reason", Description = "Причина мута")] string reason = "Нарушение правил общения")
    {
        if (!await AuthorizeDeferredAsync(Permissions.ModerateUsers | Permissions.BanUsers | Permissions.ManageGuild, "модераторов с правом «Тайм-аут участников»"))
            return;

        var result = await bus.InvokeAsync<Result<Guid>>(new AdminTimeoutMember(
            GuildId.From(Context.Guild!.Id),
            MemberId.From(user.Id),
            MemberId.From(Context.User.Id),
            minutes,
            reason));

        await FollowupAsync(result.IsSuccess
            ? EmbedTheme.Card(
                "🔇 Мут выдан",
                $"Участник <@{user.Id}> получил мут на **`{Math.Clamp(minutes, 1, 40320)}` мин.**\n**Причина:** {EmbedTheme.Truncate(reason, 500)}",
                EmbedTheme.Warning)
            : EmbedTheme.ErrorCard(result, "Не удалось выдать мут", ephemeral: false));
    }

    [SlashCommand("unmute", "Снять мут (таймаут) с участника", DefaultGuildPermissions = Permissions.ModerateUsers)]
    public async Task UnmuteAsync(
        [SlashCommandParameter(Name = "user", Description = "Участник")] User user)
    {
        if (!await AuthorizeDeferredAsync(Permissions.ModerateUsers | Permissions.BanUsers | Permissions.ManageGuild, "модераторов с правом «Тайм-аут участников»"))
            return;

        var result = await bus.InvokeAsync<Result>(new AdminUntimeoutMember(
            GuildId.From(Context.Guild!.Id),
            MemberId.From(user.Id),
            MemberId.From(Context.User.Id),
            "Снятие мута администратором"));

        await FollowupAsync(result.IsSuccess
            ? EmbedTheme.SuccessCard(
                "🔊 Мут снят",
                $"Участник <@{user.Id}> снова может писать в чатах и общаться в голосовых комнатах.")
            : EmbedTheme.ErrorCard(result, "Ошибка снятия мута", ephemeral: false));
    }

    [SlashCommand("warn", "Выдать предупреждение (страйк) участнику", DefaultGuildPermissions = Permissions.ModerateUsers)]
    public async Task WarnAsync(
        [SlashCommandParameter(Name = "user", Description = "Участник")] User user,
        [SlashCommandParameter(Name = "reason", Description = "Причина предупреждения")] string reason)
    {
        if (!await AuthorizeDeferredAsync(Permissions.ModerateUsers | Permissions.ManageMessages | Permissions.ManageGuild, "модераторов сервера"))
            return;

        var result = await bus.InvokeAsync<Result<(Guid CaseId, int TotalCases)>>(new AdminWarnMember(
            GuildId.From(Context.Guild!.Id),
            MemberId.From(user.Id),
            MemberId.From(Context.User.Id),
            reason,
            null));

        await FollowupAsync(result.IsSuccess
            ? EmbedTheme.Card(
                "⚠️ Предупреждение",
                $"Участнику <@{user.Id}> вынесено предупреждение (всего записей: **`{result.Value.TotalCases}`**).\n**Причина:** {EmbedTheme.Truncate(reason, 500)}",
                EmbedTheme.Warning)
            : EmbedTheme.ErrorCard(result, "Не удалось выдать предупреждение", ephemeral: false));
    }

    [SlashCommand("announce", "Опубликовать оформленное объявление от администрации", DefaultGuildPermissions = Permissions.ManageGuild)]
    public async Task AnnounceAsync(
        [SlashCommandParameter(Name = "title", Description = "Заголовок объявления")] string title,
        [SlashCommandParameter(Name = "message", Description = "Текст объявления")] string message,
        [SlashCommandParameter(Name = "channel", Description = "Канал для публикации (по умолчанию — текущий)")] TextGuildChannel? channel = null,
        [SlashCommandParameter(Name = "style", Description = "Оформление: info, warning, event, rules")] string style = "info")
    {
        if (!await AuthorizeDeferredAsync(Permissions.ManageGuild | Permissions.ManageChannels, "администраторов сервера", ephemeral: true))
            return;

        var targetChannelId = channel?.Id ?? Context.Channel.Id;
        var result = await bus.InvokeAsync<Result>(new PublishAnnouncement(
            GuildId.From(Context.Guild!.Id),
            ChannelId.From(targetChannelId),
            MemberId.From(Context.User.Id),
            title,
            message,
            style,
            null));

        await FollowupAsync(result.IsSuccess
            ? EmbedTheme.SuccessCard(
                "📢 Объявление опубликовано",
                $"Анонс **«{EmbedTheme.Truncate(title, 100)}»** отправлен в <#{targetChannelId}>.",
                ephemeral: true)
            : EmbedTheme.ErrorCard(result));
    }
}

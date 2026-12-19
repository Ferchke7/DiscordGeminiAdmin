using System.Text;
using DiscordGeminiAdmin.Application.UseCases.Moderation.AdminActions;
using DiscordGeminiAdmin.Presentation.Discord.Components;
using DiscordGeminiAdmin.SharedKernel;
using FluentResults;
using NetCord;
using NetCord.Rest;
using NetCord.Services.ApplicationCommands;
using Wolverine;

namespace DiscordGeminiAdmin.Presentation.Discord.Commands;

/// <summary>
/// Полезные серверные утилиты для участников: карточка профиля (/userinfo) и живые интерактивные голосования (/poll).
/// </summary>
public sealed class InfoCommands(IMessageBus bus) : ApplicationCommandModule<ApplicationCommandContext>
{
    private static readonly string[] NumberEmojis = ["1️⃣", "2️⃣", "3️⃣", "4️⃣", "5️⃣"];

    [SlashCommand("userinfo", "Показать карточку участника сервера: дата входа, роли и репутация")]
    public async Task UserInfoAsync(
        [SlashCommandParameter(Name = "user", Description = "Участник (по умолчанию — ваш профиль)")] User? user = null)
    {
        if (Context.Guild is null)
        {
            await RespondAsync(InteractionCallback.Message(EmbedTheme.ErrorCard("Команда доступна только на сервере.")));
            return;
        }

        await RespondAsync(InteractionCallback.DeferredMessage());

        var target = user ?? Context.User;
        var reportRes = await bus.InvokeAsync<Result<MemberHistoryReport>>(new GetMemberHistory(
            GuildId.From(Context.Guild.Id),
            MemberId.From(target.Id)));

        if (reportRes.IsFailed || reportRes.Value.Details is null)
        {
            await FollowupAsync(EmbedTheme.Card(
                $"👤 @{target.Username}",
                $"**Discord ID:** `{target.Id}`\n**Аккаунт создан:** <t:{target.CreatedAt.ToUnixTimeSeconds()}:D>",
                EmbedTheme.Primary));
            return;
        }

        var d = reportRes.Value.Details;
        var casesCount = reportRes.Value.Cases.Count;
        var rolesText = d.RoleNames.Count > 0
            ? string.Join(", ", d.RoleNames.Take(12).Select(r => $"`{r}`"))
            : "`нет дополнительных ролей`";

        var badge = d.IsOwner ? "👑 Владелец сервера" : d.IsStaff ? "🛡️ Команда модерации" : d.IsBot ? "🤖 Бот" : "👤 Участник";

        await FollowupAsync(EmbedTheme.Card(
            $"👤 Профиль: {d.DisplayName ?? d.Username} (@{d.Username})",
            $"**Статус:** {badge}",
            EmbedTheme.Primary,
            [
                new EmbedFieldProperties
                {
                    Name = "📅 Даты",
                    Value = $"• В Discord: <t:{d.CreatedAt.ToUnixTimeSeconds()}:D>\n• На сервере: {(d.JoinedAt.HasValue ? $"<t:{d.JoinedAt.Value.ToUnixTimeSeconds()}:R>" : "—")}",
                    Inline = true
                },
                new EmbedFieldProperties
                {
                    Name = "⚖️ Дисциплина",
                    Value = $"• Кейсов/страйков: `{casesCount}`\n• Таймаут: {(d.TimeOutUntil.HasValue && d.TimeOutUntil.Value > DateTimeOffset.UtcNow ? $"до <t:{d.TimeOutUntil.Value.ToUnixTimeSeconds()}:t>" : "`нет`")}",
                    Inline = true
                },
                new EmbedFieldProperties
                {
                    Name = $"🎭 Роли ({d.RoleNames.Count})",
                    Value = rolesText,
                    Inline = false
                }
            ]));
    }

    [SlashCommand("poll", "Создать интерактивное голосование с живыми кнопками и шкалой процентов")]
    public async Task CreatePollAsync(
        [SlashCommandParameter(Name = "question", Description = "Вопрос голосования")] string question,
        [SlashCommandParameter(Name = "options", Description = "От 2 до 5 вариантов ответа через точку с запятой (;) или запятую")] string options)
    {
        if (Context.Guild is null)
        {
            await RespondAsync(InteractionCallback.Message(EmbedTheme.ErrorCard("Команда доступна только на сервере.")));
            return;
        }

        var separator = options.Contains(';') ? ';' : ',';
        var parsedOptions = options
            .Split(separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(o => EmbedTheme.Truncate(o, 70))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(5)
            .ToList();

        if (parsedOptions.Count < 2)
        {
            await RespondAsync(InteractionCallback.Message(EmbedTheme.ErrorCard(
                "Укажите минимум 2 разных варианта ответа через `;` или `,` (например: `C#; Python; Rust`).")));
            return;
        }

        var poll = LivePollStore.Create(Context.Guild.Id, Context.User.Id, EmbedTheme.Truncate(question, 220), parsedOptions);
        await RespondAsync(InteractionCallback.Message(BuildPollMessage(poll)));
    }

    internal static InteractionMessageProperties BuildPollMessage(LivePollStore.PollSession poll)
    {
        var totalVotes = poll.VotesByUser.Count;
        var counts = new int[poll.Options.Count];
        foreach (var choice in poll.VotesByUser.Values)
        {
            if (choice >= 0 && choice < counts.Length)
                counts[choice]++;
        }

        var sb = new StringBuilder();
        for (var i = 0; i < poll.Options.Count; i++)
        {
            var pct = totalVotes > 0 ? (int)Math.Round(counts[i] * 100.0 / totalVotes) : 0;
            var filled = (int)Math.Round(pct / 10.0);
            var bar = string.Concat(Enumerable.Repeat("🟦", filled)) + string.Concat(Enumerable.Repeat("⬜", 10 - filled));
            sb.AppendLine($"{NumberEmojis[i]} **{poll.Options[i]}**");
            sb.AppendLine($"{bar} `{pct}%` (`{counts[i]}`)");
            sb.AppendLine();
        }

        sb.Append($"👥 Всего проголосовало: **`{totalVotes}`** • Нажмите кнопку ниже, чтобы проголосовать");

        var buttons = poll.Options
            .Select((opt, idx) => new ButtonProperties(
                $"poll-vote:{poll.Id}:{idx}",
                $"{NumberEmojis[idx]} {EmbedTheme.Truncate(opt, 35)}",
                ButtonStyle.Secondary))
            .ToArray();

        return EmbedTheme.Card(
            $"📊 Опрос: {poll.Question}",
            sb.ToString(),
            EmbedTheme.Purple,
            components: [new ActionRowProperties(buttons)]);
    }
}

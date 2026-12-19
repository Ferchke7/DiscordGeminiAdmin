using DiscordGeminiAdmin.Application.Dependencies.Discord;
using DiscordGeminiAdmin.Application.UseCases.News.PublishNews;
using DiscordGeminiAdmin.Application.UseCases.News.SetupNews;
using DiscordGeminiAdmin.Presentation.Discord.Components;
using DiscordGeminiAdmin.SharedKernel;
using FluentResults;
using NetCord;
using NetCord.Rest;
using NetCord.Services.ApplicationCommands;
using Wolverine;

namespace DiscordGeminiAdmin.Presentation.Discord.Commands;

/// <summary>
/// Команды для публикации свежих IT и тематических новостей с Google Search и ветками обсуждения.
/// </summary>
public sealed class NewsCommands(IMessageBus bus) : ApplicationCommandModule<ApplicationCommandContext>
{
    private static readonly TimeSpan NewsCooldown = TimeSpan.FromSeconds(15);

    [SlashCommand("news", "Собрать и опубликовать свежий дайджест новостей с веткой обсуждения", DefaultGuildPermissions = Permissions.ManageMessages)]
    public async Task PublishNewsAsync(
        [SlashCommandParameter(Name = "topic", Description = "Тематика новостей (например: ИИ, .NET, геймдев, кибербезопасность)")] string? topic = null,
        [SlashCommandParameter(Name = "thread", Description = "Создать ветку (Thread) под новостью для обсуждения")] bool thread = true,
        [SlashCommandParameter(Name = "in_current_channel", Description = "Опубликовать в этом канале (иначе в #новости)")] bool inCurrentChannel = false)
    {
        if (Context.Guild is null)
        {
            await RespondAsync(InteractionCallback.Message(EmbedTheme.ErrorCard("Команда доступна только на сервере.")));
            return;
        }

        if (!CommandRateLimiter.TryAcquire(Context.User.Id, "news", NewsCooldown, out var retrySec))
        {
            await RespondAsync(InteractionCallback.Message(EmbedTheme.ErrorCard($"Подождите {retrySec} сек. перед следующим выпуском новостей.")));
            return;
        }

        await RespondAsync(InteractionCallback.DeferredMessage());

        if (!await ModeratorGuard.IsModeratorAsync(Context.User, Context.Guild, Context.Guild.Id, Context.Client.Rest))
        {
            await FollowupAsync(ModeratorGuard.AccessDeniedCard());
            return;
        }

        ChannelId? targetChannelId = inCurrentChannel ? ChannelId.From(Context.Channel.Id) : null;
        var result = await bus.InvokeAsync<Result<NewsPublicationResult>>(new PublishNews(
            GuildId.From(Context.Guild.Id),
            TargetChannelId: targetChannelId,
            Topic: topic,
            InNewThread: thread));

        if (result.IsFailed)
        {
            await FollowupAsync(EmbedTheme.ErrorCard(result, "Ошибка публикации новостей", ephemeral: false));
            return;
        }

        var pub = result.Value;
        var threadInfo = pub.ThreadId is not null
            ? $"\n💬 Создана ветка для обсуждения: <#{pub.ThreadId.Value}>"
            : string.Empty;

        await FollowupAsync(EmbedTheme.SuccessCard(
            "📰 Новости успешно опубликованы!",
            $"Дайджест опубликован в канале <#{pub.ChannelId.Value}>.{threadInfo}"));
    }

    [SlashCommand("news-setup", "Создать или назначить специальный канал #новости на сервере", DefaultGuildPermissions = Permissions.ManageGuild)]
    public async Task SetupNewsAsync(
        [SlashCommandParameter(Name = "channel_name", Description = "Имя канала (по умолчанию: новости)")] string channelName = "новости",
        [SlashCommandParameter(Name = "category", Description = "Категория (по умолчанию: 📰 ИНФО И НОВОСТИ)")] string category = "📰 ИНФО И НОВОСТИ")
    {
        if (Context.Guild is null)
        {
            await RespondAsync(InteractionCallback.Message(EmbedTheme.ErrorCard("Команда доступна только на сервере.")));
            return;
        }

        await RespondAsync(InteractionCallback.DeferredMessage());

        if (!await ModeratorGuard.IsAdminAsync(Context.User, Context.Guild, Context.Guild.Id, Context.Client.Rest))
        {
            await FollowupAsync(ModeratorGuard.AccessDeniedCard("администраторов с правом «Управление сервером»"));
            return;
        }

        var result = await bus.InvokeAsync<Result<ChannelId>>(new SetupNewsChannel(
            GuildId.From(Context.Guild.Id),
            channelName,
            category));

        if (result.IsFailed)
        {
            await FollowupAsync(EmbedTheme.ErrorCard(result, "Не удалось настроить канал новостей", ephemeral: false));
            return;
        }

        await FollowupAsync(EmbedTheme.SuccessCard(
            "Канал новостей готов!",
            $"Канал <#{result.Value.Value}> сохранён для сервера в разделе **`{category}`**.\nТеперь при вызове `/news` или `!news` свежие события публикуются туда."));
    }
}

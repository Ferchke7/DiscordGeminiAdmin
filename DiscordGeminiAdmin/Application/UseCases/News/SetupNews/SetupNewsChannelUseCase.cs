using DiscordGeminiAdmin.Application.Dependencies.Discord;
using DiscordGeminiAdmin.Application.Dependencies.Persistence;
using DiscordGeminiAdmin.Domain.Guilds.Repositories;
using DiscordGeminiAdmin.SharedKernel;
using FluentResults;

namespace DiscordGeminiAdmin.Application.UseCases.News.SetupNews;

public sealed record SetupNewsChannel(
    GuildId GuildId,
    string? ChannelName = "новости",
    string? CategoryName = "📰 ИНФО И НОВОСТИ");

public static class SetupNewsChannelUseCase
{
    public static async ValueTask<Result<ChannelId>> Handle(
        SetupNewsChannel command,
        IGuildGateway guildGateway,
        IGuildProfileRepository guilds,
        IUnitOfWork unitOfWork,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var channelResult = await guildGateway.EnsureNewsChannelAsync(
            command.GuildId,
            command.ChannelName,
            command.CategoryName,
            cancellationToken);
        if (channelResult.IsFailed)
            return channelResult;

        var profile = await guilds.GetByGuildIdAsync(command.GuildId, cancellationToken);
        if (profile is not null)
        {
            profile.SetNewsChannel(channelResult.Value, now);
            await unitOfWork.SaveAsync(cancellationToken);
        }

        return channelResult;
    }
}

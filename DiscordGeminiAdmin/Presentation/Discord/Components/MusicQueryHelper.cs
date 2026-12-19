using DiscordGeminiAdmin.Application.UseCases.Music;

namespace DiscordGeminiAdmin.Presentation.Discord.Components;

public static class MusicQueryHelper
{
    public static string Clean(string query) => MusicQuerySanitizer.Clean(query);

    public static bool HasSearchPrefix(string query) => MusicQuerySanitizer.HasSearchPrefix(query);

    public static bool IsUrl(string query) =>
        query.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
        || query.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
}

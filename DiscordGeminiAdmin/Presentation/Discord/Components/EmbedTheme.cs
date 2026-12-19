using FluentResults;
using NetCord;
using NetCord.Rest;

namespace DiscordGeminiAdmin.Presentation.Discord.Components;

internal static class EmbedTheme
{
    public const int Primary = 0x5865F2;
    public const int Secondary = 0x4F545C;
    public const int Success = 0x2ECC71;
    public const int Warning = 0xF39C12;
    public const int Danger = 0xE74C3C;
    public const int Purple = 0x9B59B6;
    public const int Cyan = 0x00CEC9;

    public const string FooterText = "🤖 Code-Guru • Gemini AI & Lavalink v4.3";

    public static InteractionMessageProperties Card(
        string title,
        string description,
        int color = Primary,
        IEnumerable<EmbedFieldProperties>? fields = null,
        IEnumerable<IMessageComponentProperties>? components = null,
        bool ephemeral = false)
    {
        var safeFields = fields?
            .Take(25)
            .Select(f => new EmbedFieldProperties
            {
                Name = Truncate(string.IsNullOrWhiteSpace(f.Name) ? "•" : f.Name, 250),
                Value = Truncate(string.IsNullOrWhiteSpace(f.Value) ? "—" : f.Value, 1020),
                Inline = f.Inline
            })
            .ToArray();

        var embed = new EmbedProperties
        {
            Title = Truncate(title, 250),
            Description = Truncate(description, 3950),
            Color = new Color(color),
            Timestamp = DateTimeOffset.UtcNow,
            Fields = safeFields,
            Footer = new EmbedFooterProperties { Text = FooterText }
        };

        return new InteractionMessageProperties
        {
            Embeds = [embed],
            Components = components?.ToArray(),
            AllowedMentions = AllowedMentionsProperties.None,
            Flags = ephemeral ? MessageFlags.Ephemeral : default
        };
    }

    public static InteractionMessageProperties SuccessCard(
        string title,
        string description,
        IEnumerable<EmbedFieldProperties>? fields = null,
        bool ephemeral = false) =>
        Card($"✅ {title}", description, Success, fields, ephemeral: ephemeral);

    public static InteractionMessageProperties ErrorCard(
        ResultBase result,
        string title = "Ошибка выполнения",
        bool ephemeral = true)
    {
        var reasons = result.Errors
            .Select(e =>
            {
                object? c = null;
                var hasCode = (e.Metadata.TryGetValue("ErrorCode", out c) || e.Metadata.TryGetValue("Code", out c))
                              && c is not null;
                var code = hasCode ? $" (`{c}`)" : string.Empty;
                return $"• {e.Message}{code}";
            })
            .ToArray();

        var description = reasons.Length > 0
            ? string.Join("\n", reasons)
            : "Неизвестная ошибка при выполнении операции.";

        return Card(
            $"❌ {title}",
            description,
            Danger,
            [
                new EmbedFieldProperties
                {
                    Name = "💡 Что проверить",
                    Value = "Убедитесь, что сервер настроен (`/setup` или `/mod-setup`), а роль бота находится выше целевых ролей.",
                    Inline = false
                }
            ],
            ephemeral: ephemeral);
    }

    public static InteractionMessageProperties ErrorCard(
        string message,
        string title = "Ошибка выполнения",
        bool ephemeral = true) =>
        Card($"❌ {title}", $"**Причина:** {message}", Danger, ephemeral: ephemeral);

    public static InteractionMessageProperties ExceptionCard(
        Exception ex,
        string title = "Сбой при выполнении команды",
        bool ephemeral = true)
    {
        var root = ex.InnerException ?? ex;
        var hint = root switch
        {
            RestException { StatusCode: System.Net.HttpStatusCode.Forbidden } =>
                "У бота недостаточно прав в Discord (403 Forbidden). Поднимите роль бота выше в настройках сервера («Роли») и проверьте выданные права.",
            RestException { StatusCode: System.Net.HttpStatusCode.BadRequest } =>
                "Discord отклонил запрос (400 Bad Request). Проверьте корректность параметров команды.",
            _ when root.Message.Contains("429", StringComparison.OrdinalIgnoreCase) || root.Message.Contains("quota", StringComparison.OrdinalIgnoreCase) =>
                "Превышен лимит запросов к ИИ API (Rate Limit / Quota). Подождите немного и повторите попытку.",
            _ when root.Message.Contains("API_KEY", StringComparison.OrdinalIgnoreCase) || root.Message.Contains("API key", StringComparison.OrdinalIgnoreCase) =>
                "Некорректный или отсутствующий ключ ИИ API в настройках окружения сервера.",
            _ => "Подробности записаны в системный журнал сервера."
        };

        return Card(
            $"❌ {title}",
            hint,
            Danger,
            [
                new EmbedFieldProperties { Name = "⚙️ Код сбоя", Value = $"`{root.GetType().Name}`", Inline = true }
            ],
            ephemeral: ephemeral);
    }

    public static MessageProperties ToChannelMessage(InteractionMessageProperties card) =>
        new()
        {
            Embeds = card.Embeds,
            Components = card.Components,
            AllowedMentions = AllowedMentionsProperties.None
        };

    public static string Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;

        return value.Length <= maxLength
            ? value
            : value[..(maxLength - 3)] + "...";
    }
}

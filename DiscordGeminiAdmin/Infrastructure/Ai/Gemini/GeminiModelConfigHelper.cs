using Google.GenAI.Types;

namespace DiscordGeminiAdmin.Infrastructure.Ai.Gemini;

internal static class GeminiModelConfigHelper
{
    /// <summary>
    /// Возвращает совместимый ThinkingConfig для разных поколений моделей Gemini:
    /// - Gemini 3.x (например gemini-3.8-flash): ThinkingLevel.Minimal (не допускает ThinkingBudget = 0);
    /// - Gemini 2.5.x: ThinkingBudget = 0;
    /// - Прочие модели: null.
    /// </summary>
    public static ThinkingConfig? CreateThinkingConfig(string model)
    {
        if (string.IsNullOrWhiteSpace(model))
            return null;

        if (model.StartsWith("gemini-3", StringComparison.OrdinalIgnoreCase))
            return new ThinkingConfig { ThinkingLevel = ThinkingLevel.Minimal };

        if (model.StartsWith("gemini-2.5", StringComparison.OrdinalIgnoreCase))
            return new ThinkingConfig { ThinkingBudget = 0 };

        return null;
    }

    /// <summary>Экранирует угловые скобки, чтобы недоверенный текст не мог закрыть XML-контейнер промпта.</summary>
    public static string EscapeXml(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;

        return text
            .Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal);
    }

    /// <summary>Нормализует вектор к единичной длине (L2), что требуется для усечённых размерностей gemini-embedding-001.</summary>
    public static float[] NormalizeL2(float[] vector)
    {
        if (vector.Length == 0)
            return vector;

        double sumSquares = 0;
        for (var i = 0; i < vector.Length; i++)
            sumSquares += (double)vector[i] * vector[i];

        if (sumSquares <= 1e-12)
            return vector;

        var invNorm = (float)(1.0 / Math.Sqrt(sumSquares));
        for (var i = 0; i < vector.Length; i++)
            vector[i] *= invNorm;

        return vector;
    }
}

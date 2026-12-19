using DiscordGeminiAdmin.SharedKernel;
using FluentResults;

namespace DiscordGeminiAdmin.Domain.Music;

public static class MusicErrors
{
    public static Error LavalinkUnavailable =>
        new Error("Музыкальный сервер Lavalink ещё запускается или временно недоступен. Попробуйте через 10–15 секунд.")
            .WithErrorCode("V101");

    public static Error UserNotInVoiceChannel =>
        new Error("Подключитесь к любому голосовому каналу, чтобы включить музыку.")
            .WithErrorCode("V102");

    public static Error DifferentVoiceChannel =>
        new Error("Чтобы управлять плеером, подключитесь к тому же голосовому каналу, где сейчас играет бот.")
            .WithErrorCode("V103");

    public static Error UnsafeOrUnsupportedUrl =>
        new Error("Разрешены только публичные ссылки на музыкальные платформы (YouTube, SoundCloud, Яндекс.Музыка, Bandcamp, Twitch, Vimeo, Spotify, Deezer).")
            .WithErrorCode("V104");

    public static Error EmptyQuery =>
        new Error("Укажите название песни, исполнителя или ссылку на трек/плейлист.")
            .WithErrorCode("V105");

    public static Error TrackNotFound(string query) =>
        new Error($"По запросу «{query}» ничего не найдено.")
            .WithErrorCode("V201");

    public static Error NothingPlaying =>
        new Error("Сейчас ничего не воспроизводится.")
            .WithErrorCode("V202");

    public static Error QueueEmpty =>
        new Error("Очередь воспроизведения пуста.")
            .WithErrorCode("V203");

    public static Error InvalidSeekPosition =>
        new Error("Некорректный формат времени перемотки. Примеры: `1:30`, `90`, `+30`, `-15`.")
            .WithErrorCode("V204");

    public static Error LiveStreamCannotSeek =>
        new Error("Перемотка недоступна для прямых эфиров и 24/7 радиопотоков.")
            .WithErrorCode("V205");

    public static Error QueueIndexOutOfRange(int maxCount) =>
        new Error($"Укажите корректный номер трека в очереди (от 1 до {maxCount}).")
            .WithErrorCode("V206");
}

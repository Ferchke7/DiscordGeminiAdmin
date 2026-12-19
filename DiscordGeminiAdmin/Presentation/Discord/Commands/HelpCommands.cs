using DiscordGeminiAdmin.Presentation.Discord.Components;
using NetCord;
using NetCord.Rest;
using NetCord.Services.ApplicationCommands;

namespace DiscordGeminiAdmin.Presentation.Discord.Commands;

/// <summary>
/// Интерактивный справочник команд бота с переключением вкладок, доступный всем участникам сервера.
/// </summary>
public sealed class HelpCommands : ApplicationCommandModule<ApplicationCommandContext>
{
    [SlashCommand("help", "Интерактивный справочник всех команд: музыка, ИИ, RAG, сервер и модерация")]
    public InteractionMessageProperties HelpAsync(
        [SlashCommandParameter(Name = "section", Description = "Раздел: overview, music, ai, setup, mod")] string section = "overview")
    {
        return HelpSectionBuilder.BuildMessage(section, ephemeral: true);
    }
}

internal static class HelpSectionBuilder
{
    private static ActionRowProperties BuildTabsRow(string active) => new([
        new ButtonProperties("help-tab:overview", "📋 Обзор", active == "overview" ? ButtonStyle.Primary : ButtonStyle.Secondary),
        new ButtonProperties("help-tab:music", "🎵 Музыка", active == "music" ? ButtonStyle.Primary : ButtonStyle.Secondary),
        new ButtonProperties("help-tab:ai", "🧠 ИИ & RAG", active == "ai" ? ButtonStyle.Primary : ButtonStyle.Secondary),
        new ButtonProperties("help-tab:setup", "🏗️ Сервер", active == "setup" ? ButtonStyle.Primary : ButtonStyle.Secondary),
        new ButtonProperties("help-tab:mod", "🛡️ Модерация", active == "mod" ? ButtonStyle.Primary : ButtonStyle.Secondary)
    ]);

    public static InteractionMessageProperties BuildMessage(string? section, bool ephemeral)
    {
        var key = section?.Trim().ToLowerInvariant() ?? "overview";

        return key switch
        {
            "music" => EmbedTheme.Card(
                "🎵 Музыкальный плеер и Радио (Lavalink v4.3 • DAVE E2EE)",
                """
                Доступно **всем участникам** голосовых комнат (или в чате через `!play`, `!radio`, `!skip`, `!stop`, `!now`, `!queue`):

                • **`/play`** `query` — включить песню или плейлист (YouTube, SoundCloud, Яндекс.Музыка, Bandcamp, поиск)
                • **`/radio`** `[station]` — запустить 24/7 радиоволну (`lofi`, `coding`, `synthwave`, `phonk`, `jazz`, `rock`, `chill`, `classical`)
                • **`/now`** — карточка текущего трека, прогресс-бар и интерактивные кнопки плеера
                • **`/queue`** `[page]` — список треков в очереди
                • **`/filter`** `preset` — живые DSP-эффекты (`bassboost`, `nightcore`, `vaporwave`, `8d`, `lofi`, `karaoke`, `tremolo`, `off`)
                • **`/seek`** `position` — перемотка (`1:30`, `+30`, `-15`)
                • **`/pause`** / **`/resume`** / **`/skip`** `[count]` / **`/stop`** — управление воспроизведением
                • **`/shuffle`** / **`/repeat`** `off|track|queue` / **`/volume`** `1..150`
                • **`/remove`** `index` / **`/clear-queue`** — удалить трек или очистить очередь без остановки песни
                """,
                EmbedTheme.Success,
                components: [BuildTabsRow("music")],
                ephemeral: ephemeral),

            "ai" => EmbedTheme.Card(
                "🧠 ИИ-Ассистент, База Знаний (RAG pgvector) и Новости",
                """
                **Для всех участников:**
                • **`/ask`** `question` — задать вопрос с поиском по правилам сервера (`pgvector`) и знаниям ИИ
                • **`/code`** `task` `[language]` — написать, оптимизировать или исправить код
                • **`/history`** `[query]` — найти тему в истории переписки канала или сделать сводку
                • **`/summarize`** `[hours]` — ИИ-выжимка обсуждений канала за выбранные часы
                • **`/ai`** `prompt` *(или `@Бот <вопрос>` в чате)* — универсальный ИИ-помощник

                **База знаний и новости (модераторы и админы):**
                • **`/kb-add`** `code` `title` `content` — добавить правило или FAQ в `pgvector`
                • **`/kb-list`** / **`/kb-delete`** `code` / **`/kb-reindex`** — управление базой знаний
                • **`/news`** `[topic]` / **`/news-setup`** — свежий дайджест новостей через Google Search с веткой обсуждения
                """,
                EmbedTheme.Purple,
                components: [BuildTabsRow("ai")],
                ephemeral: ephemeral),

            "setup" => EmbedTheme.Card(
                "🏗️ Организация сервера и Утилиты сообщества",
                """
                **Сообщество (для всех):**
                • **`/server`** — обзор структуры сервера, ролей и статуса защиты
                • **`/userinfo`** `[user]` — карточка участника (возраст аккаунта, роли, страйки)
                • **`/poll`** `question` `options` — интерактивное голосование с живыми кнопками и шкалой

                **Управление структурой (администраторы):**
                • **`/setup`** `theme` — создать категории, голосовые, текстовые каналы с описаниями и базовые роли
                • **`/organize`** `goal` — предложить план улучшений с кнопками `[Одобрить]` / `[Отклонить]`
                • **`/reset-setup`** `[theme]` — двухэтапная пересборка сервера с защитой от потери каналов
                • **`/voice`** / **`/channel`** / **`/group`** / **`/role`** — быстрое создание комнат, групп и ролей
                """,
                EmbedTheme.Cyan,
                components: [BuildTabsRow("setup")],
                ephemeral: ephemeral),

            "mod" => EmbedTheme.Card(
                "🛡️ Модерация и Безопасность чата",
                """
                **Настройка ИИ-модератора (`ManageGuild`):**
                • **`/mod-setup`** `mod-channel` `[theme]` `[dry-run]` — задать закрытый канал для дайджестов
                • **`/mod-settings`** — настроить пороги уверенности (`MinConfidence`), `DryRun` и лимит авто-банов
                • **`/mod-run`** — запустить внеочередной часовой анализ сообщений

                **Действия модераторов:**
                • **`/mod-scan`** `user` — мгновенный ИИ-аудит сообщений участника за 24ч
                • **`/cases`** `[user]` — история страйков и кейсов модерации
                • **`/warn`** / **`/mute`** / **`/unmute`** / **`/kick`** / **`/ban`** / **`/unban`**
                • **`/clear`** `[count]` `[user]` — быстрая очистка сообщений (до 14 дней)
                • **`/slowmode`** `seconds` / **`/lock`** / **`/unlock`** — анти-спам и блокировка канала
                • **`/announce`** `title` `message` — официальное объявление
                """,
                EmbedTheme.Warning,
                components: [BuildTabsRow("mod")],
                ephemeral: ephemeral),

            _ => EmbedTheme.Card(
                "🤖 Справочник команд Code-Guru",
                "Выберите раздел кнопками ниже или используйте быстрые команды через **`/`**:",
                EmbedTheme.Primary,
                [
                    new EmbedFieldProperties
                    {
                        Name = "🎵 Музыка и Радио (для всех)",
                        Value = "`/play`, `/radio`, `/now`, `/queue`, `/filter`, `/seek`, `/skip`, `/stop`, `/volume`",
                        Inline = false
                    },
                    new EmbedFieldProperties
                    {
                        Name = "🧠 ИИ-Помощник и RAG База знаний",
                        Value = "`/ask`, `/code`, `/history`, `/summarize`, `/ai`, `/kb-add`, `/kb-list`, `/news`",
                        Inline = false
                    },
                    new EmbedFieldProperties
                    {
                        Name = "🏗️ Сервер и Сообщество",
                        Value = "`/poll`, `/userinfo`, `/server`, `/setup`, `/organize`, `/voice`, `/group`, `/channel`, `/role`",
                        Inline = false
                    },
                    new EmbedFieldProperties
                    {
                        Name = "🛡️ Защита и Модерация",
                        Value = "`/mod-setup`, `/mod-settings`, `/mod-scan`, `/cases`, `/warn`, `/mute`, `/kick`, `/ban`, `/clear`, `/lock`",
                        Inline = false
                    }
                ],
                components: [BuildTabsRow("overview")],
                ephemeral: ephemeral)
        };
    }
}

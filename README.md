# 🤖 DiscordGeminiAdmin (Code-Guru)

Умный **Discord-бот модератор, организатор сервера и музыкальный плеер** на базе **.NET 10**, **Clean Architecture**, **Google Gemini AI (`gemini-3.8-flash`)**, **PostgreSQL + `pgvector` (RAG)** и **Lavalink v4.3 (протокол Discord DAVE E2EE)**.

---

## ✨ Ключевые возможности

### 🎵 Музыкальный плеер и 24/7 Радио (Lavalink v4.3 + DAVE E2EE)
- Поддержка **YouTube**, **YouTube Music**, **SoundCloud**, **Bandcamp**, **Twitch**, **Vimeo** и **Яндекс.Музыки** (с автоматическим умным фоллбэком поиска).
- Полная поддержка обязательного протокола сквозного голосового шифрования Discord **DAVE (libdave 0.2.0 + koe 3.2.0)**.
- **Встроенные радиоволны** (`/radio`): `lofi`, `coding`, `synthwave`, `phonk`, `jazz`, `rock`, `chill`, `classical`.
- **Живые DSP аудио-фильтры** (`/filter`): `bassboost`, `nightcore`, `vaporwave`, `8d`, `lofi`, `karaoke`, `tremolo`.
- Полноценное управление очередью (`/queue`, `/shuffle`, `/repeat`, `/seek`, `/volume`, `/remove`, `/clear-queue`), двухрядная панель интерактивных кнопок под плеером и авто-отключение из пустых комнат.
- Защита от SSRF (строгий allowlist публичных музыкальных платформ) и защита от чужого вмешательства из других голосовых комнат (`V103`).

### 🧠 ИИ-Ассистент, Код и RAG База Знаний (`pgvector`)
- **`/ask`**, **`/code`**, **`/history`**, **`/summarize`**, **`/ai`** (и обращения `@Code-Guru` в чате) работают через изолированный read-only порт `IAssistantAi` — защищены от prompt injection и не могут мутировать каналы/роли сервера.
- Полноценная векторная база знаний сервера на **PostgreSQL 17 + `pgvector` (HNSW cosine index)**: `/kb-add`, `/kb-list`, `/kb-delete`, `/kb-reindex` с дедупликацией по `SHA-256` и `L2`-нормализацией эмбеддингов `gemini-embedding-001`.
- **`/news`** и **`/news-setup`** — сбор актуальных IT/технологических новостей с поисковым заземлением **Google Search** и автоматическим созданием ветки обсуждения (`Thread`).

### 🛡️ ИИ-Модератор с предохранителями и обучением на прецедентах
- Ежечасный пакетный анализ сообщений (`HourlyModerationJob`) по строгой JSON-схеме (`Temperature = 0`).
- Многоуровневая защита `ModerationPolicy`: защита владельца/ботов/стаффа (`M101`), обязательная ссылка на реальное правило из RAG (`M103`), порог уверенности `0.95` и доказательств (`M102`), часовой лимит банов (`M104`), безопасный режим `DryRun` (`M105`).
- Автоматическое сохранение решений живых модераторов (`[🔨 Бан]`, `[✅ Игнор]`, `[🔓 Разбанить]`) обратно в `pgvector` как прецедентов.
- Полный набор модераторских команд с гранулярным контролем реальных прав гильдии: `/mod-setup`, `/mod-settings`, `/mod-scan`, `/mod-run`, `/cases`, `/ban`, `/unban`, `/kick`, `/mute`, `/unmute`, `/warn`, `/clear`, `/slowmode`, `/lock`, `/unlock`, `/announce`.

### 🏗️ Организация сервера и утилиты сообщества
- **`/setup`** — быстрое развёртывание категорий, текстовых каналов с карточками правил/описаний, голосовых комнат и базовых ролей.
- **`/organize`** — генерация плана улучшений с превью и кнопками `[✅ Одобрить и применить]` / `[✖️ Отклонить]`.
- **`/reset-setup`** — двухэтапное подтверждение кнопкой (60 сек., только Owner/Administrator) + генерация и валидация плана ИИ **до** удаления старых каналов.
- **`/poll`** — живые интерактивные голосования с кнопками и прогресс-барами; **`/userinfo`** и **`/server`** — аналитика участников и гильдии.

---

## 🏛️ Архитектура

Проект построен по канонам **Clean Architecture** и контролируется собственным Roslyn-анализатором **`DGA0001`** (`severity = error`):

```text
Presentation (NetCord Commands/Buttons/Events)
     │  только через Wolverine IMessageBus
     ▼
Application (UseCases + Ports: AI, Audio, Discord, Knowledge, Persistence)
     │
     ▼
Domain (Aggregates, Vogen Value Objects, ModerationPolicy, Domain Events, Errors)
```

---

## 🚀 Быстрый старт (Docker Compose)

1. Скопируйте шаблон переменных окружения:
   ```bash
   cp .env.example .env
   ```
2. Укажите `Discord__Token`, `Gemini__ApiKey`, `POSTGRES_PASSWORD` и `LAVALINK_PASSWORD` в `.env` (в Discord Developer Portal включите **Message Content Intent** и **Server Members Intent**).
3. Запустите весь стек (`PostgreSQL 17 + pgvector`, `Lavalink 4.3.0`, `DiscordGeminiAdmin`):
   ```bash
   docker compose up -d --build
   ```

---

## 🧪 Сборка и тесты (.NET 10)

```bash
dotnet build DiscordGeminiAdmin.slnx --configuration Release -warnaserror
dotnet test DiscordGeminiAdmin.slnx --configuration Release
```

Подробная документация находится в папке [`docs/`](docs/01-architecture.md).

# 04. Команды Discord, интерактивные кнопки и конфигурация

## 1. Slash-команды Discord

Все ответы бота оформлены в виде стилизованных Discord Embed-карточек (`EmbedTheme`) с интерактивными кнопками, соблюдением лимитов Discord API и гранулярной проверкой реальных прав ролей гильдии (`ModeratorGuard`).

### 🎵 Музыкальный плеер и Радио (для всех участников в голосовых комнатах)
| Команда | Параметры | Use Case | Назначение |
|---|---|---|---|
| `/play` | `query` | `MusicUseCase` | Включить трек или плейлист (YouTube, SoundCloud, Яндекс.Музыка, Bandcamp, поиск) |
| `/radio` | `[station]` | `MusicUseCase` | Включить радиоволну (`lofi`, `coding`, `synthwave`, `phonk`, `jazz`, `rock`, `chill`, `classical`) |
| `/now` | — | `MusicUseCase` | Текущий трек, прогресс-бар, фильтр и 2 ряда кнопок управления |
| `/queue` | `[page]` | `MusicUseCase` | Постраничный список треков в очереди |
| `/filter` | `preset` | `MusicUseCase` | Живые DSP-эффекты (`off`, `bassboost`, `nightcore`, `vaporwave`, `8d`, `lofi`, `karaoke`, `tremolo`) |
| `/seek` | `position` | `MusicUseCase` | Перемотка (`1:30`, `90`, `+30`, `-15`) |
| `/pause` / `/resume` | — | `MusicUseCase` | Пауза и возобновление |
| `/skip` | `[count]` | `MusicUseCase` | Пропуск одного или нескольких треков |
| `/stop` | — | `MusicUseCase` | Остановка плеера, очистка очереди и выход из канала |
| `/shuffle` / `/repeat` / `/volume` | — | `MusicUseCase` | Перемешивание, повтор (`off`, `track`, `queue`), громкость (`1..150%`) |
| `/remove` / `/clear-queue` | `index` | `MusicUseCase` | Удаление отдельного трека или очистка очереди без прерывания текущей песни |

### 🧠 ИИ-Помощник, RAG База Знаний и Новости
| Команда | Параметры | Доступ | Назначение |
|---|---|---|---|
| `/help` | `[section]` | Все участники | Интерактивный справочник с 5 кнопками-вкладками (`overview`, `music`, `ai`, `setup`, `mod`) |
| `/ask` | `question` | Все участники | Вопрос ИИ с поиском по базе знаний сервера (`pgvector` RAG) |
| `/code` | `task`, `[language]` | Все участники | Написание, рефакторинг и разбор кода |
| `/history` | `[query]` | Все участники | Поиск по истории переписки канала или сводка чата |
| `/summarize` | `[hours]` | Все участники | ИИ-саммари буфера сообщений канала за `1..48` часов |
| `/ai` | `prompt` | Все участники | Универсальный безопасный ИИ-ассистент |
| `/kb-add` | `code`, `title`, `content`, `[type]` | `ManageGuild` | Добавить/обновить правило или FAQ в `pgvector` |
| `/kb-list` | — | Модераторы | Список всех правил и прецедентов в RAG |
| `/kb-delete` / `/kb-reindex` | `code` | `ManageGuild` | Удаление документа или переиндексация чанков гильдии |
| `/news` / `/news-setup` | `[topic]`, `[thread]` | Модераторы / Админы | Дайджест свежих новостей через Google Search с веткой обсуждения |

### 🏗️ Организация сервера и Сообщество
| Команда | Параметры | Доступ | Назначение |
|---|---|---|---|
| `/server` | — | Все участники | Обзор структуры гильдии, ролей и статуса RAG |
| `/userinfo` | `[user]` | Все участники | Профиль участника: возраст аккаунта, роли и число кейсов |
| `/poll` | `question`, `options` | Все участники | Живое голосование с кнопками и шкалой процентов |
| `/setup` | `theme`, `[reset]` | `ManageGuild` | Развёртывание категорий, каналов с описаниями и базовых ролей |
| `/organize` | `goal` | `ManageGuild` | План улучшения структуры с кнопками `[✅ Одобрить]` / `[✖️ Отклонить]` |
| `/reset-setup` | `[theme]` | `Administrator` / Владелец | Двухэтапная безопасная пересборка сервера (сначала валидация плана ИИ) |
| `/voice`, `/group`, `/channel`, `/role` | `name`, ... | `ManageChannels` / `ManageRoles` | Быстрое создание комнат, категорий и обычных ролей |

### 🛡️ Модерация и Безопасность
| Команда | Параметры | Доступ | Назначение |
|---|---|---|---|
| `/mod-setup` | `mod-channel`, `[theme]`, `[dry-run]` | `ManageGuild` | Назначение закрытого канала отчётов и тематики |
| `/mod-settings` | `[dry-run]`, `[min-confidence]`, ... | `ManageGuild` | Тонкая настройка `ModerationPolicy` |
| `/mod-scan` / `/mod-run` | `user` | Модераторы / Админы | Ручная ИИ-проверка участника или внеочередной часовой дайджест |
| `/cases` | `[user]` | Модераторы | Журнал кейсов гильдии или история страйков участника |
| `/ban`, `/unban`, `/kick`, `/mute`, `/unmute`, `/warn` | `user`, `[reason]` | Профильное право | Ручные действия модерации с защитой иерархии (`M101`) |
| `/clear`, `/remove-messages-user`, `/remove-messages-after` | `[count]`, `[user]` | `ManageMessages` | Очистка сообщений (до 14 дней) |
| `/slowmode`, `/lock`, `/unlock`, `/announce` | — | `ManageChannels` / `ManageGuild` | Анти-спам, блокировка канала (с сохранением приватности!) и анонсы |

---

## 2. Секции конфигурации (`appsettings.json` / `.env`)

- `ConnectionStrings:DefaultConnection` — строка подключения PostgreSQL 17 (`pgvector`).
- `Discord:Token` — токен Discord-бота.
- `Gemini:ApiKey`, `Gemini:Models:Moderation`, `Gemini:Models:Structure`, `Gemini:Models:News`, `Gemini:Models:Embedding` (`gemini-embedding-001`), `Gemini:EmbeddingDimensions` (`768`).
- `Lavalink:BaseAddress`, `Lavalink:WebSocketAddress`, `Lavalink:Passphrase` — подключение к узлу Lavalink v4.3.
- `AutoBan:Enabled`, `AutoBan:DryRun`, `AutoBan:MinConfidence`, `AutoBan:MinEvidenceMessages`, `AutoBan:MaxPerHour`.
- `Digest:Cron` (`0 * * * *`), `Retention:MessageBufferHours` (`24`–`48`).

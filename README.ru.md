<div align="center">

<img src="integrations/codex/tekla-mcp.svg" width="88" alt="Tekla MCP Server">

# Tekla MCP Server

**Нативный C# (.NET) Model Context Protocol (MCP)-сервер для Tekla Structures (2021–2026).**<br>
Позволяет Claude, Codex, Cursor и другим ИИ-ассистентам читать, анализировать, автоматизировать
скриптами и — после предпросмотра — безопасно править открытые модели и чертежи через Tekla Open API.

[![Release](https://img.shields.io/github/v/release/tempalg1n/tekla-mcp-server?color=1F5FA8)](https://github.com/tempalg1n/tekla-mcp-server/releases)
[![Downloads](https://img.shields.io/github/downloads/tempalg1n/tekla-mcp-server/total?color=1F5FA8)](https://github.com/tempalg1n/tekla-mcp-server/releases)
[![CI](https://github.com/tempalg1n/tekla-mcp-server/actions/workflows/ci.yml/badge.svg)](https://github.com/tempalg1n/tekla-mcp-server/actions/workflows/ci.yml)
[![Tekla Structures 2021–2026](https://img.shields.io/badge/Tekla%20Structures-2021%E2%80%932026-1F5FA8)](#поддерживаемые-версии-tekla)
[![Tools](https://img.shields.io/badge/MCP%20tools-150-555)](docs/tools.md)
[![License: MIT](https://img.shields.io/badge/license-MIT-555)](LICENSE)
[![Glama](https://glama.ai/mcp/servers/tempalg1n/tekla-mcp-server/badges/score.svg)](https://glama.ai/mcp/servers/tempalg1n/tekla-mcp-server)

[Быстрый старт](#быстрый-старт-windows) · [Что умеет](#что-умеет) · [Безопасность](#безопасность) ·
[Инструменты](#инструменты) · [Скиллы](skills/README.md) · [Документация](#документация)

[English](README.md) · Русский

</div>

> [!NOTE]
> **v0.10.0 — активная разработка.** Проверено на живых моделях Tekla 2021, 2023 и 2026;
> инструменты и поведение ещё могут меняться между релизами. Работаете в Tekla 2022, 2024 или 2025?
> [Расскажите, как прошло](#поддерживаемые-версии-tekla).

## Ключевые особенности

- **Нативный C# / .NET** — работает напрямую с Tekla Open API без прослойки на Python/`pythonnet`;
  выпускается в виде готовых Windows-архивов под каждую версию Tekla Structures 2021–2026 и
  кроссплатформенного `net8.0` mock-сервера для CI и локальной разработки без Tekla.
- **Безопасность на живых рабочих моделях** — запись сначала через предпросмотр (`apply=false` по
  умолчанию), режим `TEKLA_MCP_READ_ONLY=1` (66 читающих инструментов), блокировка целевой модели
  через `expectedModelPath`, метка аудита `MCP_ORIGIN` в UDA и песочница C#-скриптов с подтверждением
  по SHA-256.
- **Рассчитан на модели от 400 тыс. объектов** — потоковые и постраничные агрегации, нативный
  поиск `GetObjectsByBoundingBox`, файловый обмен для массовой синхронизации геометрии/UDA и
  практические плейбуки [`skills/tekla-large-models`](skills/tekla-large-models/SKILL.md).
- **150 инструментов в 7 наборах** — 3D-моделирование, арматура, соединения и компоненты, болты и
  сварка, чтение XML Organizer, экспорт IFC4 и проволочных схем, автоматизация чертежей, снимки
  видов и схем, C#-скриптинг Open API; `TEKLA_MCP_TOOLSETS` и `TEKLA_MCP_COMPACT=1` экономят контекст LLM.
- **Лицензия MIT** — свободен для личных и коммерческих инженерных задач.

## Как это работает

```mermaid
flowchart LR
    A["ИИ-ассистент<br/>Claude · Codex · Cursor"] -- "MCP через stdio" --> S["Tekla MCP Server<br/>150 инструментов"]
    S -- "Tekla Open API" --> T["Tekla Structures<br/>открытая модель и чертежи"]
```

Сервер работает на вашем компьютере рядом с Tekla: ассистент вызывает его инструменты, а сервер
отвечает данными из открытой модели. Сам сервер в сеть не ходит — данные модели покидают компьютер
только в том, что ассистент отправляет своему провайдеру.

## Что умеет

- 🔎 **Отвечать и анализировать** — искать и считать объекты, суммировать и группировать вес по
  профилю, материалу, сборке или любому UDA, строить ведомости арматуры, читать XML-шаблоны и
  категории Organizer, искать атрибуты, проверять нумерацию, запускать QA-проверки. Потоково и
  постранично — для моделей от 400 тыс. объектов.
- 📐 **Читать геометрию** — тела деталей с вырезами, точные дуги гнутых элементов, оси, базовые
  точки, объекты опорных IFC-моделей и пакетная конвертация IFC в нативные детали.
- 👁️ **Видеть модель** — снимки живого вида Tekla и открытого чертежа, нумерованные схемы, которые
  рисует сам сервер (бета); ассистент получает их как изображения.
- 📦 **Гонять большие объёмы через файлы** — выгрузка деталей, IFC-объектов, IFC4 и проволочной
  схемы (JSON); запись UDA из файла по GUID.
- 🏗️ **Править модель** — создавать, изменять и удалять детали, арматуру (группы/сетки), болты,
  сварку, соединения и компоненты; задавать UDA; сохранять и переключать модели.
- 📄 **Работать с чертежами** *(экспериментально)* — список и проверки чертежей; создание,
  обновление, выпуск и печать; виды, фильтры видов (`.vi`/`.vi.filter`), размеры, марки и аннотации.
- 🧩 **Дописывать недостающее скриптом** — проверенный политикой C# к Open API; сигнатуры
  ассистент сверяет по справочнику, который сервер строит из вашей Tekla.

**Что можно спросить:**

> «Сгруппируй все детали по `USER_FIELD_1` и покажи вес каждой группы.»<br>
> «Я выделил детали — посчитай их вес по профилям.»<br>
> «Дай радиус, хорду и длину дуги этой гнутой трубы.»<br>
> «Какие сборочные чертежи выпущены, но изменены? Не открывай их.»

## Быстрый старт (Windows)

1. Скачайте zip для **своей** версии Tekla со страницы
   [Releases](https://github.com/tempalg1n/tekla-mcp-server/releases):
   `TeklaMcp.Server-v0.10.0-tekla2021.zip` … `-tekla2026.zip`. Каждый zip собран под одну версию
   Tekla и загружает DLL Tekla из вашей установки.
2. Распакуйте его в папку, не разделяя файлы.
3. Откройте модель в Tekla Structures и добавьте сервер в MCP-клиент:

   ```json
   {
     "mcpServers": {
       "tekla": { "command": "C:\\Tools\\TeklaMcp-tekla2023\\TeklaMcp.Server.exe" }
     }
   }
   ```

4. Попросите ассистента вызвать `tekla_get_connection_info`: он покажет открытую модель и с какой
   Tekla работает сервер.

> [!TIP]
> **Codex:** вместо шага 3 запустите `codex\Install-CodexPlugin.ps1` из zip — он соберёт карточку
> плагина Tekla MCP ([подробнее](docs/setup.md#codex-plugin-card), на английском).<br>
> **Нет Tekla под рукой?** `…-net8.0-mock.zip` (или `dotnet run --project src/TeklaMcp.Server` из
> исходников) отдаёт небольшую синтетическую модель на любой ОС.

Требования, решение проблем и сборка из исходников — [docs/setup.md](docs/setup.md) (на английском).

## Безопасность

| Защита | Как работает |
|---|---|
| **Сначала предпросмотр** | Запись в модель и чертежи по умолчанию идёт с `apply=false`: инструмент возвращает план и ничего не меняет, а ассистент обязан показать план и спросить перед `apply=true`. Сразу выполняются только действия в интерфейсе (выделение, снимок вида). |
| **Честный результат** | Каждая запись сообщает, что произошло, — `outcome` (`planned`, `committed`, `partial`, `unknown`, …) — и куда — `target` (путь модели, процесс Tekla). С `expectedModelPath` запись в другую открытую модель отклоняется до того, как что-либо записано. |
| **Следы и откат** | Созданные и изменённые объекты помечаются UDA `MCP_ORIGIN` (с опциональной меткой `TEKLA_MCP_SESSION_LABEL`); перекрывающиеся записи отклоняются как busy; закоммиченные изменения откатываются Ctrl+Z в Tekla. |
| **Только одобренные скрипты** | По умолчанию скрипты только читают; изменяющий скрипт выполняется лишь с SHA-256 того самого текста, который одобрил пользователь. Доступа к файлам, сети и процессам у скриптов нет. |
| **Режим только для чтения** | `TEKLA_MCP_READ_ONLY=1` оставляет 66 читающих инструментов и дополнительно блокирует запись во время выполнения. У каждого инструмента есть MCP-аннотации: клиент может одобрять чтение без вопросов и спрашивать перед записью. |
| **Ваши папки** | Файловый обмен (включая `tekla_export_ifc` и `tekla_export_wireframe`) работает лишь в папках из `TEKLA_MCP_FILE_ROOT` (по умолчанию `%LOCALAPPDATA%\TeklaMcp\exchange` и папка модели). Экспорт в PDF печатает по пути, показанному в предпросмотре. |

## Инструменты

150 инструментов в семи наборах. `TEKLA_MCP_TOOLSETS` позволяет отдавать только часть наборов, а
`TEKLA_MCP_COMPACT=1` сжимает описания до одной строки (`tekla_describe_tool` отдаёт полную
справку по запросу). Каждый инструмент, фильтры и соглашения — **[docs/tools.md](docs/tools.md)**
(на английском).

| Набор | Инструментов | Что входит |
|---|---:|---|
| `core` | 9 | подключение и готовность, список/выбор экземпляров Tekla (2021–2023), сводка, статус нумерации, свойства проекта, базовые точки, `tekla_describe_tool`, `tekla_report_gap` — всегда включён |
| `model` | 56 | запросы (нативный bbox/phase, `resolve_ids`), свойства, геометрия, оси, опорные IFC-модели и конвертер, сборки, каталоги, UDA, запись деталей/арматуры/соединений/компонентов/болтов/сварки, генераторы, сохранение и открытие модели |
| `analytics` | 14 | подсчёт, сумма и группировка веса, уникальные значения, ведомость арматуры, чтение XML Organizer, поиск атрибутов, обзор UDA, QA-проверки, выделение |
| `files` | 5 | массовая выгрузка деталей и IFC-объектов, запись UDA из файла, экспорт IFC4 (Tekla 2022+), экспорт проволочной схемы JSON |
| `drawings` | 59 | список и проверки чертежей, снимок открытого чертежа, жизненный цикл и PDF, виды, фильтры видов (`.vi`/`.vi.filter`), BOM вида, пересчёт точек, таблицы, размеры, марки, аннотации *(экспериментально)* |
| `scripting` | 5 | поиск по справочнику API, проверка и запуск C#-скриптов |
| `visual` | 2 | `tekla_capture_view`, `tekla_render_schematic` *(бета)* |

Если подходящего инструмента нет, ассистент идёт по лестнице, заложенной в сервер: сначала
специальный инструмент, затем проверенный скрипт, затем `tekla_report_gap` — он готовит черновик
issue.

## Настройка

Все настройки — необязательные переменные окружения, например в блоке `env` клиента:

| Переменная | Для чего |
|---|---|
| `TEKLA_BIN_DIR` | указать папку Tekla Open API, если она не нашлась автоматически |
| `TEKLA_MCP_FILE_ROOT` | задать папки для файловых инструментов (через `;`) |
| `TEKLA_MCP_READ_ONLY` | `1` — только читающие инструменты |
| `TEKLA_MCP_TOOLSETS` | отдавать только часть наборов, например `model,analytics` |
| `TEKLA_MCP_COMPACT` | `1` — сократить описания инструментов (`tekla_describe_tool` отдаёт полные) |
| `TEKLA_MCP_SESSION_LABEL` | пометить параллельные сессии в `activeOperations`, ошибках busy и `MCP_ORIGIN` |

Все переменные — в [docs/setup.md](docs/setup.md#configuration).

## Скиллы для ИИ-агентов

В релизные Windows-архивы упакованы практические плейбуки формата [`agentskills.io`](https://agentskills.io/)
в папке [`skills/`](skills/README.md) (начиная с [`tekla-large-models`](skills/tekla-large-models/SKILL.md)).
Принимаются только скиллы из реальной практики работы с Tekla — не пересказ кода сервера.

## Поддерживаемые версии Tekla

| Tekla Structures | Статус |
|---|---|
| 2021, 2023, 2026 | ✅ проверено мейнтейнерами на живых моделях |
| 2025 | 🟡 используется в работе ([#15](https://github.com/tempalg1n/tekla-mcp-server/issues/15)) |
| 2022, 2024 | ⚪ собрано и компилируется, ещё не запускалось |

Tekla 2024 и новее общаются через другой транспорт (Trimble.Remoting), поэтому переподключение
после перезапуска и переключение экземпляров там пока не работают. Если у вас версия без ✅,
пожалуйста, [откройте issue](https://github.com/tempalg1n/tekla-mcp-server/issues) или
[начните обсуждение](https://github.com/tempalg1n/tekla-mcp-server/discussions) с выводом
`tekla_get_connection_info` — черновик подготовит `tekla_report_gap`.

## Что нового в 0.10.0

- **Крупное обновление 3D, арматуры, Organizer и чертежей** ([#60](https://github.com/tempalg1n/tekla-mcp-server/issues/60), [#51](https://github.com/tempalg1n/tekla-mcp-server/issues/51), [#29](https://github.com/tempalg1n/tekla-mcp-server/issues/29), [#24](https://github.com/tempalg1n/tekla-mcp-server/issues/24), [#25](https://github.com/tempalg1n/tekla-mcp-server/issues/25), [#48](https://github.com/tempalg1n/tekla-mcp-server/issues/48), [#54](https://github.com/tempalg1n/tekla-mcp-server/issues/54), [#20](https://github.com/tempalg1n/tekla-mcp-server/issues/20), [#53](https://github.com/tempalg1n/tekla-mcp-server/issues/53)):
  нативный `GetObjectsByBoundingBox` + фильтр `phase`; `tekla_resolve_ids`; болты и сварка;
  армирование (`tekla_list_rebars`, `tekla_rebar_schedule`, `tekla_create_rebar_group`,
  `tekla_create_rebar_mesh`, `tekla_modify_rebars`); фаски пластин; запись `phase` и серий
  нумерации; `object_group` + `tekla_get/modify_component`; `tekla_list_reference_models`,
  `tekla_list_base_points` и `tekla_convert_reference_objects`; `tekla_get_project_info`;
  чтение XML Organizer; `tekla_export_ifc` (Tekla 2022+) и `tekla_export_wireframe`;
  фильтры видов ОЧ (`.vi`/`.vi.filter`/`.vi.npfilter`); `tekla_transform_drawing_points`,
  `tekla_create_drawing_table`, `tekla_get_drawing_view_bom`, многострочные/символьные марки с
  сохранением шрифта, фиксированный текст, переименование `SectionMark`/`DetailMark`, аудит/замена
  шрифтов; выбор экземпляра (2021–2023) и учёт параллельных записей; `TEKLA_MCP_COMPACT=1` +
  `tekla_describe_tool`; папка `skills/`.
- **Включает все исправления `0.9.2`** ([#58](https://github.com/tempalg1n/tekla-mcp-server/issues/58), [#59](https://github.com/tempalg1n/tekla-mcp-server/issues/59), [#54](https://github.com/tempalg1n/tekla-mcp-server/issues/54), [#56](https://github.com/tempalg1n/tekla-mcp-server/issues/56), [#47](https://github.com/tempalg1n/tekla-mcp-server/issues/47)):
  строгая валидация селекторов, проверки `SetCurrentTransformationPlane()`/`CommitChanges()`, UDA
  уровня чертежа, `activate=true` и `ids`/`externalGuids` в `tekla_capture_view`, фингерпринт
  `.db1` и поля аудита нумерации в экспорте.

> [!IMPORTANT]
> Запись в чертёж с итогом `committed` **ещё не сохранена** — смотрите `drawingSaved`. Вызывайте
> `tekla_save_drawing` после каждого этапа: при повторном открытии модели Tekla теряет
> несохранённые правки чертежей.

Заметки к релизу — [docs/releases/v0.10.0.md](docs/releases/v0.10.0.md), предыдущий —
[v0.9.1](docs/releases/v0.9.1.md), история — [CHANGELOG.md](CHANGELOG.md) (на английском).

## Известные ограничения

- Слой чертежей **экспериментальный**, `tekla_render_schematic` — **бета**.
  `tekla_capture_drawing` проверен вживую на Tekla 2021 и 2026 (на сборочных чертежах с тёмным
  фоном поиск границ листа ещё может откатываться к `scope=visible`, см. [#49](https://github.com/tempalg1n/tekla-mcp-server/issues/49) F12).
- **Ещё не прогонялось на живой Tekla:** итог записи `unknown` при обрыве посреди пакета,
  `tekla_open_model` с `apply=true`, дуги `pointsMode='through'` на Tekla 2021–2025 и локально
  Tekla 2022/2024/2025. Подробности — в [docs/tekla-api-notes.md](docs/tekla-api-notes.md) и
  [CHANGELOG.md](CHANGELOG.md).
- **Несколько экземпляров Tekla:** переключение внутри процесса (`tekla_select_instance`) работает
  на Tekla 2021–2023 (IPC named pipes); на Tekla 2024+ (`Trimble.Remoting`) передавайте
  `expectedModelPath` при записи или запускайте отдельный сервер с `TEKLA_MCP_CHANNEL`.
- **Сканы всей модели** ограничены таймаутом клиента (~60 с) — разбивайте их на страницы через
  `maxObjects` + `cursor`.

Дальше в планах: переподключение и выбор экземпляра для 2024+, запись в Organizer и скорость
сканов на моделях от 400 тыс. объектов — см. [docs/backlog.md](docs/backlog.md).

## Документация

Вся документация — на английском.

| Документ | Что внутри |
|---|---|
| [Setup](docs/setup.md) | установка, MCP-клиенты, карточка Codex, настройка, сборка из исходников |
| [Tools](docs/tools.md) | все инструменты, общие фильтры, правила записи и чертежей, примеры запросов |
| [Architecture](docs/architecture.md) | как устроен сервер и почему |
| [Tekla API notes](docs/tekla-api-notes.md) | находки по Tekla Open API и особенности версий |
| [Contributing](CONTRIBUTING.md) · [AGENTS.md](AGENTS.md) | разработка и соглашения |

## Авторство и лицензия

Разработано с помощью [Claude](https://www.anthropic.com/claude) (Anthropic).
Tekla Structures — продукт [Trimble](https://www.tekla.com/); проект не аффилирован с Trimble и не
одобрен ею. Лицензия [MIT](LICENSE).

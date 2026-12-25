# WinFileOrganizer

[![Windows build](https://github.com/zooki11/winfile-organizer/actions/workflows/windows.yml/badge.svg)](https://github.com/zooki11/winfile-organizer/actions/workflows/windows.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)

WinFileOrganizer наводит порядок в выбранных папках и находит фразы **внутри** документов. Это нативная программа для Windows x64 на C#, .NET 10 и WPF. Поиск идёт локально на компьютере, не отправляет документы наружу и не запускает Office для извлечения текста.

![Окно поиска в WinFileOrganizer с синтетическими документами](docs/search.png)

## Начало работы

1. Скачайте подходящий ZIP-архив из [Releases (`v1.0.0`)](https://github.com/zooki11/winfile-organizer/releases/tag/v1.0.0) (или из артефактов успешного прогона [Windows build](https://github.com/zooki11/winfile-organizer/actions/workflows/windows.yml)) и распакуйте его.
2. Перед запуском при желании сверьте `SHA-256` ниже (`Get-FileHash .\WinFileOrganizer.App.exe -Algorithm SHA256`).
3. Запустите `WinFileOrganizer.App.exe`. Для первого прогона не выключайте **Dry-Run**: добавьте папку на вкладке «Монитор и журнал», затем нажмите «Разобрать сейчас». Журнал покажет, что сделает каждое правило, не создавая каталоги и не изменяя исходные файлы.
4. Проверьте направления в журнале. Когда всё совпадает, выключите Dry-Run и подтвердите ручной запуск или старт фонового наблюдения.

| Артефакт | Что требуется | Размер |
| --- | --- | --- |
| `WinFileOrganizer-v1.0.0-win-x64-framework.zip` | Windows x64 и [.NET 10 Desktop Runtime x64](https://dotnet.microsoft.com/download/dotnet/10.0) | ~1,9 МБ ZIP (~5,8 МБ `.exe`) |
| `WinFileOrganizer-v1.0.0-win-x64-self-contained.zip` | Windows x64. Рантайм включён; устанавливать .NET отдельно не нужно | ~68,2 МБ ZIP (~73,7 МБ `.exe`) |

Оба варианта упакованы как один исполняемый файл (`PublishSingleFile=true`); сторонние лицензии лежат рядом в архиве (`licenses/`, `THIRD_PARTY_NOTICES.md`).

> **Предупреждение Windows SmartScreen:** сборки не подписаны сертификатом подписи кода (EV/OV), поэтому при первом запуске Windows SmartScreen может показать предупреждение *«Система Windows защитила ваш компьютер»*. Используйте сборки только из этого репозитория, проверяйте `SHA-256` или соберите программу из исходников.

### Контрольные суммы `SHA-256` (`v1.0.0`)

| Файл | SHA-256 |
| --- | --- |
| `WinFileOrganizer-v1.0.0-win-x64-framework.zip` | `4D1A6FC022A3213BC67837EAC8FC048BA5FFCC53AB0BAFB285C279588D646A12` |
| `framework/WinFileOrganizer.App.exe` | `C9C9E58E0F99CA7F5C003E6269D196E3D4E8CE7411632D864CCE135D06764B8A` |
| `WinFileOrganizer-v1.0.0-win-x64-self-contained.zip` | `5B7711821BA6A5073DC439C8F82FEC5626060F0FA507B7FB0371E584EA34AAA3` |
| `self-contained/WinFileOrganizer.App.exe` | `602A1F1B29F7EACE2241AC3F7CA2A3CF6533647146427C0A8581523D5ACAA296` |

## Три вкладки

- **Монитор и журнал.** Следит только за добавленными папками, без вложенных каталогов. Старт и пауза, ручной проход, предпросмотр, журнал и откат последней выполненной операции. Наблюдатель ждёт, пока файл перестанет изменяться, и повторяет проверку заблокированных файлов с задержкой.
- **Правила сортировки.** Первое подходящее включённое правило выбирает перенос, копирование или переименование. Фильтры: расширения, маска имени или регулярное выражение, размер в байтах и дата изменения. Есть пресеты для документов, архивов, изображений и счетов/актов.
- **Поиск по документам.** Начинается при наборе запроса, отменяет устаревший поиск и использует локальный кэш прочитанного текста. Ищет по выбранной папке и её подпапкам. Выдаёт контекст совпадения и путь; двойной клик открывает файл, кнопка «Открыть папку» открывает Проводник.

<details>
<summary>Показать монитор и правила</summary>

![Журнал показывает только план сортировки](docs/monitor.png)

![Редактор правил на синтетических примерах](docs/rules.png)

</details>

### Правила и откат

Папка назначения задаётся абсолютным путём или относительно папки исходного файла. Переименование действует только в исходной папке. Шаблон **{yyyy}-{MM}/{name}** раскладывает файлы в папки по месяцу изменения; **{name}** включает расширение, **{stem}** его исключает, **{ext}** выдаёт расширение без точки. Доступны также **{dd}**, **{MM}**, **{yyyy}**. Даты считаются в UTC.

Занятые имена не перезаписываются: WinFileOrganizer подбирает суффикс **(1)**, **(2)** и далее. При откате перенос или переименование возвращает файл по исходному пути; при откате копирования убирается только созданная копия. Программа проверяет содержимое файла назначения перед откатом и не перезаписывает появившийся на исходном месте файл.

Состояние и правила лежат в **%AppData%\WinFileOrganizer\config.json**, журнал выполненных операций в **%AppData%\WinFileOrganizer\journal.json**. Повреждённому конфигу программа пытается оставить копию и загружает безопасные значения. При запуске наблюдение выключено, Dry-Run включён. Сворачивание и закрытие окна отправляют программу в трей; для завершения выберите «Выход» в его меню. **Ctrl + Shift + F** открывает вкладку поиска, если сочетание свободно. Автозапуск через HKCU Run включается только по вашему выбору в окне приложения и сам по себе не включает наблюдение.

### Что ищет WinFileOrganizer

| Форматы | Как читаются |
| --- | --- |
| TXT, MD, CSV, JSON | Обычный текст, включая UTF‑8, Unicode с BOM и Windows‑1251 |
| DOCX | ZIP и `word/document.xml`; только основная часть документа |
| PDF | Текстовый слой через [PdfPig](https://github.com/UglyToad/PdfPig) |

OCR нет: сканы без текстового слоя нужно предварительно распознать. Поиск показывает до 250 совпавших файлов; PDF читается до 500 страниц. Пределы размера: 8 МиБ для текстовых файлов и 64 МиБ для DOCX/PDF. Повреждённые или недоступные документы не прерывают поиск по остальным файлам. Кэш хранится в памяти, не нужен отдельный индекс на диске.

## Архитектура

```mermaid
flowchart LR
    W["WinFileOrganizer.App: WPF, MVVM, трей и Win32"] --> Core
    T["WinFileOrganizer.Tests: xUnit, временные файлы"] --> Core
    subgraph Core["WinFileOrganizer.Core: .NET, без WPF"]
        Watch["FolderWatcherService"] --> Rule["RuleEngine + журнал и Undo"]
        Search["DocumentSearchService"]
        Config["ConfigStore"]
    end
```

| Проект | Назначение |
| --- | --- |
| `WinFileOrganizer.Core` | Правила и безопасные файловые операции, наблюдение, поиск, JSON-настройки |
| `WinFileOrganizer.App` | WPF-интерфейс с MVVM, NotifyIcon, Win32 RegisterHotKey и настройка автозапуска |
| `WinFileOrganizer.Tests` | 16 тестов (xUnit): правила, коллизии, Dry-Run и Undo, блокировка файла, реальный PDF/DOCX/TXT и битый конфиг |

## Собрать и проверить

Требуется Windows и [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
dotnet restore WinFileOrganizer.slnx
dotnet build WinFileOrganizer.slnx -c Release --no-restore
dotnet test WinFileOrganizer.slnx -c Release --no-build
dotnet run --project WinFileOrganizer.App -c Release -- --demo --demo-tab=search
```

Демо загружает только синтетические документы, настройки и журнал из отдельной временной папки. В режиме демонстрации автозапуск недоступен. Все картинки выше сделаны из работающего окна WinFileOrganizer в этом режиме.

Публикация двух Windows x64-версий:

```powershell
.\scripts\Publish-Windows.ps1
```

Скрипт вызывает `dotnet publish -c Release -r win-x64` с `PublishSingleFile=true` и проверяет, что в каждой папке находится ровно один `WinFileOrganizer.App.exe`. Выходные каталоги: `artifacts\publish\framework` и `artifacts\publish\self-contained`. Сборка GitHub Actions на `windows-latest` восстанавливает зависимости, собирает решение, прогоняет тесты и сохраняет оба `.exe`.

Чтобы получить те же снимки с демоданными, выполните `.\scripts\Demo-Screens.ps1` после Release-сборки.

## Лицензия

Код проекта распространяется под лицензией [MIT](LICENSE). Сторонние компоненты и их лицензии: [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

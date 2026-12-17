# AIO-ST — All-in-One Stress Test

**Бесплатное портативное Windows‑приложение для мониторинга датчиков, стресс‑тестов, бенчмарков и диагностики ПК.**
Один исполняемый файл + папка, без установки, без облака, без регистрации. Функционально закрывает повседневные задачи AIDA64 и OCCT: температура, напряжение, частота, загрузка и вентиляторы; стресс‑тесты CPU / RAM / GPU / VRAM / диска / питания / сети; быстрые бенчмарки; SMART‑статус накопителей; журнал событий Windows; HTML‑ и PDF‑отчёт с вердиктом, OSD‑оверлей, трей и алерты.

## Скриншоты

| Обзор | Стресс-тест |
|---|---|
| ![Обзор](docs/screenshots/01-dashboard.png) | ![Стресс-тест](docs/screenshots/02-stress.png) |
| **Бенчмарк** | **Мониторинг** |
| ![Бенчмарк](docs/screenshots/03-benchmark.png) | ![Мониторинг](docs/screenshots/04-monitoring.png) |
| **Отчёт** | **Настройки** |
| ![Отчёт](docs/screenshots/05-report.png) | ![Настройки](docs/screenshots/06-settings.png) |

Тёмная тема (`#14171C`, карточки `#1D222B`, акцент `#4F8CFF`), RU/EN.

## Отчёт для ИИ

Кнопка **«Отчёт для ИИ»** на странице «Отчёт» (или `aio-st report --out report.md`) собирает **один файл** `aio-st-report-<дата-время>.md` в `log\` рядом с exe — его можно отдать любому ИИ-ассистенту (ChatGPT, Claude, DeepSeek и т.п.). Внутри:

- готовый промпт для ИИ (`<!-- ai-instructions -->`): что проверить и как ответить;
- система (железо, ОС, BIOS, ОЗУ, диски, GPU), SMART, журнал событий (ошибки/предупреждения, топ провайдеров, последние записи);
- результаты стресс-тестов: агрегаты (температура min/avg/max, загрузка, частота, пропускная способность, ошибки) и сжатый временной ряд (до 40 точек) — видно перегрев/троттлинг;
- бенчмарки; раздел «Недоступные данные» (что не прочиталось без прав администратора; температура не подменяется чужими датчиками).

Форматы: `.md` (для ИИ), `.json` (машинный, `System.Text.Json` camelCase), `.html` (для человека). CLI: `aio-st report --out report.md [--stress cpu:60] [--format md|html|json]`; `--ai` — алиас md. Кнопка «Открыть папку» — показать файл в проводнике.

## Возможности

- **OSD-оверлей**: «CPU 42°C 37 % | GPU 38°C 12 %» поверх всех окон, перетаскивание, вкл/выкл из меню трея «OSD».
- **Мониторинг датчиков** (LibreHardwareMonitor): CPU, GPU, материнская плата, память, накопители, сеть, контроллеры — температура, напряжение, мощность, загрузка, частота, вентиляторы; история последних 600 сэмплов, min/max за сессию.; **экспорт истории в CSV** (`log\sensors-*.csv (рядом с exe)`); **трей-иконка** с температурой CPU/GPU; **уведомления по порогам** (CPU/GPU, звук + balloon, гистерезис 5 °C, не чаще раза в минуту).
- **Информация о железе** (WMI): плата, BIOS, процессор (ядра/потоки), ОЗУ (объём и модули), диски, видеокарты, ОС, имя хоста.
- **Устройства (PnP)**: список ключевых устройств, проблемные устройства (`ConfigManagerErrorCode != 0`) в отчёте и вердикте.
- **Драйверы**: версии/поставщики/даты драйверов (`Win32_PnPSignedDriver`) — раздел «Драйверы» в HTML/MD/JSON-отчёте.
- **SMART**: модель, тип носителя, объём, состояние здоровья, износ, часы работы, ошибки чтения/записи, температура (NVMe — через CIM-ассоциацию + NVMe Health Log; SATA — через ATA SMART IOCTL).
- **Журнал событий Windows**: ошибки и предупреждения `System` и `Application` за N дней, топ‑5 провайдеров, последние 30 записей.
- **Журнал событий — с пояснениями**: WHEA-ошибки отдельно (зелёный 0 / красный), группы провайдеров с расшифровкой (CAPI2 — сертификаты/ключи, APC — ИБП и напряжение в сети, GPO — сетевой принтер, DCOM — COM-шум, DNS-Client — регистрация имени) — в приложении и отчёте.
- **Здоровье (вердикт в приложении)**: блок светофоров на Dashboard — SMART (износ/ошибки/температура), стресс-тесты (ошибки/троттлинг), датчики (напряжения +12V/+5V/+3.3V, вентиляторы при перегреве, GPU-температура), журнал (WHEA) + общий итог «Всё в норме / Есть замечания / Критические проблемы».
- **SMART без прав администратора**: недоступные счётчики — «н/д» + подсказка и кнопка «Перезапустить от администратора»; тип носителя — по BusType (NVMe/SATA/USB).
- **Стресс-тест**: живые текущие значения и график до/после теста; выбор датчика графика (CPU/GPU: температура, нагрузка, частота); плитки напряжений, вентиляторов, мощностей; блок «Итог» с вердиктом OK / ТРЕВОГА / ТЕМПЕРАТУРА; лог в `log\stress.log (рядом с exe)` + кнопки «Открыть лог» / «Папка лога».
- **Графики**: авто-шкала по датчику (нагрузка 0–100 %, температура 0–100+, +5V 0–10, +12V 0–20, частота/мощность/вентиляторы — по максимуму).
- **Бенчмарк**: пояснения на странице (Mops, MB/s, fps; больше = лучше).
- **Стресс‑тесты**:
  - `cpu` — целочисленные/векторные потоки (SSE2 / AVX / AVX2 / FMA либо авто‑выбор) с проверкой контрольных значений;
  - `cpurem` — CPU + память одновременно;
  - `memory` — выделение процента доступной RAM и случайный доступ с проверкой контрольных значений;
  - `gpu` — OpenGL‑шейдерная нагрузка на видеоядра (FPS в результате; если контекст недоступен — корректный отказ без падения);
  - `vram` — OpenGL VBO‑нагрузка на видеопамять: запись/чтение с проверкой контрольных сумм, MB/s;
  - `disk` — последовательная запись/чтение/проверка файла `stress_io.bin`;
  - `power` — композиция CPU + диск + GPU (если доступно);
  - `network` — Ping + потери;
  - `integer` — целочисленная SIMD-нагрузка (Vector256 int/long: multiply/add/xor) с проверкой контрольных значений;
  - `cache` — нагрузка на кэши L1/L2 (случайные чтения/записи с проверкой сумм);
  - `linpack` — упрощённый HPL-like: LU-факторизация плотной матрицы (double, SIMD) с проверкой NaN/residual;
  - `gpuvariable` — 3D Variable: нагрузка GPU волнами (4 с полная ↔ 25 %);
  - `gpuadaptive` — 3D Adaptive: нагрузка подстраивается под цель ~60 fps (итерации шейдера 1..64);
  - `diskread` / `diskwrite` — диск раздельно: только чтение / только запись (MB/s);
  - **график**: галочки на несколько датчиков сразу (CPU/GPU: температура, нагрузка, частота; RAM; сеть); при смене вида нагрузки галочки переключаются автоматически (сеть → «Сеть», память → RAM, GPU → GPU); разные единицы — каждая серия в своей шкале (ось в %), в легенде — текущее значение;
  - свободная длительность («Своя…», 1–86400 с); **профили** (пресеты + сохранение/удаление в `log\profiles\*.json (рядом с exe)`); «Стоп при первой ошибке» и отдельный лимит «Макс. темп. GPU, °C»;
  - защита от перегрева: остановка при превышении `--max-temp` (CPU — для `cpu`/`memory`/`cpurem`, GPU — для `gpu`/`vram`/`power`), отмена по `Ctrl+C`.
- **Бенчмарки**: CPU single/multi (Mops), память (MB/s), диск (MB/s), GPU (fps), **AES** (MB/s), **SHA-256** (MB/s), **Memory Latency** (ns), **Disk 4K Random** (IOPS); **история замеров** (`log\benchmarks\bench-*.json (рядом с exe)`) и сравнение с прошлым (Δ %, ↑/↓). **Выбор тестов галочками** — можно запустить отдельно CPU / память / диск / GPU / AES / SHA-256 / Latency / 4K (`bench --what ...` в CLI).
- **Отчёт**: самодостаточный HTML (inline CSS, тёмная тема, без JS и внешних ресурсов): Hardware, Devices (PnP), Drivers, SMART, Events, **Датчики** (снимок всех датчиков), Stress, Benchmarks, **Verdict** (полная таблица вердикта: SMART/Стресс/Датчики/Журнал/Диск/Устройства со статусами + сводка); **PDF** (QuestPDF) — `report --format pdf` и кнопка «PDF» в приложении; Markdown/JSON для ИИ (с разделами Вердикт и Датчики).
- **Локализация**: русский и английский (`JsonLocalizer`, ключи в JSON).
- **CLI** `aio-st` для автоматизации и удалённой диагностики.

## Структура репозитория

```
AIO-ST.sln
Directory.Build.props
.plan/AIO-ST-contract.md        контракт разработки (не изменяется)
src/AIO.St.Core/                модели, сервисы: железо, датчики, SMART, события, отчёт, локализация
  Models/                       HardwareInfo, SensorItem, SensorSnapshot, SmartInfo, EventSummary, ReportData...
  Services/                     HardwareCollector, SensorService, SmartService, EventLogService, ReportService, JsonLocalizer
  Localization/                 Strings.ru.json, Strings.en.json (embedded)
src/AIO.St.Stress/              движки стресс‑тестов, StressTestRunner, бенчмарки
  Models/                       StressKind, CpuInstructionSet, StressConfig, StressSample, StressResult, BenchmarkResult
src/AIO.St.App/                 WPF‑приложение (MVVM, тёмная тема)
src/AIO.St.Cli/                 консольный интерфейс aio-st
tests/AIO.St.Tests/             xunit‑тесты
README.md
```

## Требования

- Windows 10/11 x64.
- .NET 8 SDK (для сборки) — `C:\Users\tarasov\.dotnet\dotnet.exe`, если `dotnet` не в PATH:
  `export PATH="/c/Users/tarasov/.dotnet:$PATH"`.
- Для SMART‑данных и части датчиков нужны права администратора (без них приложение работает, просто часть данных будет пустой).

## Сборка

```bash
export PATH="/c/Users/tarasov/.dotnet:$PATH"
cd /c/Users/tarasov/hermesgenius/aio-st
dotnet build AIO-ST.sln -c Release
```

Точечная сборка CLI:

```bash
dotnet build src/AIO.St.Cli/AIO.St.Cli.csproj -c Release
```

## Публикация портативного приложения

```bash
dotnet publish src/AIO.St.App -c Release -r win-x64 --self-contained false -o publish
```

Результат — `publish/AIO.St.App.exe` (нужен установленный .NET 8 Desktop Runtime).

Полностью автономная Portable‑сборка — **один файл ~73 МБ, .NET не нужен**:

```bash
dotnet publish src/AIO.St.App -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true \
  -p:IncludeNativeLibrariesForSelfExtract=true -o publish_portable
```

На выходе — `publish_portable/AIO.St.App.exe` (та же сборка отдаётся артефактом CI `AIO-ST-portable-win-x64`). Иконка приложения — `Assets/App.ico`.

CLI можно опубликовать так:

```bash
dotnet publish src/AIO.St.Cli -c Release -r win-x64 --self-contained false -o publish-cli
```

Автономный CLI — **один файл `aio-st.exe` (~36 МБ), .NET не нужен** (удобно носить на флешке / запускать из WinPE):

```bash
dotnet publish src/AIO.St.Cli -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -o publish_cli
```

Артефакт CI: `aio-st-cli-win-x64`.

## Тесты

```bash
dotnet test tests/AIO.St.Tests -c Release
```

Покрытие: открытие/обновление `SensorService` без исключений, содержимое HTML‑отчёта (заголовок, разделы, экранирование `<script>`), `CpuStressEngine` (1 с, без ошибок), `StressTestRunner.RunAsync` (Kind=Cpu), `JsonLocalizer` (ru ≠ en, неизвестный ключ → ключ), значения по умолчанию `StressConfig`. Тесты не требуют прав администратора и наличия датчиков.

## CLI — примеры

Запуск из исходников (`dotnet run`) или готовым `aio-st.exe`:

```bash
dotnet run --project src/AIO.St.Cli -c Release -- info
dotnet run --project src/AIO.St.Cli -c Release -- sensors
dotnet run --project src/AIO.St.Cli -c Release -- sensors --json
dotnet run --project src/AIO.St.Cli -c Release -- smart
dotnet run --project src/AIO.St.Cli -c Release -- events --days 7
dotnet run --project src/AIO.St.Cli -c Release -- stress --kind cpu --seconds 60
dotnet run --project src/AIO.St.Cli -c Release -- stress --kind cpurem --seconds 120 --max-temp 85 --json
dotnet run --project src/AIO.St.Cli -c Release -- stress --kind memory --seconds 30 --threads 4 --instr avx2
dotnet run --project src/AIO.St.Cli -c Release -- report --out report.html
dotnet run --project src/AIO.St.Cli -c Release -- report --out report.html --stress cpu:60
dotnet run --project src/AIO.St.Cli -c Release -- bench --what cpu
dotnet run --project src/AIO.St.Cli -c Release -- bench
```

### Команды

| Команда | Назначение |
|---|---|
| `info` | Информация о железе и ОС (WMI) |
| `sensors [--json]` | Текущие датчики (таблица или JSON) |
| `smart` | Таблица SMART накопителей |
| `events [--days N]` | Ошибки/предупреждения журналов System и Application (N по умолчанию 7) |
| `stress --kind cpu\|cpurem\|memory\|gpu\|vram\|disk\|power\|network [--seconds 60] [--threads N] [--max-temp C] [--instr auto\|sse2\|avx\|avx2\|fma] [--json]` | Стресс‑тест; прогресс печатается раз в секунду, `Ctrl+C` — досрочная остановка |
| `report --out path.html [--format html|md|json|pdf] [--stress cpu:60]` | Собрать отчёт (Hardware, SMART, Events, Stress, Verdict, Devices, Drivers) и сохранить в нужном формате |
| `bench [--what cpu\|mem\|disk]` | Бенчмарки (по умолчанию все три) |

Коды возврата: `0` — успех, `1` — ошибка аргументов (неизвестная команда/параметр, неверное значение), `2` — исключение при выполнении (сообщение в stderr в виде `ERR: ...`). Вывод в UTF‑8, кириллица отображается корректно в Windows Terminal, PowerShell 7 и cmd (после `chcp 65001`).

## Лицензия

MIT. См. `LICENSE` (свободное использование, изменение и распространение с сохранением уведомления об авторских правах; ПО предоставляется «как есть», без гарантий).

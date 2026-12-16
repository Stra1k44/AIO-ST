# AIO-ST — All-in-One Stress Test

**Бесплатное портативное Windows‑приложение для мониторинга датчиков, стресс‑тестов, бенчмарков и диагностики ПК.**
Один исполняемый файл + папка, без установки, без облака, без регистрации. Функционально закрывает повседневные задачи AIDA64 и OCCT: температура, напряжение, частота, загрузка и вентиляторы; стресс‑тесты CPU / RAM / GPU / диска / питания / сети; быстрые бенчмарки; SMART‑статус накопителей; журнал событий Windows; HTML‑отчёт с вердиктом.

> **Скриншот (описание).** Тёмное окно (`#14171C`) с левой навигацией: **Dashboard, Stress, Benchmark, Monitoring, Report, Settings** (акцентный цвет `#4F8CFF`, карточки `#1D222B`, скругления 10px, шрифт Segoe UI). `Dashboard` — карточки «Железо», таблица SMART, топ провайдеров событий и кнопка «Обновить». `Stress` — выбор вида нагрузки, длительности (15/30/60/120 мин) и лимита температуры, кнопки Start/Stop, живой график температуры и загрузки, прогресс‑бар. `Monitoring` — таблица датчиков с обновлением раз в секунду и графиком по выбранному датчику. `Report` — кнопка формирования HTML‑отчёта и «Открыть». `Settings` — язык (RU/EN), тема, интервал опроса.

## Возможности

- **Мониторинг датчиков** (LibreHardwareMonitor): CPU, GPU, материнская плата, память, накопители, сеть, контроллеры — температура, напряжение, мощность, загрузка, частота, вентиляторы; история последних 600 сэмплов, min/max за сессию.
- **Информация о железе** (WMI): плата, BIOS, процессор (ядра/потоки), ОЗУ (объём и модули), диски, видеокарты, ОС, имя хоста.
- **SMART**: модель, тип носителя, объём, состояние здоровья, износ, часы работы, ошибки чтения/записи, температура.
- **Журнал событий Windows**: ошибки и предупреждения `System` и `Application` за N дней, топ‑5 провайдеров, последние 30 записей.
- **Стресс‑тесты**:
  - `cpu` — целочисленные/векторные потоки (SSE2 / AVX / AVX2 / FMA либо авто‑выбор) с проверкой контрольных значений;
  - `cpurem` — CPU + память одновременно;
  - `memory` — выделение процента доступной RAM и случайный доступ с проверкой контрольных значений;
  - `gpu` — OpenGL‑нагрузка (если контекст недоступен — корректный отказ без падения);
  - `disk` — последовательная запись/чтение/проверка файла `stress_io.bin`;
  - `power` — композиция CPU + диск + GPU (если доступно);
  - `network` — Ping + потери;
  - защита от перегрева: остановка при превышении `--max-temp` (по датчикам CPU), отмена по `Ctrl+C`.
- **Бенчмарки**: CPU (одно и все ядра, Mops), память (MB/s), диск (запись/чтение, MB/s).
- **Отчёт**: самодостаточный HTML (inline CSS, тёмная тема, без JS и внешних ресурсов): Hardware, SMART, Events, Stress, Benchmarks, Verdict.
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

Результат — `publish/AIO.St.App.exe` (нужен установленный .NET 8 Desktop Runtime; для полностью автономной сборки замените `--self-contained false` на `true`).

CLI можно опубликовать так:

```bash
dotnet publish src/AIO.St.Cli -c Release -r win-x64 --self-contained false -o publish-cli
```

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
| `stress --kind cpu\|cpurem\|memory\|gpu\|disk\|power\|network [--seconds 60] [--threads N] [--max-temp C] [--instr auto\|sse2\|avx\|avx2\|fma] [--json]` | Стресс‑тест; прогресс печатается раз в секунду, `Ctrl+C` — досрочная остановка |
| `report --out path.html [--stress cpu:60]` | Собрать отчёт (Hardware, SMART, Events, Stress, Verdict) и сохранить HTML |
| `bench [--what cpu\|mem\|disk]` | Бенчмарки (по умолчанию все три) |

Коды возврата: `0` — успех, `1` — ошибка аргументов (неизвестная команда/параметр, неверное значение), `2` — исключение при выполнении (сообщение в stderr в виде `ERR: ...`). Вывод в UTF‑8, кириллица отображается корректно в Windows Terminal, PowerShell 7 и cmd (после `chcp 65001`).

## Лицензия

MIT. См. `LICENSE` (свободное использование, изменение и распространение с сохранением уведомления об авторских правах; ПО предоставляется «как есть», без гарантий).

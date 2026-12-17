# AIO-ST — All-in-One Stress Test

**Контракт для параллельной разработки.** Читать первым. Этот файл — единственный источник истины по именам, интерфейсам и границам файлов.

## Продукт

Бесплатное, портативное (один exe + папка) Windows-приложение: **мониторинг датчиков + стресс-тесты + бенчмарки + диагностика + отчёты**.
Цель — закрыть функциональность AIDA64 + OCCT (мониторинг, стресс-тесты, бенчмарки, отчёт), без установки, без облака.

## Стек

- C# / **.NET 8** (`net8.0`; WPF-проект — `net8.0-windows`), x64.
- WPF + MVVM (CommunityToolkit.Mvvm).
- NuGet (фиксированные версии, других пакетов не добавлять):
  - `LibreHardwareMonitorLib` 0.9.4 — датчики (CPU/GPU/MB/RAM/Storage/Network/PSU);
  - `System.Management` 8.0.0 — WMI (железо, SMART);
  - `System.Diagnostics.EventLog` 8.0.1 — журналы событий;
  - `CommunityToolkit.Mvvm` 8.2.2 — только WPF-проект;
  - тесты: `Microsoft.NET.Test.Sdk` 17.11.0, `xunit` 2.9.0, `xunit.runner.visualstudio` 2.8.2.
- Сборка: `C:\Users\tarasov\.dotnet\dotnet.exe build AIO-ST.sln -c Release` (dotnet в PATH может отсутствовать — использовать полный путь).

## Решение и проекты

```
AIO-ST.sln
Directory.Build.props
.plan/AIO-ST-contract.md          <- этот файл (не трогать)
src/AIO.St.Core/                   <- Owner: child-1 (Core)
src/AIO.St.Stress/                 <- Owner: child-2 (Stress)
src/AIO.St.App/                    <- Owner: child-3 (App, WPF)
src/AIO.St.Cli/                    <- Owner: child-4 (Cli)
tests/AIO.St.Tests/                <- Owner: child-4 (Cli)
README.md                          <- Owner: child-4 (Cli)
```

**Правило границ:** каждый пишет ТОЛЬКО в свои файлы. `AIO-ST.sln`, `Directory.Build.props`, `.plan/`, все `*.csproj`, `.gitignore` — созданы оркестратором и НЕ изменяются детьми. Новые файлы в чужих проектах не создавать.

## Пространства имён и модели (Core — общие для всех)

`namespace AIO.St.Core.Models` (child-1, папка `Models/`). Эти типы используют Stress, App и Cli. Имена и поля — как ниже, без переименований.

```csharp
public sealed class HardwareInfo {
    public string BoardManufacturer, BoardProduct, BiosVersion, BiosDate;
    public string CpuName; public int CpuCores, CpuThreads;
    public double RamTotalGb; public string RamModules;      // "BANK0: 4 GB Patriot 2133; ..."
    public string Disks;   // "Samsung 870 QVO 2TB (SATA, 1863 GB)"
    public string Gpus;    // "Intel HD Graphics 630 (driver 26.20.100.7528)"
    public string OsCaption, OsBuild, HostName;
}
public enum SensorKind { Temperature, Voltage, Power, Load, Clock, Fan, Data }
public sealed class SensorItem {
    public string Hardware;   // "CPU Package", "GPU Core", "Motherboard"
    public SensorKind Kind; public string Name; public double Value; public string Unit;
    public double Min, Max;   // за сессию
}
public sealed class SensorSnapshot { public DateTime Time; public List<SensorItem> Sensors; }
public sealed class SmartInfo {
    public string Model; public string MediaType; public long SizeGb; public string Health;
    public long PowerOnHours, Wear, ReadErrors, WriteErrors; public int TemperatureC;
}
public sealed class EventSummary {
    public int TotalErrors, TotalWarnings; public List<string> TopProviders; // "WHEA: 2", "Kernel-Power: 1"
    public List<EventItem> Items; // последние 30: Time, Provider, Id, Level, Message
}
public sealed class EventItem { public DateTime Time; public string Provider; public int Id, Level; public string Message; }
public sealed class ReportData {
    public DateTime Generated; public HardwareInfo Hardware; public List<SmartInfo> Smart;
    public EventSummary Events; public List<StressResult> Stress; public List<BenchmarkResult> Benchmarks;
    public List<string> Verdict; // "Диск: OK — износ 0%, 29 ч", ...
}
```

## Core (child-1) — `src/AIO.St.Core/**`

Интерфейсы (namespace `AIO.St.Core.Services`), реализации там же:

```csharp
public interface IHardwareCollector { HardwareInfo Collect(); }
public interface ISensorService : IDisposable {
    void Open(); void Update();               // Open — включить нужные группы Monitor; Update — опрос + история
    IReadOnlyList<SensorItem> GetAll();
    SensorSnapshot GetSnapshot();
    IReadOnlyList<SensorSnapshot> GetHistory();   // последние 600 сэмплов (кольцевой буфер)
    long UpdateCount { get; }
}
public interface ISmartService { List<SmartInfo> Collect(); }
public interface IEventLogService { EventSummary Collect(int days = 7); }
public interface IReportService { string BuildHtml(ReportData data); void SaveHtml(ReportData data, string path); }
public interface ILocalizer { string L(string key); string this[string key] { get; } string Culture { get; set; } }
```

Классы:
- `HardwareCollector : IHardwareCollector` — WMI `Win32_BaseBoard`, `Win32_BIOS`, `Win32_Processor`, `Win32_PhysicalMemory`, `Win32_DiskDrive`, `Win32_VideoController`, `Win32_OperatingSystem`, `Environment.MachineName`.
- `SensorService : ISensorService` — `LibreHardwareMonitor.Hardware.Computer` (IsCpuEnabled, IsGpuEnabled, IsMotherboardEnabled, IsMemoryEnabled, IsStorageEnabled, IsNetworkEnabled, IsControllerEnabled=true). В `Open()` — открыть один раз; в `Update()` — обойти `computer.Hardware` рекурсивно (Update() каждого), собрать `ISensor` (SensorType: Temperature→Temperature, Voltage→Voltage, Power→Power, Load→Load, Clock→Clock, Fan→Fan, Data→Data), значение `sensor.Value` (если null — пропустить). Min/Max вести в словаре по ключу `Hardware||Name`. `UpdateCount` растёт на каждый Update. Не падать, если датчик не отдаётся (try/catch внутри).
- `SmartService : ISmartService` — `MSFT_PhysicalDisk`/`StorageReliabilityCounter` через WMI (`root/Microsoft/Windows/Storage`): `MSFT_PhysicalDisk` (FriendlyName, MediaType, Size, HealthStatus, DeviceId) и `MSFT_StorageReliabilityCounter` (Wear, PowerOnHours, ReadErrorsTotal, WriteErrorsTotal, Temperature), связать по `DeviceNumber`/`DeviceId` (связь через `MSFT_Disk` → `DeviceNumber`; если связь не найдена — заполнить что есть, не падать).
- `EventLogService : IEventLogService` — `System` и `Application` за N дней, Level Error(1)/Critical(2)/Warning(3); агрегат `TopProviders` (топ-5: `Провайдер: N`), `Items` — последние 30 (Message обрезать до 300 символов).
- `ReportService : IReportService` — самодостаточный HTML (inline CSS, тёмная тема, `<title>AIO-ST Report</title>`, разделы: Hardware, SMART, Events, Stress, Benchmarks, Verdict), экранировать HTML (`System.Net.WebUtility.HtmlEncode`), без внешних ресурсов и без JS.
- `JsonLocalizer : ILocalizer` — `Localization/Strings.ru.json`, `Localization/Strings.en.json` (embedded resource; ключ→строка). Метод `L(key)` возвращает current culture (ru по умолчанию, если ru-культура или не en), fallback: ключ. Культура задаётся свойством `Culture` ("ru"/"en"). Если JSON не читается — вернуть ключ, не падать.

Требования: `Core.csproj` уже создан, все `*.cs` класть в `src/AIO.St.Core/<папка>/`. Никаких `Main`/Exe. Сборка: `dotnet build src/AIO.St.Core/AIO.St.Core.csproj -c Release`.

## Stress (child-2) — `src/AIO.St.Stress/**`, namespace `AIO.St.Stress`

Типы (namespace `AIO.St.Stress.Models`):

```csharp
public enum StressKind { Cpu, CpuRam, Memory, Gpu, Disk, Power, Network }
public enum CpuInstructionSet { Auto, Sse2, Avx, Avx2, Fma }
public sealed class StressConfig {
    public StressKind Kind; public TimeSpan Duration;
    public int Threads = 0;            // 0 = по числу логических ядер
    public double MaxTemperatureC = 90; // 0 = без лимита
    public CpuInstructionSet InstructionSet = CpuInstructionSet.Auto;
    public double MemoryPercent = 50;   // для Memory/CpuRam
    public string DiskPath = "";        // пусто = диск системного каталога
    public string NetworkHost = "8.8.8.8";
}
public sealed class StressSample { public double Seconds; public double CpuLoadPct, CpuTempC, CpuClockMhz, CpuPowerW, GpuLoadPct, GpuTempC, RamUsedPct, ThroughputMbps; }
public sealed class StressResult {
    public StressKind Kind; public TimeSpan Duration; public int Errors;
    public double MinTempC, MaxTempC, AvgTempC; public double AvgCpuLoadPct, AvgCpuClockMhz;
    public double ThroughputAvg; public string ThroughputUnit;  // "MB/s" | "Mbps" | ""
    public List<StressSample> Samples; public bool StoppedByTemperature; public string Summary;
}
```

Интерфейс и классы:

```csharp
public interface IStressEngine {
    StressKind Kind { get; }
    StressResult Run(StressConfig config, IProgress<StressSample> progress, CancellationToken ct);
}
```

- `CpuStressEngine` (Kind=Cpu): N потоков (Threads=0→Environment.ProcessorCount) в цикле считают: `System.Runtime.Intrinsics.Vector256<double>` (AVX2/FMA — `Vector256.FusedMultiplyAdd`), `Vector128<float>` (Sse2), либо scalar. InstructionSet.Auto выбирает лучший доступный (`Avx2.IsSupported ? Avx2 : Sse2`). Каждые 100 мс — выработка (проверка ошибок: сравнение с ожидаемым значением `vector` — считать несовпадения как Errors). Никаких внешних библиотек.
- `MemoryStressEngine` (Kind=Memory): выделить `MemoryPercent`% доступной RAM блоками по 64 МБ (byte[]), случайный доступ (pointer-chase/рандомные индексы) + запись контрольного значения и проверка чтения — расхождения → Errors. Уважать `MaxTemperatureC` (проверять через WMI `Win32_Processor` LoadPercentage? Для температуры: MSAcpi_ThermalZoneTemperature — если недоступно, игнор; основной стоп по температуре делает `StressTestRunner` через `ISensorService`, если передан). 
- `CpuRamStressEngine` (Kind=CpuRam): одновременно CPU-потоки и Memory-нагрузка.
- `GpuStressEngine` (Kind=Gpu): попытка OpenGL-нагрузки через P/Invoke (`opengl32.dll`: wglCreateContext, вызов `glClear`/`glDrawArrays` в цикле на контексте окна? — в консольном проекте сложно). **Допустимое упрощение:** если контекст/инициализация не удалась — вернуть StressResult с `Errors=0`, `Summary="GPU test not supported on this system (OpenGL context unavailable)"`, `Samples` пустой, без исключения. (Программный 3D-стресс — задача второй итерации.)
- `DiskStressEngine` (Kind=Disk): файл `stress_io.bin` в `DiskPath` (или `Environment.CurrentDirectory`), буфер 64 МБ (рандомные байты), запись/чтение/удаление в цикле; считать ошибки IOException; throughput = MB/s.
- `PowerStressEngine` (Kind=Power): CPU-потоки + Disk/GPU(если доступно) одновременно (композиция; при недоступности GPU — CPU+Disk).
- `NetworkStressEngine` (Kind=Network): `Ping` (System.Net.NetworkInformation) к `NetworkHost` каждые 200 мс (ошибки = потерянные), если `NetworkHost` не пингуется — ошибка, но не падать; throughput Mbps (по возможности через TCP-соединение? допускается 0).
- `StressTestRunner` (namespace `AIO.St.Stress`): 

```csharp
public sealed class StressTestRunner {
    public StressTestRunner(ISensorService sensors);  // sensors может быть null
    public Task<StressResult> RunAsync(StressConfig config, IProgress<StressSample> progress, CancellationToken ct);
    public static IReadOnlyList<StressKind> SupportedKinds { get; }
}
```
Runner: выбирает engine по Kind; в общем цикле (каждые 200 мс) снимает `sensors?.Update()` и заполняет `StressSample` (CpuTempC = макс. Temperature среди Sensor о том hardware CPU; CpuLoadPct = Load «CPU Total»/«CPU Package», CpuClockMhz = Clock «CPU Core» max, CpuPowerW = Power «CPU Package», GpuLoadPct/GpuTempC аналогично по GPU hardware; RamUsedPct — Available MB из WMI или sensor; ThroughputMbps — из engine через прогресс). Проверка `MaxTemperatureC`: если `CpuTempC > MaxTemperatureC` — `StoppedByTemperature=true`, отмена. `Errors` — сумма из engine + если engine бросил исключение (не ронять). По завершении — `Min/Max/AvgTempC`, `AvgCpuLoadPct`, `AvgCpuClockMhz`, `ThroughputAvg`, `Summary` (короткая строка: "CPU: 100% load, 62.3°C avg, 0 errors").

**Устойчивость:** никакой метод не должен ронять процесс необработанным исключением — всё в try/catch, ошибки в `Errors`/`Summary`.

## App (child-3, WPF) — `src/AIO.St.App/**`, namespace `AIO.St.App`

`App.xaml`, `App.xaml.cs`, `MainWindow.xaml`. Тёмная тема (ResourceDictionary `Themes/Dark.xaml`), шрифт Segoe UI, минималистичный «дизайнерский» вид (акцент #4F8CFF, фон #14171C, карточки #1D222B, скругления 10px).
Навигация слева: **Dashboard, Stress, Benchmark, Monitoring, Report, Settings** (кнопки; контент — `ContentControl` с `View` по навигации).
- **DashboardView**: карточки: железо (из `IHardwareCollector`), SMART (таблица `ISmartService`), события (топ провайдеров), кнопка «Обновить».
- **StressView**: выбор `StressKind` (ComboBox из `StressTestRunner.SupportedKinds`), длительность (15/30/60/120 мин, ComboBox), `MaxTemperatureC` (TextBox/NumberBox), кнопки Start/Stop; график (`SimpleChart` — свой контрол: Canvas/DrawingVisual, линии temp/load), прогресс-бар, текущие значения, лог `Summary` по завершении. Запуск через `StressTestRunner.RunAsync` с `Progress<StressSample>` и `CancellationTokenSource`.
- **BenchmarkView**: кнопка «Run benchmark» — CPU (SP/MP: простые циклы с `Stopwatch`, результат Mops), Memory (копирование/рандом — MB/s), Disk (запись/чтение 256 МБ — MB/s); результат — таблица `BenchmarkResult` (в `Core.Models`? **нет** — тип `BenchmarkResult` определить в `AIO.St.Stress.Models` (child-2) с полями `Name, Score, Unit, Details`; App его использует).
- **MonitoringView**: таблица датчиков из `ISensorService.GetAll()` (Hardware, Name, Value, Unit, Min, Max) с автообновлением (DispatcherTimer 1 с) + `SimpleChart` по выбранному датчику.
- **ReportView**: кнопка «Сформировать отчёт» → `ReportService.BuildHtml(ReportData)` → сохранить `%TEMP%\aio-st-report.html`, показать путь и кнопку «Открыть» (`Process.Start` с UseShellExecute=true).
- **SettingsView**: язык (RU/EN, `ILocalizer.Culture`), тема (тёмная), интервал опроса.

Все строки UI — через `ILocalizer` (`L("key")`), ключи добавить в `Strings.ru.json`/`Strings.en.json` **в Core нельзя** (это файлы child-1) → child-3 создаёт `Localization/AppStrings.ru.json`/`AppStrings.en.json` в App и свой `AppLocalizer`/или использует `JsonLocalizer` из Core, если удобно. Требование: при Culture=ru интерфейс русский, en — английский.

`MainWindow.xaml.cs` создаёт сервисы вручную (без DI-контейнера): `new HardwareCollector()`, `new SensorService()`, `new SmartService()`, `new EventLogService()`, `new ReportService()`, `new JsonLocalizer()`, `new StressTestRunner(sensorService)`; ViewModel'и — `CommunityToolkit.Mvvm.ComponentModel.ObservableObject` с `[ObservableProperty]`/`[RelayCommand]`.

## Cli (child-4) — `src/AIO.St.Cli/**`, namespace `AIO.St.Cli`

`OutputType=Exe`, `args`-парсинг вручную. Команды:
```
aio-st info                      # железо (HardwareInfo) в консоль
aio-st sensors [--json]          # датчики (SensorService: Open/Update/GetAll)
aio-st smart                     # SMART таблица
aio-st events [--days 7]         # события
aio-st stress --kind cpu|cpurem|memory|gpu|disk|power|network [--seconds 60] [--threads N] [--max-temp C] [--instr auto|sse2|avx|avx2|fma] [--json]
aio-st report --out path.html [--stress cpu:60]   # собрать ReportData (Hardware, Smart, Events, Stress) и сохранить HTML
aio-st bench [--what cpu|mem|disk]
```
Коды возврата: 0 — успех, 1 — ошибка аргументов, 2 — исключение. Вывод — UTF‑8 (Console.OutputEncoding = UTF8 для кириллицы). Любая команда не должна падать необработанным исключением — писать `ERR: ...`.

`tests/AIO.St.Tests/**` (xunit, `AIO.St.Tests.csproj` уже создан): тесты:
- `SensorService` открывается/обновляется (не бросает; `UpdateCount` растёт);
- `ReportService.BuildHtml` содержит `<title>AIO-ST Report</title>`, `Hardware`, `SMART`, `Verdict` и экранирует `<script>`;
- `CpuStressEngine.Run` 1 с: `Duration`>0, `Errors==0`, `AvgCpuLoadPct`≥0, `Samples.Count`≥1;
- `StressTestRunner.RunAsync` (Cpu, 2 с) возвращает `StressResult` с `Kind==Cpu`;
- `JsonLocalizer`: ru/en ключи возвращают разные строки, неизвестный ключ → сам ключ;
- `StressConfig` значения по умолчанию.
Тесты должны проходить: `dotnet test tests/AIO.St.Tests -c Release`.

`README.md`: что это, скриншот-описание, возможности, сборка (`dotnet build`), publish (`dotnet publish src/AIO.St.App -c Release -r win-x64 --self-contained false`), CLI примеры, структура, лицензия MIT. На русском.

## Приёмка (оркестратор проверяет сам)

1. `dotnet build AIO-ST.sln -c Release` — 0 ошибок (warnings допустимы).
2. `dotnet test tests/AIO.St.Tests -c Release` — все зелёные.
3. `dotnet run --project src/AIO.St.Cli -c Release -- info` — печатает железо без исключений.
4. `dotnet run --project src/AIO.St.Cli -c Release -- stress --kind cpu --seconds 5` — печатает результат, `Errors=0`.
5. `dotnet publish src/AIO.St.App -c Release -r win-x64 --self-contained false -o publish` — exe создан.

## Запреты

- Не добавлять NuGet-пакеты вне списка. Не менять чужие файлы и `*.csproj`/`.sln`/`.plan`. Не коммитить (git — оркестратор). Не трогать ничего вне `C:\Users\tarasov\hermesgenius\aio-st`. Не использовать символы-плейсхолдеры шаблонов в ответах. Ошибки не глотать молча: логировать в `Summary`/stderr.

---

# AIO-ST v0.2 — отчёт для ИИ (AI Report)

Цель: пользователь нажимает кнопку/команду и получает **один файл** (Markdown `.md`), который отдаёт своему ИИ-ассистенту: тот анализирует и отвечает, что не так с ПК.

## Core (namespace `AIO.St.Core.Services`)

```csharp
public interface IAiReportBuilder {
    string BuildMarkdown(ReportData data);   // человекочитаемый .md с инструкцией для ИИ
    string BuildJson(ReportData data);       // компактный машинный JSON (валидный)
    void Save(ReportData data, string path, bool json = false);
}
```
Реализация `AiReportBuilder` (namespace AIO.St.Core.Services). Структура Markdown:
1. `# AIO-ST Diagnostic Report` + дата.
2. Блок `<!-- ai-instructions --> ... <!-- /ai-instructions -->` с русским промптом: «Ты — опытный инженер-диагност ПК. Ниже отчёт AIO-ST (железо, SMART, журнал событий, стресс-тесты, бенчмарки). Проанализируй и ответь по-русски: 1) признаки неисправности (перегрев, троттлинг, ошибки тестов, деградация диска, нестабильность питания/сети) с цифрами; 2) насколько данным можно верить (чего не хватает); 3) что проверить/сделать дальше. Не выдумывай отсутствующих данных.»
3. `## Система` — из `HardwareInfo` (HostName, OsCaption+OsBuild, Board, BIOS, CPU, RAM+RamModules, Disks, Gpus).
4. `## SMART` — таблица (Модель | Тип | Объём ГБ | Здоровье | Часы | Износ % | Ошибки чт. | Ошибки зап. | Темп. °C) или «нет данных».
5. `## Журнал событий (N дней)` — ошибок/предупреждений, топ провайдеров, таблица до 15 последних (Время | Провайдер | Уровень | Сообщение обрезано до 200 симв.).
6. `## Стресс-тесты` — по каждому `StressResult`: заголовок `### <KindLabel> (<длительность>) — <Summary>`, затем `- Температура: min / avg / max °C (лимит)`, `- Загрузка CPU avg %`, `- Частота CPU avg MHz (min/max)`, `- Пропускная способность: <ThroughputAvg> <ThroughputUnit>`, `- Ошибок: N; остановлен по температуре: да/нет; сэмплов: N`, и сжатый временной ряд: `- Метрики по времени (каждые N-й сэмпл, до 40 точек): t=0.0s 60.1°C 98% 4200MHz; ...` (для Gpu/Vram — ещё GPU load/temp).
7. `## Бенчмарки` — таблица (Тест | Результат | Ед. | Детали) или «не запускались».
8. `## Недоступные данные` — примечания: например, CPU-температура/частота/мощность и износ SMART требуют прав администратора; если у StressResult MaxTempC==0 — «температура недоступна».
9. Конец: `_Отчёт сформирован AIO-ST v<версия> (All-in-One Stress Test)._`
Экранировать символ `|` в тексте ячеек (`\|`), переносы строк — в пробел.

`BuildJson` — JSON (System.Text.Json, camelCase): `{ generated, app:"AIO-ST", hardware:{...}, smart:[...], events:{totalErrors,totalWarnings,topProviders,items:[{time,provider,level,message}]}, stress:[{kind,durationSec,errors,minTempC,maxTempC,avgTempC,avgCpuLoadPct,avgCpuClockMhz,throughputAvg,throughputUnit,stoppedByTemperature,samples:[{seconds,cpuLoadPct,cpuTempC,cpuClockMhz,cpuPowerW,gpuLoadPct,gpuTempC,ramUsedPct,throughputMbps}]}], benchmarks:[{name,score,unit,details}] }`.

## CLI (`report`)
`report --out <path> [--stress cpu:60] [--format md|html|json]` — формат: если `--format` не задан, брать из расширения `.md`/`.markdown` → AI-markdown, `.json` → JSON, иначе html. `--ai` — алиас: то же `--format md`.

## App (`ReportView`)
Кнопка **«Отчёт для ИИ»**: собирает `ReportData` (как для HTML), сохраняет `.md` в `%USERPROFILE%\Documents\AIO-ST\aio-st-report-<yyyyMMdd-HHmm>.md` (папка создаётся), показывает путь в статусе и кнопку «Открыть папку» (explorer `/select,`). Ошибки — в статус, без падения.

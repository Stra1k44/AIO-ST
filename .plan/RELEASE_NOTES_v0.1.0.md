# AIO-ST v0.1.0 — All-in-One Stress Test

Бесплатное портативное приложение для диагностики и стресс-тестирования ПК: мониторинг датчиков, стресс-тесты, бенчмарки, SMART, журнал событий и HTML-отчёт. Без установки, без облака, без регистрации.

## В релизе

**Ассеты:**
- `AIO-ST-Desktop-0.1.0-win-x64.exe` — GUI (WPF, тёмная тема), один файл ~73 МБ, **.NET не нужен** (self-contained single-file);
- `AIO-ST-CLI-0.1.0-win-x64.exe` — консольный интерфейс (автоматизация, флешка/WinPE), один файл ~36 МБ.

**Мониторинг** (LibreHardwareMonitor): CPU / GPU / материнская плата / память / накопители / сеть / контроллеры — температура, напряжение, мощность, загрузка, частота, вентиляторы; история 600 сэмплов, min/max за сессию. Невалидные sentinel-значения (например, 255 °C GPU Memory Junction) отфильтровываются.

**Стресс-тесты** (`cpu`, `cpurem`, `memory`, `gpu`, `vram`, `disk`, `power`, `network`):
- CPU — SSE2 / AVX / AVX2 / FMA (авто-выбор) с проверкой контрольных значений; учтён обход Windows 11 Power Throttling (EcoQoS) — реально 100 % на всех логических ядрах;
- GPU — OpenGL-шейдерная нагрузка (FPS в результате; при недоступности контекста — корректный отказ);
- VRAM — OpenGL VBO до 768 МБ: запись/чтение с проверкой контрольных сумм, MB/s;
- Disk — запись/чтение/проверка 64 МБ блока; Power — CPU + disk + GPU; Network — ping и потери;
- стоп по `--max-temp` (CPU — для cpu/memory/cpurem, GPU — для gpu/vram/power), отмена по Ctrl+C.

**Бенчмарки:** CPU single/multi (Mops), Memory copy (MB/s), Disk 256 МБ (MB/s), GPU OpenGL (fps).

**Диагностика:** WMI-инвентарь железа, SMART/надёжность накопителей, ошибки и предупреждения журналов System/Application за 7 дней, вердикт в HTML-отчёте (самодостаточный, тёмная тема, без JS/внешних ресурсов).

**Интерфейс:** WPF, тёмная тема, разделы Обзор / Стресс-тест / Бенчмарк / Мониторинг / Отчёт / Настройки; RU/EN.

**CLI:** `info`, `sensors [--json]`, `smart`, `events [--days N]`, `stress --kind … [--seconds …] [--threads …] [--max-temp …] [--instr …] [--json]`, `report --out file.html [--stress cpu:60]`, `bench [--what cpu|mem|disk|gpu]`, `help`; коды возврата 0/1/2.

## Проверено (реальные прогоны)

- `dotnet build AIO-ST.sln -c Release` — 0 ошибок; `dotnet test` — 19/19;
- `stress --kind cpu --seconds 10` — 27.6 ядер из 28, 0 errors;
- `stress --kind gpu --seconds 5` — 2440 fps, GPU 42→58 °C, 0 errors;
- `stress --kind vram --seconds 5` — 1332 MB/s, 0 errors;
- `bench --what gpu` — 1121 fps;
- `report --out` — HTML ~22 КБ со всеми разделами;
- CI (GitHub Actions): build + test + publish + артефакты.

## Известные ограничения

- без прав администратора часть датчиков (CPU-температура/частота/мощность, износ SMART) недоступна — выводится «нет данных»;
- GPU/VRAM-тесты требуют доступного OpenGL-контекста (в RDP/неинтерактивной сессии вернут «not supported»);
- WPF-интерфейс проверен запуском и осмотром; полный клик-прогон по всем страницам не автоматизирован.

## Сборка из исходников

```bash
dotnet build AIO-ST.sln -c Release
dotnet test tests/AIO.St.Tests -c Release --no-build
dotnet publish src/AIO.St.App -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true \
  -p:IncludeNativeLibrariesForSelfExtract=true -o publish_portable
```

Лицензия MIT.

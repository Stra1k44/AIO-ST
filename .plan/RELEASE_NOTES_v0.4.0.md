# AIO-ST v0.4.0 — P1 из аудита: новые режимы, бенчмарки, профили

## Новое

**Стресс-режимы:**
- `integer` — целочисленная SIMD-нагрузка (Vector256 int/long: multiply/add/xor, проверка контрольных чанков);
- `cache` — нагрузка на кэши L1/L2 (32 КБ + 256 КБ на поток, случайные чтения/записи, проверка сумм);
- **свободная длительность** «Своя…» (мин/сек, 1–86400 с);
- **профили**: пресеты «Быстрый/Полный/Стабильность/Сеть/GPU» + сохранение/удаление в `Documents\AIO-ST\profiles\*.json`;
- **«Стоп при первой ошибке»** (`StopOnFirstError`, в результате `StoppedByError` / «stopped by errors»);
- **отдельный лимит «Макс. темп. GPU, °C»** (`MaxGpuTemperatureC`, 0 = как общий лимит).

**Бенчмарки:**
- `AES` (MB/s, AES-256-ECB) — 9 700+ MB/s на этой машине;
- `SHA-256` (MB/s, IncrementalHash) — 2 400+ MB/s;
- `Memory Latency` (ns, pointer-chase по 64 МБ) — ~86 нс;
- `Disk 4K Random` (IOPS, 4K случайные чтения) — 337 000+ IOPS;
- CLI: `bench --what aes|sha|latency|rand`, новые строки в BenchmarkView (RunAll).

**SMART:** SATA-SMART через ATA IOCTL (`AtaSmart`: атрибуты 5/9/187/194/197/198/233/241) — fallback, когда NVMe-путь пуст.

**Мониторинг:** кнопка **«Экспорт CSV»** — история всех датчиков в `Documents\AIO-ST\logs\sensors-<дата>.csv` (UTF-8 BOM, `;`).

## Проверено

- build 0 ошибок; тесты **54/54**;
- `stress --kind integer --seconds 5` → 93 % load, 0 errors; `--kind cache --seconds 5` → 46 % load, 0 errors;
- бенчмарки: AES 9754 MB/s, SHA-256 2396 MB/s, Memory Latency 86.26 ns, Disk 4K Random 337324 IOPS;
- UI: Stress — «Профиль», «Имя профиля», «Сохранить профиль»/«Удалить», «Своя…» + Мин/Сек, «Макс. темп. GPU», чекбокс «Стоп при первой ошибке»; Monitoring — «Экспорт CSV» (файл 41 517 строк, 92 датчика).

## Ассеты
- `AIO-ST-Desktop-0.4.0-win-x64.exe` — GUI, один файл, .NET не нужен;
- `AIO-ST-CLI-0.4.0-win-x64.exe` — CLI, один файл, .NET не нужен.

Лицензия MIT.

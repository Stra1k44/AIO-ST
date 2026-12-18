# AIO-ST v0.14.0 — режимы стресса как у OCCT: Mode (Normal/Extreme) и Load type (Steady/Variable)

- **Mode: Normal / Extreme** — Extreme даёт усиленную нагрузку: CPU/Integer/Cache — чанк ×2 + `ThreadPriority.Highest`, Memory/CpuRam — батч 2048 ops, Linpack — Highest + реже проверка остановки, GPU OpenGL — ×2 проходов за кадр, GPU Compute — inner 4096, D3D11 — 2048 итераций, диск — больше потоков/блоков. Чем отличается — пишется в Summary (`extreme mode (...)`).
- **Load type: Steady / Variable** — Variable: общий `StressLoadModulator` (цикл 4 с: 3 с 100 % → 1 с ~15 %, плавные переходы 0.25 с), работает для CPU, CpuRam, Memory, Integer, Cache, Linpack и дисковых тестов (duty-cycle / пауза крупных IO). Средняя нагрузка в прогоне — ~57 %.
- **CLI**: `--mode normal|extreme`, `--load steady|variable` (в т.ч. для `--kind all`), `--json` → `stressMode` / `loadType`.
- **UI**: в «Стресс-тесте» — выпадающие списки «Режим» и «Тип нагрузки» (с подсказками), сохраняются в профилях (`mode`, `loadType`).
- Локализация ru/en (ключи `stress_mode_*`, `stress_load_*`).

## Проверено
- build 0 ошибок; тесты **164/164**;
- живые прогоны: `stress --kind cpu --seconds 6 --load variable` — 57 % load, 0 ошибок, Summary `variable load (4s cycle: 3s 100% / 1s 15%)`; `--mode extreme` — 0 ошибок, Summary `extreme mode (2x chunk iterations, Highest thread priority)`;
- UI: списки «Режим»/«Тип нагрузки» на месте (скрин).

## Ассеты
- `AIO-ST-Desktop-0.14.0-win-x64.exe` — GUI, один файл, .NET не нужен;
- `AIO-ST-CLI-0.14.0-win-x64.exe` — CLI, один файл, .NET не нужен.

Лицензия MIT.

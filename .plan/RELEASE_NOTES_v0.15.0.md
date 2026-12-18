# AIO-ST v0.15.0 — Thread settings (Auto / Fixed / Core cycling + Start at cycle) и Data set (Small / Medium / Large)

## Что добавлено (как у OCCT)
- **Потоки (Thread mode)**:
  - **Авто** — все логические потоки (как раньше);
  - **Фиксированно** — заданное число потоков (`Потоков (fixed)`);
  - **По ядрам (Core cycling)** — тест идёт одним потоком на одном логическом ядре (affinity через `SetThreadAffinityMask`) и каждые `Сек/ядро` переключается на следующее ядро по кругу; `Старт с ядра` — с какого ядра начать. В прогрессе и итоге видно `ядро 0 → 1 → 2 → 3`, в итоге — `core cycling: core 0 -> 1 -> 2 -> 3`.
- **Data set**: Small (L1, ~32 КБ) / Medium (L2/L3, ~2 МБ) / Large (RAM, как раньше) — рабочий набор для CPU/Integer/Cache/Memory-движков, в Summary: `dataset small (L1 ~32 KB working set)`.
- **CLI**: `--thread-mode auto|fixed|cycle`, `--threads N`, `--start-cycle N`, `--cycle-seconds N`, `--dataset small|medium|large`, в `--json` — `threadMode`, `dataset`, `coreCycling`.
- **UI**: в «Стресс-тесте» — «Потоки», «Потоков (fixed)», «Старт с ядра», «Сек/ядро», «Data set» с подсказками.
- Профили стресса сохраняют: `threadMode`, `fixedThreads`, `startCycle`, `cycleSeconds`, `dataSet`.
- Локализация ru/en.

## Проверено
- build 0 ошибок; тесты **171/171** (164 + 7 новых);
- живые прогоны: `--thread-mode cycle --cycle-seconds 2` → ядра 0→1→2→3, 0 ошибок; `--dataset small` → 97 % load; `--thread-mode fixed --threads 2` → 53 % load, 0 ошибок; Integer cycle с `--start-cycle 2` → 2→3→4.

## Ассеты
- `AIO-ST-Desktop-0.15.0-win-x64.exe` — GUI, один файл, .NET не нужен;
- `AIO-ST-CLI-0.15.0-win-x64.exe` — CLI, один файл, .NET не нужен.

Лицензия MIT.

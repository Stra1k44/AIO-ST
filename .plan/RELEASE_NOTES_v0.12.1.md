# AIO-ST v0.12.1 — «GPU: нагрузка» теперь = GPU Core, а не GPU Bus

- Причина «GPU: нагрузка 100%»: у NVIDIA LHM отдаёт десятки Load-датчиков (GPU Core, GPU Bus, GPU Memory, GPU Memory Controller, GPU Video Engine, GPU Power, GPU Board Power, D3D 3D / Copy / Decode / …), а `SensorReading.From` брал **максимум по всем** — и «GPU Bus» (загрузка шины PCIe) показывал 100% при полностью простаивающем GPU.
- Теперь: приоритет **GPU Core**, fallback **D3D 3D**; GPU Bus / GPU Memory / GPU Power / GPU Board Power / D3D xx загрузкой GPU не считаются.
- Затронуты живые значения, график и легенда в «Стресс-тесте».

## Проверено
- build 0 ошибок; тесты 96/96;
- на этом ПК: до — «GPU: нагрузка 100%» (GPU Bus = 100% при простое), после — **6 %** (GPU Core = 0–6 %), GPU-температура 44,6 °C.

## Ассеты
- `AIO-ST-Desktop-0.12.1-win-x64.exe` — GUI, один файл, .NET не нужен;
- `AIO-ST-CLI-0.12.1-win-x64.exe` — CLI, один файл, .NET не нужен.

Лицензия MIT.

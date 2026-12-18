# AIO-ST v0.13.0 — диск random 4K, бенчмарки ZLib/FPU/GPGPU, батарея+SPD, сравнение отчётов, D3D11 compute, IoT-дашборд

## Стресс
- **Диск: random 4K** (`DiskRandom`) и **random 4K mix** (`DiskMix`) — случайные 4K-блоки на файле ~1 ГБ, до 4 потоков, запись+чтение+сверка контрольных сумм, метрика IOPS (живой прогон **68 185 IOPS**, 0 ошибок).
- **GPU Compute (D3D11)** (`GpuD3D11`) — DirectX 11 compute shader: HLSL `cs_5_0` (`Vortice.D3DCompiler`), `RWStructuredBuffer<float4>` 1 МиБ, dispatch 1024×64, readback + контрольная сумма; **~1142–1234 iter/s**, 0 ошибок. Fallback на OpenGL compute с пометкой в Summary.

## Бенчмарки (15 шт.)
- **ZLib** (MB/s), **Julia / Fractal / SinJulia** (Mops), **GPGPU** (iter/s, OpenGL compute).
- CLI: `bench --what zlib|julia|fractal|sinjulia|gpgpu`.

## Диагностика
- **Батарея / ИБП**: LHM Battery + WMI (`Win32_Battery`, `Win32_PortableBattery`) — заряд, износ %, статус, напряжение; раздел в HTML/MD/JSON-отчёте; вердикт (Warning при износе > 50%).
- **Память (SPD)**: модули — слот, объём, заявленная/рабочая частота, производитель, партномер, тип DDR4/DDR5; сводка «Модулей: N, X ГБ, режим DDR5-5600».
- **Сравнение отчётов**: `report --compare A.json B.json [--out compare.html]` + кнопка «Сравнить отчёты…» в «Отчёте» — тёмная таблица по разделам с Δ.

## IoT / удалённый доступ
- Веб-дашборд (`http://IP-ПК:8099/`): LAN-IP в `/api/sensors`, опциональный **ключ доступа** (query `?key=` / cookie), в «Настройках» — адрес, «Копировать адрес», **QR-код**, поле ключа, подсказка про VPN/проброс порта. QRCoder 1.6.0.

## Прочее
- Локализация ru/en для всех новых строк; обновлена справка CLI.

## Проверено
- build 0 ошибок; тесты **158/158**;
- живые прогоны: `stress --kind diskrandom` 68 185 IOPS, `stress --kind gpud3d11` 1142 iter/s, `bench --what zlib` 179 MB/s, `julia` 572 Mops, `gpgpu` 351 iter/s, `report --compare` — 0 отличий из 19; UI-скрин — экран был заблокирован (проверено сборкой/тестами/CLI).

## Ассеты
- `AIO-ST-Desktop-0.13.0-win-x64.exe` — GUI, один файл, .NET не нужен;
- `AIO-ST-CLI-0.13.0-win-x64.exe` — CLI, один файл, .NET не нужен.

Лицензия MIT.

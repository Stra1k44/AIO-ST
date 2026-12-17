# AIO-ST v0.6.0 — P3/EN: локализация до конца, PDF-отчёт, OSD, драйверы

## Новое

**App:**
- **EN-локализация 100 %**: 28 новых ключей ru/en (124 в JSON-словарях, синхронно); перевод блока «Здоровье» (Area/Title вердикта — словарь ru→en), «История / сравнение», описаний Benchmark, Settings; «Memory Latency: меньше = лучше» — и смысл дельты для Latency инвертирован (уменьшение → ↑ улучшение).
- **PDF-отчёт**: кнопка «PDF» на странице «Отчёт» → `Documents\AIO-ST\aio-st-report-<дата>.pdf` (QuestPDF, Community): титул, Оборудование, Вердикт, SMART, Стресс, Устройства (PnP), Журнал событий.
- **OSD-оверлей** поверх всех окон: «CPU 42°C 37 % | GPU 38°C 12 %», перетаскивание мышью, вкл/выкл из меню трея «OSD».

**Core / отчёт / CLI:**
- `ReportPdfService` (QuestPDF 2026.9.2): `report --format pdf --out file.pdf` (88 КБ, 5 страниц, `%PDF-1.4`);
- **Драйверы**: `HardwareInfo.Drivers` (`Win32_PnPSignedDriver`: DeviceName | DriverVersion | DriverProvider | DriverDate, до 60), раздел «Драйверы» в HTML/MD/JSON-отчёте.

## Проверено

- build 0 ошибок; тесты **71/71**;
- `report --format pdf` → 88 661 Б, `%PDF-1.4`, 5 страниц; `report` HTML → раздел «Драйверы» (2 вхождения);
- ключи ru/en: **124 / 124**, расхождений нет;
- кнопка PDF в App нажата через UIA → `Documents\AIO-ST\aio-st-report-20261217-1215.pdf` (88 605 Б);
- скриншот Report обновлён (кнопка PDF).

## Не проверено вживую

- OSD на экране (проверен оффскрин-рендером: плашка, текст «CPU — 52 % | GPU 52°C 80 %», Topmost, позиция 2280,24).
- Трей-иконка/balloon (в трее Windows 11 скрыты; логика проверена запуском) — проверить пользователю.

## Ассеты
- `AIO-ST-Desktop-0.6.0-win-x64.exe` — GUI, один файл, .NET не нужен;
- `AIO-ST-CLI-0.6.0-win-x64.exe` — CLI, один файл, .NET не нужен.

Лицензия MIT.

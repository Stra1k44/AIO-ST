# AIO-ST v0.6.4 — все файлы AIO-ST — в папке log рядом с программой

## Что изменилось

Все артефакты приложения теперь пишутся **в `<папка с AIO-ST.exe>\log\`**, а не в `Documents\AIO-ST\`:

- `log\stress.log` — лог стресс-тестов (кнопки «Открыть лог» / «Папка лога» ведут туда же);
- `log\sensors-<дата>.csv` — экспорт истории датчиков;
- `log\aio-st-report.html` — HTML-отчёт (раньше `%TEMP%`);
- `log\aio-st-report-<дата>.md` — отчёт для ИИ;
- `log\aio-st-report-<дата>.pdf` — PDF-отчёт;
- `log\benchmarks\bench-<дата>.json` — история бенчмарков;
- `log\profiles\*.json` — профили стресс-тестов.

Портативно: папка `log` создаётся автоматически при запуске (рядом с exe; при отладке из `bin\...` — там же). Если папка доступна только для чтения — остаётся fallback в `Documents\AIO-ST`.

Существующие файлы из `Documents\AIO-ST\` перенесены в `C:\Users\tarasov\hermesgenius\aio-st\log\`, старая папка удалена.

## Проверено

- build 0 ошибок; тесты 74/74;
- запуск из `bin\Release\net8.0-windows`: создан `log\`, «Сформировать отчёт» → `log\aio-st-report.html` (42 953 Б), `Documents\AIO-ST` отсутствует;
- в `aio-st\log\` перенесены: `stress.log`, 2 CSV, 2 MD, PDF, `benchmarks\` (6 JSON), `profiles\`.

## Ассеты

- `AIO-ST-Desktop-0.6.4-win-x64.exe` — GUI, один файл, .NET не нужен;
- `AIO-ST-CLI-0.6.4-win-x64.exe` — CLI, один файл, .NET не нужен.

Лицензия MIT.

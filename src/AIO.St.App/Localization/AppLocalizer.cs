using System.Collections.Generic;
using AIO.St.Core.Services;

namespace AIO.St.App.Localization;

/// <summary>
/// Application-level localizer (UI strings live in the App project).
/// Unknown keys fall back to the Core localizer, then to the key itself.
/// </summary>
public sealed class AppLocalizer : ILocalizer
{
    private readonly ILocalizer? _core;
    private string _culture = "ru";

    private static readonly Dictionary<string, string> Ru = new()
    {
        ["app_title"] = "AIO-ST",
        ["app_subtitle"] = "All-in-One Stress Test",
        ["nav_dashboard"] = "Обзор",
        ["nav_stress"] = "Стресс-тест",
        ["nav_benchmark"] = "Бенчмарк",
        ["nav_monitoring"] = "Мониторинг",
        ["nav_report"] = "Отчёт",
        ["nav_settings"] = "Настройки",
        ["common_refresh"] = "Обновить",
        ["common_start"] = "Старт",
        ["common_stop"] = "Стоп",
        ["common_run"] = "Запустить",
        ["common_open"] = "Открыть",
        ["common_loading"] = "Загрузка...",
        ["common_ready"] = "Готово",
        ["common_error"] = "Ошибка",
        ["common_yes"] = "Да",
        ["common_no"] = "Нет",
        ["common_cancel"] = "Отмена",
        ["common_ok"] = "OK",

        ["dash_title"] = "Обзор системы",
        ["dash_hardware"] = "Железо",
        ["dash_smart"] = "SMART",
        ["dash_events"] = "События",
        ["dash_board"] = "Плата",
        ["dash_bios"] = "BIOS",
        ["dash_cpu"] = "Процессор",
        ["dash_ram"] = "Память",
        ["dash_ram_modules"] = "Модули памяти",
        ["dash_disks"] = "Диски",
        ["dash_gpus"] = "Видеокарты",
        ["dash_os"] = "ОС",
        ["dash_host"] = "Компьютер",
        ["dash_top_providers"] = "Топ провайдеров",
        ["dash_events_whea"] = "Аппаратные ошибки WHEA",
        ["dash_events_whea_none"] = "нет",
        ["dash_events_groups"] = "Группы событий",
        ["dash_event_time"] = "Время",
        ["dash_event_provider"] = "Провайдер",
        ["dash_event_level"] = "Уровень",
        ["dash_event_message"] = "Сообщение",
        ["dash_no_smart"] = "Нет данных SMART",
        ["dash_no_events"] = "Нет событий",
        ["dash_errors"] = "Ошибки",
        ["dash_warnings"] = "Предупреждения",
        ["dash_hours_unit"] = "ч",
        ["dash_temp_unit"] = "°C",
        ["dash_load_failed"] = "Не удалось собрать данные",

        ["smart_model"] = "Модель",
        ["smart_media"] = "Тип",
        ["smart_size"] = "Объём, ГБ",
        ["smart_health"] = "Состояние",
        ["smart_hours"] = "Часы",
        ["smart_wear"] = "Износ, %",
        ["smart_read_err"] = "Ошибки чтения",
        ["smart_write_err"] = "Ошибки записи",
        ["smart_temp"] = "Темп., °C",

        ["stress_title"] = "Стресс-тест",
        ["stress_kind"] = "Нагрузка",
        ["stress_duration"] = "Длительность",
        ["stress_minutes"] = "мин",
        ["stress_max_temp"] = "Макс. температура, °C",
        ["stress_settings"] = "Параметры теста",
        ["stress_chart"] = "График",
        ["stress_temp_series"] = "Температура CPU",
        ["stress_gpu_temp_series"] = "Температура GPU",
        ["stress_load_series"] = "Нагрузка CPU",
        ["stress_progress"] = "Прогресс",
        ["stress_current"] = "Текущие значения",
        ["stress_temp"] = "Темп. CPU",
        ["stress_load"] = "Нагрузка CPU",
        ["stress_clock"] = "Частота CPU",
        ["stress_power"] = "Мощность CPU",
        ["stress_ram"] = "Занято RAM",
        ["stress_gpu_temp"] = "Темп. GPU",
        ["stress_gpu_load"] = "Нагрузка GPU",
        ["stress_throughput"] = "Пропускная способность",
        ["stress_log"] = "Лог",
        ["stress_idle"] = "Ожидание запуска",
        ["stress_running"] = "Тест выполняется...",
        ["stress_started"] = "Запуск: {0} на {1} мин, лимит {2} °C",
        ["stress_done"] = "Тест завершён",
        ["stress_express"] = "Всё сразу",
        ["stress_express_hint"] = "CPU → память → GPU → диск по очереди, потом сводка",
        ["stress_express_started"] = "Экспресс: {0} видов по {1} с (CPU → память → GPU → диск)",
        ["stress_cancelled"] = "Остановлено пользователем",
        ["stress_error"] = "Ошибка теста: {0}",
        ["stress_no_temp"] = "Лимит температуры должен быть числом ≥ 0 (0 — без лимита)",
        ["stress_temp_stop"] = "Достигнут лимит температуры — тест остановлен",
        ["stress_sensor_select"] = "Датчик графика",
        ["stress_series_both"] = "CPU: температура + нагрузка",
        ["stress_series_cpu_temp"] = "CPU: температура",
        ["stress_series_cpu_load"] = "CPU: нагрузка",
        ["stress_series_gpu_clock"] = "GPU: частота",
        ["stress_series_ram"] = "Память (RAM)",
        ["stress_series_net"] = "Сеть",
        ["stress_charts"] = "Графики:",
        ["stress_charts_hint"] = "Отметьте галочками графики",
        ["stress_series_gpu_temp"] = "GPU: температура",
        ["stress_series_gpu_load"] = "GPU: нагрузка",
        ["stress_series_cpu_clock"] = "CPU: частота",
        ["stress_gpu_load_series"] = "Нагрузка GPU",
        ["stress_clock_series"] = "Частота CPU",
        ["stress_gpu_power"] = "Мощность GPU",
        ["stress_gpu_clock"] = "Частота GPU",
        ["stress_fan_cpu"] = "Вентилятор CPU",
        ["stress_fan_gpu"] = "Вентилятор GPU",
        ["stress_volt12"] = "+12V",
        ["stress_volt5"] = "+5V",
        ["stress_volt33"] = "+3.3V",
        ["stress_vcore"] = "Vcore",
        ["stress_all_sensors"] = "Все датчики → Мониторинг",
        ["stress_summary"] = "Итог",
        ["stress_sum_temp"] = "Температура (мин / сред / макс)",
        ["stress_sum_load"] = "Средняя нагрузка CPU",
        ["stress_sum_clock"] = "Средняя частота CPU",
        ["stress_sum_throughput"] = "Пропускная способность",
        ["stress_sum_errors"] = "Ошибки",
        ["stress_sum_temp_stop"] = "Остановлен по температуре",
        ["stress_sum_temp_fmt"] = "мин {0:0.0} / сред {1:0.0} / макс {2:0.0} °C",
        ["stress_verdict_ok"] = "OK",
        ["stress_verdict_errors"] = "ТРЕВОГА: ошибки {0}",
        ["stress_verdict_temp"] = "ТЕМПЕРАТУРА: лимит",
        ["stress_verdict_both"] = "ТРЕВОГА: ошибки {0} · ТЕМПЕРАТУРА: лимит",
        ["stress_open_log"] = "Открыть лог",
        ["stress_open_log_folder"] = "Папка лога",
        ["stress_log_open_error"] = "Не удалось открыть лог: {0}",
        ["stress_profile"] = "Профиль",
        ["stress_profile_name"] = "Имя профиля",
        ["stress_profile_save"] = "Сохранить профиль",
        ["stress_profile_delete"] = "Удалить",
        ["stress_profile_saved"] = "Профиль сохранён: {0}",
        ["stress_profile_deleted"] = "Профиль удалён: {0}",
        ["stress_profile_name_required"] = "Укажите имя профиля",
        ["stress_profile_builtin_no_delete"] = "Встроенный профиль нельзя удалить",
        ["stress_profile_error"] = "Ошибка профиля: {0}",
        ["stress_profile_unknown_kind"] = "Тип нагрузки недоступен: {0}",
        ["profile_quick"] = "Быстрый",
        ["profile_full"] = "Полный",
        ["profile_stability"] = "Стабильность",
        ["profile_network"] = "Сеть",
        ["profile_gpu"] = "GPU",
        ["stress_custom_duration"] = "Своя…",
        ["stress_custom_min"] = "Мин",
        ["stress_custom_sec"] = "Сек",
        ["stress_sec_fmt"] = "{0} с",
        ["stress_min_sec_fmt"] = "{0} мин {1} с",
        ["stress_started_fmt"] = "Запуск: {0} на {1}, лимит: {2}",
        ["stress_no_limit"] = "без лимита",
        ["stress_bad_duration"] = "Длительность должна быть от 1 до 86400 секунд",
        ["stress_bad_gpu_temp"] = "Лимит температуры GPU должен быть числом ≥ 0 (0 — не задано)",
        ["stress_stop_on_error"] = "Стоп при первой ошибке",
        ["stress_max_gpu_temp"] = "Макс. темп. GPU, °C",
        ["stress_error_stop"] = "Остановлено из-за ошибки",
        ["report_verdict"] = "Вердикт",
        ["report_stress_btn"] = "Провести стресс-тест",
        ["mon_charts"] = "Графики",
        ["mon_col_chart"] = "График",
        ["mon_chart_add"] = "+ График",
        ["mon_chart_expand"] = "Развернуть / свернуть график",
        ["mon_chart_remove"] = "Убрать график",
        ["kind_cpu"] = "CPU",
        ["kind_cpuram"] = "CPU + RAM",
        ["kind_memory"] = "Память",
        ["kind_gpu"] = "GPU",
        ["kind_disk"] = "Диск",
        ["kind_power"] = "Питание (CPU+Disk)",
        ["kind_network"] = "Сеть",
        ["kind_integer"] = "Целочисленный (INT)",
        ["kind_cache"] = "Кэш (Cache)",
        ["kind_linpack"] = "Linpack (LU)",
        ["kind_vram"] = "Видеопамять (VRAM)",
        ["kind_gpuvariable"] = "3D Variable (GPU)",
        ["kind_gpuadaptive"] = "3D Adaptive (GPU)",
        ["kind_gpucompute"] = "GPU Compute",
        ["kind_diskread"] = "Диск: чтение",
        ["kind_diskwrite"] = "Диск: запись",

        ["bench_title"] = "Бенчмарк",
        ["bench_run"] = "Запустить бенчмарк",
        ["bench_results"] = "Результаты",
        ["bench_name"] = "Тест",
        ["bench_score"] = "Результат",
        ["bench_unit"] = "Ед.",
        ["bench_details"] = "Детали",
        ["bench_ref"] = "Эталон, %",
        ["bench_running"] = "Выполняется...",
        ["bench_done"] = "Бенчмарк завершён",
        ["bench_error"] = "Ошибка бенчмарка: {0}",

        ["mon_title"] = "Мониторинг датчиков",
        ["mon_sensors"] = "Датчики",
        ["mon_chart"] = "График датчика",
        ["mon_no_sensors"] = "Датчики не найдены (возможно, требуются права администратора)",
        ["mon_col_hardware"] = "Устройство",
        ["mon_col_name"] = "Датчик",
        ["mon_col_value"] = "Значение",
        ["mon_col_unit"] = "Ед.",
        ["mon_col_min"] = "Мин",
        ["mon_col_max"] = "Макс",
        ["mon_count"] = "Датчиков: {0}",
        ["mon_select"] = "Выберите датчик",
        ["mon_slot_empty"] = "Выберите датчик",
        ["mon_export_csv"] = "Экспорт CSV",
        ["mon_export_saved"] = "CSV сохранён: {0}",
        ["mon_export_empty"] = "Нет данных для экспорта",
        ["mon_export_error"] = "Ошибка экспорта CSV: {0}",

        ["report_title"] = "Отчёт",
        ["report_build"] = "Сформировать отчёт",
        ["report_open"] = "Открыть",
        ["report_building"] = "Сбор данных и формирование отчёта...",
        ["report_saved"] = "Отчёт сохранён: {0}",
        ["report_error"] = "Ошибка формирования отчёта: {0}",
        ["report_hint"] = "HTML-отчёт с железом, SMART, событиями, стресс-тестами и вердиктом.",
        ["report_ai_btn"] = "Отчёт для ИИ",
        ["report_ai_saved"] = "Сохранено: {0}",
        ["report_ai_open_folder"] = "Открыть папку",
        ["report_ai_error"] = "Ошибка: {0}",
        ["verdict_disk"] = "Диск {0}: {1} — износ {2}%, {3} ч",
        ["verdict_events"] = "Журналы: ошибок {0}, предупреждений {1}",
        ["verdict_events_ok"] = "Журналы: критических ошибок не найдено",
        ["verdict_smart_ok"] = "SMART: все накопители в норме",
        ["verdict_smart_none"] = "SMART: данные недоступны",

        ["settings_title"] = "Настройки",
        ["settings_language"] = "Язык интерфейса",
        ["settings_lang_ru"] = "Русский",
        ["settings_lang_en"] = "English",
        ["settings_theme"] = "Тема",
        ["settings_theme_dark"] = "Тёмная",
        ["settings_poll"] = "Интервал опроса датчиков",
        ["settings_ms"] = "мс",
        ["settings_hint"] = "Настройки применяются сразу.",
        ["settings_saved"] = "Применено",
        ["settings_system"] = "Система",
        ["settings_autostart"] = "Автозапуск с Windows (в трей)",
        ["settings_autostart_hint"] = "При запуске окно сразу свернётся в трей, заставка не показывается.",
        ["settings_report_dir"] = "Папка для отчётов",
        ["settings_report_dir_browse"] = "Выбрать…",
        ["settings_report_dir_hint"] = "Куда сохраняются HTML/PDF/MD-отчёты. По умолчанию — папка log рядом с программой.",
        ["settings_webdash"] = "Веб-дашборд в локальной сети (порт 8099)",
        ["settings_webdash_hint"] = "Открой http://IP-этого-ПК:8099/ с телефона или другого ПК в той же сети — живые датчики. Нужен запуск от администратора.",
        ["settings_alerts"] = "Уведомления (алерты)",
        ["alerts_enable"] = "Включить уведомления",
        ["alerts_cpu_limit"] = "Порог CPU, °C",
        ["alerts_gpu_limit"] = "Порог GPU, °C",
        ["alerts_hint"] = "При превышении порога — уведомление в трее и звуковой сигнал. Повторно — не чаще раза в минуту и только после снижения температуры на 5 °C ниже порога.",
        ["alerts_range_hint"] = "Порог: от 30 до 120 °C. Настройки применяются сразу.",
        ["alerts_invalid"] = "Порог должен быть числом от 30 до 120 °C",
        ["alert_cpu_temp"] = "Температура CPU {0} °C (порог {1} °C)",
        ["alert_gpu_temp"] = "Температура GPU {0} °C (порог {1} °C)",
        ["tray_open"] = "Открыть",
        ["tray_hide"] = "Скрыть",
        ["tray_exit"] = "Выход",
        ["tray_tooltip_both"] = "AIO-ST — CPU {0}°C / GPU {1}°C",
        ["tray_tooltip_cpu"] = "AIO-ST — CPU {0}°C",
        ["tray_tooltip_gpu"] = "AIO-ST — GPU {0}°C",
        ["tray_tooltip_none"] = "AIO-ST",

        // v0.5.0 UI localization
        ["common_na"] = "н/д",
        ["dash_health"] = "Здоровье",
        ["dash_restart_admin"] = "Перезапустить от администратора",
        ["dash_smart_hint_admin"] = "Счётчики SMART недоступны для этого диска: шина/драйвер не отдают данные (попробуйте CrystalDiskInfo или smartctl).",
        ["dash_smart_hint_user"] = "Часть SMART-полей недоступна: запустите от имени администратора.",
        ["verdict_overall_critical"] = "Критические проблемы",
        ["verdict_overall_warning"] = "Есть замечания",
        ["verdict_overall_ok"] = "Всё в норме",
        ["verdict_overall_unknown"] = "Нет данных",
        ["bench_desc"] = "Бенчмарк — замер скорости: CPU Single/Multi — млн операций/с (Mops), Память — MB/s копирования, Диск — MB/s записи/чтения 256 МБ, GPU — fps OpenGL. Больше = лучше. Сравнивайте результаты до/после изменений (апгрейд, драйверы, настройки) — абсолютные цифры зависят от железа.",
        ["bench_more_better"] = "Больше = лучше",
        ["bench_latency_hint"] = "Memory Latency: меньше = лучше",
        ["bench_history_title"] = "История / сравнение",
        ["bench_prev"] = "Прошлый",
        ["bench_current"] = "Текущий",
        ["bench_delta"] = "Изменение",
        ["bench_hist_empty"] = "Сохранённых замеров пока нет — нажмите «Запустить бенчмарк»",
        ["bench_hist_latest_no_prev"] = "Последний сохранённый замер: {0} — прошлого замера нет",
        ["bench_hist_latest_prev"] = "Последний сохранённый замер: {0} — сравнение с замером от {1}",
        ["bench_hist_save_error"] = "Замер выполнен, но сохранить историю не удалось: {0}",
        ["bench_hist_saved_no_prev"] = "Замер сохранён: {0} — прошлого замера не было",
        ["bench_hist_saved_prev"] = "Замер сохранён: {0} — сравнение с прошлым замером от {1}",
        ["settings_poll_label"] = "Интервал опроса датчиков, мс (1000 = 1 секунда)",
        ["settings_poll_hint"] = "500 мс = 0,5 с · 1000 мс = 1 с · 2000 мс = 2 с",
        ["settings_theme_line"] = "Тема: тёмная",
        ["poll_500"] = "500 мс (0,5 с)",
        ["poll_1000"] = "1000 мс (1 с)",
        ["poll_2000"] = "2000 мс (2 с)"
    };

    private static readonly Dictionary<string, string> En = new()
    {
        ["app_title"] = "AIO-ST",
        ["app_subtitle"] = "All-in-One Stress Test",
        ["nav_dashboard"] = "Dashboard",
        ["nav_stress"] = "Stress",
        ["nav_benchmark"] = "Benchmark",
        ["nav_monitoring"] = "Monitoring",
        ["nav_report"] = "Report",
        ["nav_settings"] = "Settings",
        ["common_refresh"] = "Refresh",
        ["common_start"] = "Start",
        ["common_stop"] = "Stop",
        ["common_run"] = "Run",
        ["common_open"] = "Open",
        ["common_loading"] = "Loading...",
        ["common_ready"] = "Ready",
        ["common_error"] = "Error",
        ["common_yes"] = "Yes",
        ["common_no"] = "No",
        ["common_cancel"] = "Cancel",
        ["common_ok"] = "OK",

        ["dash_title"] = "System overview",
        ["dash_hardware"] = "Hardware",
        ["dash_smart"] = "SMART",
        ["dash_events"] = "Events",
        ["dash_board"] = "Board",
        ["dash_bios"] = "BIOS",
        ["dash_cpu"] = "CPU",
        ["dash_ram"] = "Memory",
        ["dash_ram_modules"] = "Memory modules",
        ["dash_disks"] = "Disks",
        ["dash_gpus"] = "GPUs",
        ["dash_os"] = "OS",
        ["dash_host"] = "Computer",
        ["dash_top_providers"] = "Top providers",
        ["dash_events_whea"] = "WHEA hardware errors",
        ["dash_events_whea_none"] = "none",
        ["dash_events_groups"] = "Event groups",
        ["dash_event_time"] = "Time",
        ["dash_event_provider"] = "Provider",
        ["dash_event_level"] = "Level",
        ["dash_event_message"] = "Message",
        ["dash_no_smart"] = "No SMART data",
        ["dash_no_events"] = "No events",
        ["dash_errors"] = "Errors",
        ["dash_warnings"] = "Warnings",
        ["dash_hours_unit"] = "h",
        ["dash_temp_unit"] = "°C",
        ["dash_load_failed"] = "Failed to collect data",

        ["smart_model"] = "Model",
        ["smart_media"] = "Type",
        ["smart_size"] = "Size, GB",
        ["smart_health"] = "Health",
        ["smart_hours"] = "Hours",
        ["smart_wear"] = "Wear, %",
        ["smart_read_err"] = "Read errors",
        ["smart_write_err"] = "Write errors",
        ["smart_temp"] = "Temp, °C",

        ["stress_title"] = "Stress test",
        ["stress_kind"] = "Load type",
        ["stress_duration"] = "Duration",
        ["stress_minutes"] = "min",
        ["stress_max_temp"] = "Max temperature, °C",
        ["stress_settings"] = "Test settings",
        ["stress_chart"] = "Chart",
        ["stress_temp_series"] = "CPU temperature",
        ["stress_gpu_temp_series"] = "GPU temperature",
        ["stress_load_series"] = "CPU load",
        ["stress_progress"] = "Progress",
        ["stress_current"] = "Current values",
        ["stress_temp"] = "CPU temp",
        ["stress_load"] = "CPU load",
        ["stress_clock"] = "CPU clock",
        ["stress_power"] = "CPU power",
        ["stress_ram"] = "RAM used",
        ["stress_gpu_temp"] = "GPU temp",
        ["stress_gpu_load"] = "GPU load",
        ["stress_throughput"] = "Throughput",
        ["stress_log"] = "Log",
        ["stress_idle"] = "Idle",
        ["stress_running"] = "Test running...",
        ["stress_started"] = "Starting: {0} for {1} min, limit {2} °C",
        ["stress_done"] = "Test finished",
        ["stress_express"] = "Run all",
        ["stress_express_hint"] = "CPU → memory → GPU → disk one after another, then the summary",
        ["stress_express_started"] = "Express: {0} tests × {1} s (CPU → memory → GPU → disk)",
        ["stress_cancelled"] = "Stopped by user",
        ["stress_error"] = "Test error: {0}",
        ["stress_no_temp"] = "Temperature limit must be a number ≥ 0 (0 = no limit)",
        ["stress_temp_stop"] = "Max temperature limit reached — test stopped",
        ["stress_sensor_select"] = "Chart series",
        ["stress_series_both"] = "CPU: temp + load",
        ["stress_series_cpu_temp"] = "CPU: temperature",
        ["stress_series_cpu_load"] = "CPU: load",
        ["stress_series_gpu_clock"] = "GPU: clock",
        ["stress_series_ram"] = "Memory (RAM)",
        ["stress_series_net"] = "Network",
        ["stress_charts"] = "Charts:",
        ["stress_charts_hint"] = "Tick the charts you want",
        ["stress_series_gpu_temp"] = "GPU: temperature",
        ["stress_series_gpu_load"] = "GPU: load",
        ["stress_series_cpu_clock"] = "CPU: clock",
        ["stress_gpu_load_series"] = "GPU load",
        ["stress_clock_series"] = "CPU clock",
        ["stress_gpu_power"] = "GPU power",
        ["stress_gpu_clock"] = "GPU clock",
        ["stress_fan_cpu"] = "CPU fan",
        ["stress_fan_gpu"] = "GPU fan",
        ["stress_volt12"] = "+12V",
        ["stress_volt5"] = "+5V",
        ["stress_volt33"] = "+3.3V",
        ["stress_vcore"] = "Vcore",
        ["stress_all_sensors"] = "All sensors → Monitoring",
        ["stress_summary"] = "Summary",
        ["stress_sum_temp"] = "Temperature (min / avg / max)",
        ["stress_sum_load"] = "Average CPU load",
        ["stress_sum_clock"] = "Average CPU clock",
        ["stress_sum_throughput"] = "Throughput",
        ["stress_sum_errors"] = "Errors",
        ["stress_sum_temp_stop"] = "Stopped by temperature",
        ["stress_sum_temp_fmt"] = "min {0:0.0} / avg {1:0.0} / max {2:0.0} °C",
        ["stress_verdict_ok"] = "OK",
        ["stress_verdict_errors"] = "ALERT: errors {0}",
        ["stress_verdict_temp"] = "TEMPERATURE: limit",
        ["stress_verdict_both"] = "ALERT: errors {0} · TEMPERATURE: limit",
        ["stress_open_log"] = "Open log",
        ["stress_open_log_folder"] = "Log folder",
        ["stress_log_open_error"] = "Failed to open log: {0}",
        ["stress_profile"] = "Profile",
        ["stress_profile_name"] = "Profile name",
        ["stress_profile_save"] = "Save profile",
        ["stress_profile_delete"] = "Delete",
        ["stress_profile_saved"] = "Profile saved: {0}",
        ["stress_profile_deleted"] = "Profile deleted: {0}",
        ["stress_profile_name_required"] = "Enter a profile name",
        ["stress_profile_builtin_no_delete"] = "Built-in profile cannot be deleted",
        ["stress_profile_error"] = "Profile error: {0}",
        ["stress_profile_unknown_kind"] = "Load type unavailable: {0}",
        ["profile_quick"] = "Quick",
        ["profile_full"] = "Full",
        ["profile_stability"] = "Stability",
        ["profile_network"] = "Network",
        ["profile_gpu"] = "GPU",
        ["stress_custom_duration"] = "Custom…",
        ["stress_custom_min"] = "Min",
        ["stress_custom_sec"] = "Sec",
        ["stress_sec_fmt"] = "{0} s",
        ["stress_min_sec_fmt"] = "{0} min {1} s",
        ["stress_started_fmt"] = "Starting: {0} for {1}, limit: {2}",
        ["stress_no_limit"] = "no limit",
        ["stress_bad_duration"] = "Duration must be 1–86400 seconds",
        ["stress_bad_gpu_temp"] = "GPU temperature limit must be a number ≥ 0 (0 = off)",
        ["stress_stop_on_error"] = "Stop on first error",
        ["stress_max_gpu_temp"] = "Max GPU temp, °C",
        ["stress_error_stop"] = "Stopped due to error",
        ["report_verdict"] = "Verdict",
        ["report_stress_btn"] = "Run stress test",
        ["mon_charts"] = "Charts",
        ["mon_col_chart"] = "Chart",
        ["mon_chart_add"] = "+ Chart",
        ["mon_chart_expand"] = "Expand / collapse chart",
        ["mon_chart_remove"] = "Remove chart",
        ["kind_cpu"] = "CPU",
        ["kind_cpuram"] = "CPU + RAM",
        ["kind_memory"] = "Memory",
        ["kind_gpu"] = "GPU",
        ["kind_disk"] = "Disk",
        ["kind_power"] = "Power (CPU+Disk)",
        ["kind_network"] = "Network",
        ["kind_integer"] = "Integer (INT)",
        ["kind_cache"] = "Cache",
        ["kind_linpack"] = "Linpack (LU)",
        ["kind_vram"] = "Video memory (VRAM)",
        ["kind_gpuvariable"] = "3D Variable (GPU)",
        ["kind_gpuadaptive"] = "3D Adaptive (GPU)",
        ["kind_gpucompute"] = "GPU Compute",
        ["kind_diskread"] = "Disk: read",
        ["kind_diskwrite"] = "Disk: write",

        ["bench_title"] = "Benchmark",
        ["bench_run"] = "Run benchmark",
        ["bench_results"] = "Results",
        ["bench_name"] = "Test",
        ["bench_score"] = "Score",
        ["bench_unit"] = "Unit",
        ["bench_details"] = "Details",
        ["bench_ref"] = "Ref, %",
        ["bench_running"] = "Running...",
        ["bench_done"] = "Benchmark finished",
        ["bench_error"] = "Benchmark error: {0}",

        ["mon_title"] = "Sensor monitoring",
        ["mon_sensors"] = "Sensors",
        ["mon_chart"] = "Sensor chart",
        ["mon_no_sensors"] = "No sensors found (administrator rights may be required)",
        ["mon_col_hardware"] = "Hardware",
        ["mon_col_name"] = "Sensor",
        ["mon_col_value"] = "Value",
        ["mon_col_unit"] = "Unit",
        ["mon_col_min"] = "Min",
        ["mon_col_max"] = "Max",
        ["mon_count"] = "Sensors: {0}",
        ["mon_select"] = "Select a sensor",
        ["mon_slot_empty"] = "Pick a sensor",
        ["mon_export_csv"] = "Export CSV",
        ["mon_export_saved"] = "CSV saved: {0}",
        ["mon_export_empty"] = "No data to export",
        ["mon_export_error"] = "CSV export error: {0}",

        ["report_title"] = "Report",
        ["report_build"] = "Build report",
        ["report_open"] = "Open",
        ["report_building"] = "Collecting data and building report...",
        ["report_saved"] = "Report saved: {0}",
        ["report_error"] = "Report error: {0}",
        ["report_hint"] = "HTML report with hardware, SMART, events, stress tests and verdict.",
        ["report_ai_btn"] = "AI report",
        ["report_ai_saved"] = "Saved: {0}",
        ["report_ai_open_folder"] = "Open folder",
        ["report_ai_error"] = "Error: {0}",
        ["verdict_disk"] = "Disk {0}: {1} — wear {2}%, {3} h",
        ["verdict_events"] = "Event logs: {0} errors, {1} warnings",
        ["verdict_events_ok"] = "Event logs: no critical errors found",
        ["verdict_smart_ok"] = "SMART: all drives healthy",
        ["verdict_smart_none"] = "SMART: data unavailable",

        ["settings_title"] = "Settings",
        ["settings_language"] = "Interface language",
        ["settings_lang_ru"] = "Russian",
        ["settings_lang_en"] = "English",
        ["settings_theme"] = "Theme",
        ["settings_theme_dark"] = "Dark",
        ["settings_poll"] = "Sensor polling interval",
        ["settings_ms"] = "ms",
        ["settings_hint"] = "Settings are applied immediately.",
        ["settings_saved"] = "Applied",
        ["settings_system"] = "System",
        ["settings_autostart"] = "Start with Windows (to tray)",
        ["settings_autostart_hint"] = "On startup the window opens minimized to the tray, no splash screen.",
        ["settings_report_dir"] = "Reports folder",
        ["settings_report_dir_browse"] = "Browse…",
        ["settings_report_dir_hint"] = "Where HTML/PDF/MD reports are saved. Default: the log folder next to the app.",
        ["settings_webdash"] = "LAN web dashboard (port 8099)",
        ["settings_webdash_hint"] = "Open http://this-PC-IP:8099/ from a phone or another PC in the same network — live sensors. Requires admin rights.",
        ["settings_alerts"] = "Notifications (alerts)",
        ["alerts_enable"] = "Enable notifications",
        ["alerts_cpu_limit"] = "CPU threshold, °C",
        ["alerts_gpu_limit"] = "GPU threshold, °C",
        ["alerts_hint"] = "When a threshold is exceeded — a tray notification and a sound alert. Repeats at most once per minute and only after the temperature drops 5 °C below the threshold.",
        ["alerts_range_hint"] = "Threshold: 30 to 120 °C. Settings are applied immediately.",
        ["alerts_invalid"] = "Threshold must be a number from 30 to 120 °C",
        ["alert_cpu_temp"] = "CPU temperature {0} °C (threshold {1} °C)",
        ["alert_gpu_temp"] = "GPU temperature {0} °C (threshold {1} °C)",
        ["tray_open"] = "Open",
        ["tray_hide"] = "Hide",
        ["tray_exit"] = "Exit",
        ["tray_tooltip_both"] = "AIO-ST — CPU {0}°C / GPU {1}°C",
        ["tray_tooltip_cpu"] = "AIO-ST — CPU {0}°C",
        ["tray_tooltip_gpu"] = "AIO-ST — GPU {0}°C",
        ["tray_tooltip_none"] = "AIO-ST",

        // v0.5.0 UI localization
        ["common_na"] = "n/a",
        ["dash_health"] = "Health",
        ["dash_restart_admin"] = "Restart as administrator",
        ["dash_smart_hint_admin"] = "SMART counters are unavailable for this drive: the bus/driver does not report them (try CrystalDiskInfo or smartctl).",
        ["dash_smart_hint_user"] = "Some SMART fields are unavailable: run as administrator.",
        ["verdict_overall_critical"] = "Critical issues",
        ["verdict_overall_warning"] = "Issues found",
        ["verdict_overall_ok"] = "All good",
        ["verdict_overall_unknown"] = "No data",
        ["bench_desc"] = "Benchmark — speed measurement: CPU Single/Multi — million operations/s (Mops), Memory — MB/s copy, Disk — MB/s write/read of 256 MB, GPU — OpenGL fps. Higher = better. Compare results before/after changes (upgrade, drivers, settings) — absolute numbers depend on your hardware.",
        ["bench_more_better"] = "Higher = better",
        ["bench_latency_hint"] = "Memory Latency: lower = better",
        ["bench_history_title"] = "History / comparison",
        ["bench_prev"] = "Previous",
        ["bench_current"] = "Current",
        ["bench_delta"] = "Change",
        ["bench_hist_empty"] = "No saved measurements yet — click “Run benchmark”",
        ["bench_hist_latest_no_prev"] = "Latest saved measurement: {0} — no previous measurement",
        ["bench_hist_latest_prev"] = "Latest saved measurement: {0} — compared with measurement from {1}",
        ["bench_hist_save_error"] = "Measurement finished, but saving history failed: {0}",
        ["bench_hist_saved_no_prev"] = "Measurement saved: {0} — no previous measurement",
        ["bench_hist_saved_prev"] = "Measurement saved: {0} — compared with previous measurement from {1}",
        ["settings_poll_label"] = "Sensor polling interval, ms (1000 = 1 second)",
        ["settings_poll_hint"] = "500 ms = 0.5 s · 1000 ms = 1 s · 2000 ms = 2 s",
        ["settings_theme_line"] = "Theme: dark",
        ["poll_500"] = "500 ms (0.5 s)",
        ["poll_1000"] = "1000 ms (1 s)",
        ["poll_2000"] = "2000 ms (2 s)"
    };

    // VerdictService (AIO.St.Stress) returns Russian Area/Title strings; translate them
    // in the App layer when the UI culture is English. Detail is left as returned.
    private static readonly Dictionary<string, string> VerdictEn = new(StringComparer.Ordinal)
    {
        ["SMART"] = "SMART",
        ["Стресс-тесты"] = "Stress tests",
        ["Датчики"] = "Sensors",
        ["Журнал событий"] = "Event log",
        ["Устройства"] = "Devices",
        ["Нет данных"] = "No data",
        ["Ошибка оценки"] = "Evaluation error",
        ["OK"] = "OK",
        ["WHEA-Logger"] = "WHEA-Logger",
        ["Проблемные устройства"] = "Problem devices",
        ["Диск"] = "Disk",
        ["Память"] = "Memory",
        ["Питание"] = "Power",
        ["Сеть"] = "Network",
        ["Вентилятор"] = "Fan",
        ["Критическое состояние"] = "Critical state",
        ["Есть замечания"] = "Issues found",
        ["критическая проблема"] = "critical issue",
        ["замечание"] = "issue"
    };

    static AppLocalizer()
    {
        // Optional override: Localization/AppStrings.{ru,en}.json next to the exe.
        // Built-in dictionaries above remain the fallback.
        try
        {
            var dir = System.IO.Path.Combine(System.AppContext.BaseDirectory, "Localization");
            MergeJson(Ru, System.IO.Path.Combine(dir, "AppStrings.ru.json"));
            MergeJson(En, System.IO.Path.Combine(dir, "AppStrings.en.json"));
        }
        catch { /* ignore: built-in strings are used */ }
    }

    private static void MergeJson(Dictionary<string, string> target, string path)
    {
        try
        {
            if (!System.IO.File.Exists(path)) return;
            using var doc = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(path));
            if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object) return;
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (prop.Value.ValueKind == System.Text.Json.JsonValueKind.String)
                    target[prop.Name] = prop.Value.GetString() ?? prop.Name;
            }
        }
        catch { /* ignore malformed file */ }
    }

    public AppLocalizer(ILocalizer? core = null)
    {
        _core = core;
        if (_core is not null)
        {
            try { _core.Culture = _culture; } catch { /* ignore */ }
        }
    }

    public string Culture
    {
        get => _culture;
        set
        {
            _culture = string.Equals(value, "en", System.StringComparison.OrdinalIgnoreCase) ? "en" : "ru";
            if (_core is not null)
            {
                try { _core.Culture = _culture; } catch { /* ignore */ }
            }
        }
    }

    public const string VerdictAreaPrefix = "\u0001area:";
    public const string VerdictTitlePrefix = "\u0001title:";

    public static string VerdictAreaKey(string? area) => VerdictAreaPrefix + (area ?? string.Empty);
    public static string VerdictTitleKey(string? title) => VerdictTitlePrefix + (title ?? string.Empty);

    public string L(string key)
    {
        if (string.IsNullOrEmpty(key)) return string.Empty;
        if (key.StartsWith(VerdictAreaPrefix, StringComparison.Ordinal))
            return VerdictArea(key[VerdictAreaPrefix.Length..]);
        if (key.StartsWith(VerdictTitlePrefix, StringComparison.Ordinal))
            return VerdictTitle(key[VerdictTitlePrefix.Length..]);
        var dict = _culture == "en" ? En : Ru;
        if (dict.TryGetValue(key, out var value)) return value;
        if (_core is not null)
        {
            try
            {
                var coreValue = _core.L(key);
                if (!string.IsNullOrEmpty(coreValue) && coreValue != key) return coreValue;
            }
            catch { /* ignore */ }
        }
        return key;
    }

    public string this[string key] => L(key);

    /// <summary>Translates a VerdictService area name for the current UI culture.</summary>
    public string VerdictArea(string? area)
    {
        if (_culture != "en" || string.IsNullOrEmpty(area)) return area ?? string.Empty;
        return VerdictEn.TryGetValue(area, out var en) ? en : area;
    }

    /// <summary>
    /// Translates a VerdictService item title (exact match or "prefix — suffix"),
    /// e.g. "Память — критическая проблема" → "Memory — critical issue".
    /// Unknown model names are kept as-is.
    /// </summary>
    public string VerdictTitle(string? title)
    {
        if (_culture != "en" || string.IsNullOrEmpty(title)) return title ?? string.Empty;
        if (VerdictEn.TryGetValue(title, out var en)) return en;
        const string sep = " — ";
        var idx = title.IndexOf(sep, StringComparison.Ordinal);
        if (idx > 0)
        {
            var left = title[..idx];
            var right = title[(idx + sep.Length)..];
            var leftTr = VerdictEn.TryGetValue(left, out var l) ? l : left;
            var rightTr = VerdictEn.TryGetValue(right, out var r) ? r : right;
            return leftTr + sep + rightTr;
        }
        return title;
    }
}

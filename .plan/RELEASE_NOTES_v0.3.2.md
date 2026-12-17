# AIO-ST v0.3.2 — SMART починен (CIM-ассоциация)

## Результат

От администратора SMART теперь читается: **`NVMe KINGSTON SNV3S10 | NVMe | 932 | OK | 0% | — | —/— | 34 °C`**
(температура 34 °C, износ 0 %; часы и ошибки — «—», т.к. этот NVMe их не отдаёт).

## Что исправлено

- **Причина**: прямой запрос `SELECT … FROM MSFT_StorageReliabilityCounter` возвращает 0 объектов, а `System.Management` (`ManagementObject.GetRelated`) ассоциацию не видит.
- **Решение**: чтение через **CIM/MI** (`Microsoft.Management.Infrastructure 3.0.0`): `CimSession.QueryInstances(MSFT_PhysicalDisk)` → `EnumerateAssociatedInstances(…, "MSFT_PhysicalDiskToStorageReliabilityCounter", "MSFT_StorageReliabilityCounter", "PhysicalDisk", "StorageReliabilityCounter")`. Значения: Temperature, Wear; `null` → `PowerOnHours/ReadErrorsTotal/WriteErrorsTotal = -1` → «—».
- Прежние пути (System.Management, прямой SELECT) оставлены как fallback.
- «Недоступно» теперь только если нет ни температуры, ни износа, ни часов.
- Тесты: 41/41 (4 новых на маппинг/сентинелы).

## Ассеты

- `AIO-ST-Desktop-0.3.2-win-x64.exe` — GUI, один файл, .NET не нужен;
- `AIO-ST-CLI-0.3.2-win-x64.exe` — CLI, один файл, .NET не нужен.

Лицензия MIT.

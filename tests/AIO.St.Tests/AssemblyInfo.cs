using Xunit;

// Тесты короткие, но CPU-стресс занимает все ядра: отключаем параллельный запуск
// тестовых классов, чтобы результаты были стабильными на любом ПК.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

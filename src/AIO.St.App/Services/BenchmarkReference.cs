namespace AIO.St.App.Services;

/// <summary>
/// Reference ("typical") benchmark scores for a modern desktop:
/// Intel Core i7-14700F, RTX 5060, DDR5-5600, NVMe SSD — measured with AIO-ST v0.11.
/// Used only for the "Ref %" column; unknown benchmarks show "—".
/// </summary>
public static class BenchmarkReference
{
    private static readonly Dictionary<string, double> Ref = new(StringComparer.OrdinalIgnoreCase)
    {
        ["CPU Single-Core"] = 161.9,
        ["CPU Multi-Core"] = 4265.1,
        ["Memory Copy"] = 36316.0,
        ["GPU (OpenGL)"] = 1200.7,
        ["AES"] = 9933.6,
        ["SHA-256"] = 2405.6,
        ["Memory Latency"] = 80.68,   // lower is better, shown as-is
        ["Disk Write (256 MB)"] = 1881.9,
        ["Disk Read (256 MB)"] = 5761.4,
        ["Disk 4K Random"] = 355823.5,
    };

    public static double? Get(string name) => Ref.TryGetValue(name, out var v) ? v : null;
}

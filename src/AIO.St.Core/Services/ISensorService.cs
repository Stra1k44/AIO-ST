using AIO.St.Core.Models;

namespace AIO.St.Core.Services;

public interface ISensorService : IDisposable
{
    /// <summary>Enables the required hardware groups and opens the monitor (idempotent).</summary>
    void Open();

    /// <summary>Polls every sensor once and appends a snapshot to the history (last 600).</summary>
    void Update();

    IReadOnlyList<SensorItem> GetAll();

    SensorSnapshot GetSnapshot();

    /// <summary>Last 600 samples (ring buffer).</summary>
    IReadOnlyList<SensorSnapshot> GetHistory();

    long UpdateCount { get; }
}

using AIO.St.Core.Models;

namespace AIO.St.Core.Services;

public interface IHardwareCollector
{
    HardwareInfo Collect();
}

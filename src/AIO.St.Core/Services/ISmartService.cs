using AIO.St.Core.Models;

namespace AIO.St.Core.Services;

public interface ISmartService
{
    List<SmartInfo> Collect();
}

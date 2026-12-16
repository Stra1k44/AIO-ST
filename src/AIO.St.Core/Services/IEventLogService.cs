using AIO.St.Core.Models;

namespace AIO.St.Core.Services;

public interface IEventLogService
{
    EventSummary Collect(int days = 7);
}

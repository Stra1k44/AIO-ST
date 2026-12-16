using System;
using AIO.St.Core.Services;
using Xunit;

namespace AIO.St.Tests;

public class SensorServiceTests
{
    [Fact]
    public void Open_And_Update_Do_Not_Throw_And_UpdateCount_Grows()
    {
        using var sensors = new SensorService();

        var initial = sensors.UpdateCount;

        var ex = Record.Exception(() =>
        {
            sensors.Open();
            sensors.Open(); // повторный Open идемпотентен
            sensors.Update();
        });

        Assert.Null(ex);
        Assert.True(sensors.UpdateCount > initial, "UpdateCount должен увеличиваться после Update()");

        var afterFirst = sensors.UpdateCount;

        var ex2 = Record.Exception(() => sensors.Update());
        Assert.Null(ex2);
        Assert.True(sensors.UpdateCount > afterFirst, "UpdateCount должен увеличиваться на каждый Update()");

        // На машине без датчиков список может быть пустым — это допустимо;
        // важно, что обращение не бросает исключение.
        var all = Record.Exception(() => sensors.GetAll());
        Assert.Null(all);

        var snapshot = Record.Exception(() => sensors.GetSnapshot());
        Assert.Null(snapshot);

        var history = Record.Exception(() => sensors.GetHistory());
        Assert.Null(history);
    }
}

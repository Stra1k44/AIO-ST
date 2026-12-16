using AIO.St.Core.Services;
using Xunit;

namespace AIO.St.Tests;

public class JsonLocalizerTests
{
    [Theory]
    [InlineData("nav.dashboard")]
    [InlineData("nav.report")]
    [InlineData("common.yes")]
    [InlineData("common.cancel")]
    public void Ru_And_En_Return_Different_NonEmpty_Strings(string key)
    {
        var localizer = new JsonLocalizer();

        localizer.Culture = "ru";
        var ru = localizer.L(key);

        localizer.Culture = "en";
        var en = localizer.L(key);

        Assert.False(string.IsNullOrWhiteSpace(ru), "ru-строка для ключа '" + key + "' не должна быть пустой");
        Assert.False(string.IsNullOrWhiteSpace(en), "en-строка для ключа '" + key + "' не должна быть пустой");
        Assert.NotEqual(key, ru);
        Assert.NotEqual(key, en);
        Assert.NotEqual(ru, en);
    }

    [Fact]
    public void Unknown_Key_Returns_Key_Itself()
    {
        var localizer = new JsonLocalizer();

        Assert.Equal("definitely.unknown.key.12345", localizer.L("definitely.unknown.key.12345"));

        localizer.Culture = "en";
        Assert.Equal("definitely.unknown.key.12345", localizer["definitely.unknown.key.12345"]);
    }

    [Fact]
    public void Default_Culture_Is_Russian_And_En_Changes_Output()
    {
        var localizer = new JsonLocalizer();
        Assert.Equal("ru", localizer.Culture);

        var ru = localizer.L("nav.dashboard");
        localizer.Culture = "en";
        Assert.Equal("en", localizer.Culture);
        var en = localizer.L("nav.dashboard");

        Assert.NotEqual(ru, en);
    }

    [Fact]
    public void Indexer_Matches_L_Method()
    {
        var localizer = new JsonLocalizer();
        Assert.Equal(localizer.L("nav.stress"), localizer["nav.stress"]);
    }
}

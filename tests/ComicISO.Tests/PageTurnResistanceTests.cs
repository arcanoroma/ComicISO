using ComicISO.UI;

namespace ComicISO.Tests;

public sealed class PageTurnResistanceTests
{
    [Theory]
    [InlineData(-1, 1)]
    [InlineData(1, -1)]
    public void DeliberateRepeatedInputTurnsInReadingOrder(double delta, int expected)
    {
        var resistance = new PageTurnResistance();
        Assert.Equal(0, resistance.Push(delta, true, true, 1000));
        Assert.Equal(0, resistance.Push(delta, true, true, 1100));
        Assert.Equal(expected, resistance.Push(delta, true, true, 1200));
        Assert.Equal(0, resistance.Progress);
    }

    [Fact]
    public void OneLargeEventNeverTurnsAndFastBurstRequiresMoreTime()
    {
        var resistance = new PageTurnResistance();
        Assert.Equal(0, resistance.Push(-120, false, true, 1000));
        Assert.Equal(0, resistance.Push(-120, false, true, 1010));
        Assert.Equal(0, resistance.Push(-120, false, true, 1020));
        Assert.Equal(1, resistance.Push(-1, false, true, 1200));
    }

    [Fact]
    public void LeavingEdgeAndChangingDirectionDiscardPressure()
    {
        var resistance = new PageTurnResistance();
        resistance.Push(-1, false, true, 1000);
        resistance.Push(-1, false, true, 1100);
        Assert.Equal(0, resistance.Push(-1, false, false, 1200));
        Assert.Equal(0, resistance.Progress);
        resistance.Push(-1, true, true, 1300);
        resistance.Push(-1, true, true, 1400);
        Assert.Equal(0, resistance.Push(1, true, true, 1500));
        Assert.InRange(resistance.Progress, .39, .41);
    }

    [Fact]
    public void PauseDiscardsPressureAndCooldownPreventsSkippingPages()
    {
        var resistance = new PageTurnResistance();
        resistance.Push(-1, true, true, 1000);
        resistance.Push(-1, true, true, 1100);
        Assert.Equal(0, resistance.Push(-1, true, true, 2000));
        resistance.Push(-1, true, true, 2100);
        Assert.Equal(1, resistance.Push(-1, true, true, 2200));
        Assert.Equal(0, resistance.Push(-1, true, true, 2300));
        Assert.Equal(0, resistance.Push(-1, true, true, 2400));
        Assert.Equal(0, resistance.Push(-1, true, true, 2500));
        Assert.Equal(0, resistance.Push(-1, true, true, 2700));
        Assert.Equal(0, resistance.Push(-1, true, true, 2800));
        Assert.Equal(1, resistance.Push(-1, true, true, 2900));
    }
}

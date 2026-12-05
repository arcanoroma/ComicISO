using ComicISO.UI;
namespace ComicISO.Tests;
public sealed class WheelPageAnchorTests
{
    [Fact]
    public void ContinuousWheelInputStaysAnchoredForTheEntireGesture()
    {
        var anchor = new WheelPageAnchor();
        anchor.Start(1000);
        for (var t = 1100; t <= 5000; t += 100) Assert.True(anchor.Consume(t));
        Assert.False(anchor.Consume(5250));
        Assert.False(anchor.Consume(5300));
    }
    [Fact]
    public void NewGestureAfterPauseScrollsImmediately()
    {
        var anchor = new WheelPageAnchor();
        anchor.Start(1000);
        Assert.False(anchor.Consume(1300));
        anchor.Start(2000);
        Assert.True(anchor.Consume(2100));
        anchor.Reset();
        Assert.False(anchor.Consume(2150));
    }
}

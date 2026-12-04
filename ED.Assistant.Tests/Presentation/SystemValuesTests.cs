using ED.Assistant.Domain.Events;
using ED.Assistant.Domain.System;
using ED.Assistant.Presentation.ViewModels.System;

namespace ED.Assistant.Tests.Presentation;

/// <summary>Estimated values on the System page: per body, and for the whole system.</summary>
public sealed class SystemValuesTests
{
    private static SystemBodyNode Body(int id, ScanEvent? scan) => new() { BodyId = id, Name = "Body " + id, Type = "Planet", Scan = scan };

    private static SystemBodyNode Earthlike() => Body(3, new ScanEvent { BodyId = 3, PlanetClass = "Earthlike body", MassEM = 1.0 });

    private static SystemBodyNode Star() =>
        Body(0, new ScanEvent { BodyId = 0, StarType = "K", StellarMass = 1.0, WasDiscovered = true });

    [Fact]
    public void Planet_ShowsItsValues_AndIsMarkedValuable()
    {
        var body = SystemBodyNodeViewModel.BuildTree([Earthlike()])[0];

        Assert.True(body.HasValue);
        Assert.Equal("737,434 cr", body.ScanValue);
        Assert.Equal("4,433,370 cr", body.MappedValue);
        Assert.True(body.IsValuable);
        Assert.Equal("4.43 M", body.ValueBadge);
    }

    [Fact]
    public void Star_HasNoMappedValue_AndNoBadge()
    {
        var body = SystemBodyNodeViewModel.BuildTree([Star()])[0];

        Assert.Equal("1,218 cr", body.ScanValue);
        Assert.Equal("-", body.MappedValue);
        Assert.False(body.IsValuable);
        Assert.Equal("", body.ValueBadge);
    }

    [Fact]
    public void BeltOrUnscannedBody_HasNoValue()
    {
        var body = SystemBodyNodeViewModel.BuildTree([Body(9, null)])[0];

        Assert.False(body.HasValue);
        Assert.Equal("-", body.ScanValue);
    }

    [Fact]
    public void SystemValue_AddsEveryScannedBody_ChildrenIncluded()
    {
        var star = Star();
        star.Children.Add(Earthlike());

        Assert.Equal("Worth 0.74 M scanned · 4.43 M mapped", SystemViewModel.ValueOf([star]));
        Assert.Equal("Worth 1,200 cr", SystemViewModel.ValueOf([Body(1, new ScanEvent { StarType = "M", StellarMass = 0.0, WasDiscovered = true })]));
        Assert.Equal("", SystemViewModel.ValueOf([Body(9, null)]));
    }
}

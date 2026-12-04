using ED.Assistant.Plugins.MarketConnector.Carrier;
using ED.Assistant.Plugins.MarketConnector.Pages;

namespace ED.Assistant.Tests.MarketConnector;

/// <summary>The Carrier Cargo page: the carrier as Frontier last described it.</summary>
public sealed class CarrierPageTests
{
    private sealed class FakeCarrierData(FleetCarrier? carrier, string? result = null, bool signedIn = true) : ICarrierData
    {
        public FleetCarrier? Current { get; set; } = carrier;
        public string? LastResult { get; set; } = result;
        public bool IsSignedIn { get; } = signedIn;
        public int Refreshes { get; private set; }
        public event EventHandler? Changed;

        public Task RefreshAsync(CancellationToken cancellationToken = default)
        {
            Refreshes++;
            Changed?.Invoke(this, EventArgs.Empty);
            return Task.CompletedTask;
        }
    }

    private static FleetCarrier Carrier() =>
        FleetCarrier.From(FleetCarrierTests.SampleJson(), new DateTimeOffset(2026, 12, 4, 14, 0, 0, TimeSpan.Zero))!;

    [Fact]
    public void ShowsTheCarrier()
    {
        using var page = new CarrierPageViewModel(new FakeCarrierData(Carrier(), "Read from Frontier at 14:00."));

        Assert.True(page.HasCarrier);
        Assert.Equal("My Carrier (X9Z-12X)", page.Title);
        Assert.Equal("Colonia · Normal operation · Docking: squadron and friends", page.Subtitle);
        Assert.Equal("1.5 B cr", page.Balance);
        Assert.Equal("1.25 B cr available, 250 M cr reserved", page.BalanceNote);
        Assert.Equal("650 / 1,000 t", page.Fuel);
        Assert.Equal(65, page.FuelPercent);
        Assert.Equal("21,000 t", page.FreeSpace);
        Assert.Equal("1,700 t", page.CargoTons);
        Assert.Equal(new CarrierCargoRow("Tritium", "1,500 t", "75 M cr", ""), page.Cargo[0]);
        Assert.Equal(new CarrierOrderRow("Selling", "Gold", "200 t", "9,500 cr", true), page.Orders[0]);
        Assert.Equal(new CarrierOrderRow("Buying", "Steel", "1,200 t of 5,000 t", "4,500 cr", false), page.Orders[1]);
        Assert.True(page.HasCargo);
        Assert.Equal("Read from Frontier at 14:00.", page.Status);
    }

    [Fact]
    public void WithoutACarrier_SaysWhatToDo()
    {
        using var signedIn = new CarrierPageViewModel(new FakeCarrierData(null));
        Assert.False(signedIn.HasCarrier);
        Assert.Contains("carrier management screen", signedIn.Status);

        using var signedOut = new CarrierPageViewModel(new FakeCarrierData(null, signedIn: false));
        Assert.Contains("Sign in to Frontier", signedOut.Status);
    }

    [Fact]
    public async Task Refresh_AsksAndShowsTheAnswer()
    {
        var data = new FakeCarrierData(null);
        using var page = new CarrierPageViewModel(data);
        data.Current = Carrier();

        await page.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(1, data.Refreshes);
        Assert.True(page.HasCarrier);
    }

    [Theory]
    [InlineData(999, "999 cr")]
    [InlineData(12_500_000, "12.5 M cr")]
    [InlineData(2_000_000_000, "2 B cr")]
    public void Credits(long credits, string text) => Assert.Equal(text, CarrierPageViewModel.Credits(credits));

    [Theory]
    [InlineData("normalOperation", "Normal operation")]
    [InlineData("pendingDecommission", "Pending decommission")]
    [InlineData("", "")]
    public void Words(string state, string text) => Assert.Equal(text, CarrierPageViewModel.Words(state));
}

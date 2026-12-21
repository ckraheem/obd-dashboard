using OdbDashboard.Diagnostics;
using OdbDashboard.Simulation;

namespace OdbDashboard.Core.Tests;

public class DiagnosticsTests : IAsyncLifetime
{
    DemoAdapter adapter = null!;

    public async Task InitializeAsync() => adapter = await DemoAdapter.Start();

    public async Task DisposeAsync() => await adapter.DisposeAsync();

    [Fact]
    public async Task HealthReport_ListsCodesWithDescriptions()
    {
        adapter.State.StoredDtcs.Clear();
        adapter.State.StoredDtcs.Add("P0420");
        adapter.State.PendingDtcs.Clear();
        adapter.State.PendingDtcs.Add("P0171");
        adapter.State.MilOn = true;

        await using var connection = adapter.CreateConnection();
        await connection.Connect();
        var report = await new DiagnosticsService(connection).ReadHealthReport();

        Assert.NotNull(report.Vin);
        Assert.True(report.MilOn);
        var stored = Assert.Single(report.TroubleCodes, c => c.Kind == DtcKind.Stored);
        Assert.Equal("P0420", stored.Code);
        Assert.Contains("Catalyst", stored.Description);
        Assert.Contains(report.TroubleCodes, c => c.Kind == DtcKind.Pending && c.Code == "P0171");
    }

    [Fact]
    public async Task ClearCodes_RefusesWithoutConfirmation()
    {
        await using var connection = adapter.CreateConnection();
        await connection.Connect();
        var service = new DiagnosticsService(connection);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ClearTroubleCodes(userConfirmedReadinessReset: false));
    }

    [Fact]
    public async Task ClearCodes_ClearsStoredCodes_WhenConfirmed()
    {
        adapter.State.StoredDtcs.Clear();
        adapter.State.StoredDtcs.Add("P0301");

        await using var connection = adapter.CreateConnection();
        await connection.Connect();
        var service = new DiagnosticsService(connection);

        Assert.True(await service.ClearTroubleCodes(userConfirmedReadinessReset: true));
        var report = await service.ReadHealthReport();
        Assert.DoesNotContain(report.TroubleCodes, c => c.Kind == DtcKind.Stored);
    }

    [Theory]
    [InlineData("P0420", false)]
    [InlineData("P1457", true)]
    [InlineData("P3400", false)]
    [InlineData("P3000", true)]
    public void ManufacturerSpecificCodes(string code, bool expected) =>
        Assert.Equal(expected, new TroubleCode(code, DtcKind.Stored, null).IsManufacturerSpecific);
}

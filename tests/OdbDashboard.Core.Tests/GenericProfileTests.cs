using OdbDashboard.Vehicles;

namespace OdbDashboard.Core.Tests;

public class GenericProfileTests
{
    [Fact]
    public void Generic_DoesNotPinAProtocol_AndIsListed()
    {
        Assert.Null(VehicleProfileCatalog.Generic.ObdProtocol);
        Assert.Contains(VehicleProfileCatalog.Generic, VehicleProfileCatalog.All);
        Assert.Equal("Other car (any OBD-II)", VehicleProfileCatalog.Generic.DisplayName);
    }

    [Fact]
    public void Customize_AppliesSaneFigures_AndIgnoresNonsense()
    {
        var car = VehicleProfileCatalog.Customize(VehicleProfileCatalog.Generic, 60, 2.0, 7500);
        Assert.Equal(60, car.FuelTankLitres);
        Assert.Equal(2.0, car.DisplacementLitres);
        Assert.Equal(7500, car.RedlineRpm);
        Assert.True(car.TachometerMaxRpm >= 8500);

        var junk = VehicleProfileCatalog.Customize(VehicleProfileCatalog.Generic, 5000, 0.01, 99);
        Assert.Equal(VehicleProfileCatalog.Generic.FuelTankLitres, junk.FuelTankLitres);
        Assert.Equal(VehicleProfileCatalog.Generic.DisplacementLitres, junk.DisplacementLitres);
        Assert.Equal(VehicleProfileCatalog.Generic.RedlineRpm, junk.RedlineRpm);
    }
}

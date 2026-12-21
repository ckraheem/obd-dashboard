using OdbDashboard.Telemetry;
using OdbDashboard.Vehicles;
using Shiny.Obd.Commands;

namespace OdbDashboard.Core.Tests;

public class DerivedMetricsTests
{
    static readonly VehicleProfile City = VehicleProfileCatalog.HondaCity2025GccLx;

    [Fact]
    public void SpeedDensity_WideOpenThrottleAt3000_IsAboutThirtyFiveGramsPerSecond()
    {
        var values = new Dictionary<MetricId, double>
        {
            [MetricId.IntakeManifoldPressure] = 100,
            [MetricId.EngineRpm] = 3000,
            [MetricId.IntakeAirTemperature] = 30
        };

        var air = DerivedMetrics.SpeedDensityAirflow(values, City);

        // 100 kPa × 1.498 L × 0.85 × 25 /s ÷ (8.314 × 303.15 K) × 28.97 g/mol ≈ 36.6 g/s
        Assert.NotNull(air);
        Assert.InRange(air!.Value, 35, 38);
    }

    [Fact]
    public void FuelFlow_PrefersTheEcusOwnFuelRate()
    {
        var values = new Dictionary<MetricId, double>
        {
            [MetricId.ReportedFuelRate] = 4.2,
            [MetricId.MassAirFlow] = 50,
            [MetricId.EngineRpm] = 2000
        };

        Assert.Equal(4.2, DerivedMetrics.FuelFlowLitresPerHour(values, City, FuelSystemState.ClosedLoop));
    }

    [Fact]
    public void FuelFlow_FromMaf_UsesCommandedLambda()
    {
        var values = new Dictionary<MetricId, double>
        {
            [MetricId.MassAirFlow] = 10,
            [MetricId.EngineRpm] = 2000,
            [MetricId.CommandedLambda] = 1.0
        };

        // 10 g/s air ÷ 14.7 = 0.680 g/s fuel → ×3600 ÷ 745 = 3.29 L/h
        var flow = DerivedMetrics.FuelFlowLitresPerHour(values, City, FuelSystemState.ClosedLoop);
        Assert.InRange(flow!.Value, 3.25, 3.33);

        values[MetricId.CommandedLambda] = 0.85;   // enrichment → more fuel for the same air
        Assert.True(DerivedMetrics.FuelFlowLitresPerHour(values, City, FuelSystemState.OpenLoopLoadOrDeceleration) > flow);
    }

    [Fact]
    public void FuelFlow_IsZeroDuringDecelerationFuelCut()
    {
        var values = new Dictionary<MetricId, double>
        {
            [MetricId.MassAirFlow] = 6,
            [MetricId.EngineRpm] = 2200,
            [MetricId.AcceleratorPedal] = 0
        };

        Assert.Equal(0, DerivedMetrics.FuelFlowLitresPerHour(values, City, FuelSystemState.OpenLoopLoadOrDeceleration));
    }

    [Fact]
    public void FuelFlow_IsUnknown_WhenNothingToComputeItFrom()
    {
        var values = new Dictionary<MetricId, double> { [MetricId.EngineRpm] = 2000 };
        Assert.Null(DerivedMetrics.FuelFlowLitresPerHour(values, City, null));
    }

    [Fact]
    public void Apply_ComputesConsumptionOnlyWhenMoving()
    {
        var values = new Dictionary<MetricId, double>
        {
            [MetricId.ReportedFuelRate] = 6,
            [MetricId.EngineRpm] = 2000,
            [MetricId.VehicleSpeed] = 100
        };
        DerivedMetrics.Apply(values, City, VehicleCapabilities.None, null, null);
        Assert.Equal(6, values[MetricId.InstantConsumption], 3);
        Assert.Equal(16.667, values[MetricId.InstantEconomy], 3);

        values[MetricId.VehicleSpeed] = 0;
        DerivedMetrics.Apply(values, City, VehicleCapabilities.None, null, null);
        Assert.False(values.ContainsKey(MetricId.InstantConsumption));
    }

    [Fact]
    public void Apply_RangeUsesTankSizeAndAverage()
    {
        var values = new Dictionary<MetricId, double> { [MetricId.FuelLevel] = 50 };
        DerivedMetrics.Apply(values, City, VehicleCapabilities.None, null, tripAverageConsumption: 5.0);

        // 50 % of 40 L = 20 L at 5 L/100 km = 400 km
        Assert.Equal(400, values[MetricId.EstimatedRange], 1);
    }

    [Fact]
    public void DriveRatio_MatchesWheelRevolutions()
    {
        // 100 km/h on a 1.84 m tyre = 905.8 wheel rpm; 2000 engine rpm → 2.208:1
        var ratio = DerivedMetrics.DriveRatio(2000, 100, 1.84);
        Assert.Equal(2.208, ratio!.Value, 3);
        Assert.Null(DerivedMetrics.DriveRatio(2000, 2, 1.84));
    }
}

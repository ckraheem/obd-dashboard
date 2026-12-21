using OdbDashboard.Safety;
using OdbDashboard.Telemetry;

namespace OdbDashboard.Core.Tests;

/// <summary>
/// Fuel level from the Honda City instrument cluster (DA60 22 7029). The replies are the OBDb
/// Honda-City recordings from a 2023 City, written the way an ELM327 prints them with headers off.
/// </summary>
public class HondaMeterTests
{
    // 18DAF16010396270298FFC00 / 2100000002000000 / 220CE50E0C000000 / … → 35.96 L
    const string Reply3596 =
        "039\r0: 62 70 29 8F FC 00\r1: 00 00 00 02 00 00 00\r2: 0C E5 0E 0C 00 00 00\r3: 00 00 32 00 00 00 00\r" +
        "4: 00 00 00 00 00 00 00\r5: 00 00 00 00 00 00 00\r6: 00 00 00 00 00 00 00\r7: 00 00 00 00 00 00 00\r8: 00 00 55 55 55 55 55";

    // 220150022F → 5.59 L
    const string Reply559 =
        "039\r0: 62 70 29 8F FC 00\r1: 00 00 00 02 00 00 00\r2: 01 50 02 2F 00 00 00\r3: 00 00 32 00 00 00 00\r8: 00 00 55 55 55 55 55";

    [Fact]
    public void ParsesRecordedCityReplies()
    {
        Assert.Equal(35.96, HondaMeter.ParseFuelLitres(Reply3596)!.Value, 2);
        Assert.Equal(5.59, HondaMeter.ParseFuelLitres(Reply559)!.Value, 2);
    }

    [Fact]
    public void ParsesTheAppsOwnTraceFormat()
    {
        // The adapter log shows line breaks as ⏎.
        Assert.Equal(35.96, HondaMeter.ParseFuelLitres(Reply3596.Replace("\r", " ⏎ "))!.Value, 2);
    }

    [Theory]
    [InlineData("NO DATA")]
    [InlineData("7F 22 31")]
    [InlineData("CAN ERROR")]
    [InlineData("?")]
    [InlineData("")]
    public void AnythingElse_IsNotAFuelLevel(string reply) => Assert.Null(HondaMeter.ParseFuelLitres(reply));

    [Fact]
    public void ReadOnlyGuard_LetsTheMeterReadThrough_ButNotOtherService22Shapes()
    {
        var guard = new ReadOnlyObdConnection(null!);
        Assert.True(guard.IsAllowed("227029"));
        Assert.True(guard.IsAllowed("ATSHDA60F1"));
        Assert.True(guard.IsAllowed("227022"));         // odometer (HondaDids)
        Assert.False(guard.IsAllowed("2270"));          // malformed
        Assert.False(guard.IsAllowed("22702901"));      // extra data
        Assert.False(guard.IsAllowed("2E7029FF"));      // write data by identifier
        Assert.False(guard.IsAllowed("31010203"));      // routine control
    }
}

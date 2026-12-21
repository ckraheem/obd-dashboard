using OdbDashboard.Diagnostics;

namespace OdbDashboard.Core.Tests;

/// <summary>Replies captured from the 2025 Honda City GCC, where engine and CVT ECUs both answer.</summary>
public class MultiEcuResponseFilterTests
{
    [Theory]
    [InlineData("7F 01 12\r41 05 7B", "41 05 7B")]                       // CVT says "not supported" first
    [InlineData("41 05 7B\r7F 01 12", "41 05 7B")]
    [InlineData("41 0F 45\rNO DATA", "41 0F 45")]
    [InlineData("41 42 38 86\r41 42 38 B0\r41 42 38 38", "41 42 38 86\r41 42 38 B0\r41 42 38 38")]   // all positive: untouched
    [InlineData("41 0C 0B 98", "41 0C 0B 98")]                            // single line: untouched
    [InlineData("7F 01 12\rNO DATA", "7F 01 12\rNO DATA")]                // nothing positive: let the parser report it
    [InlineData("014\r0: 49 02 01 4A 48 4D\r1: 47 4D 35 38 31 30 30\r2: 30 30 30 30 30 30 31", "014\r0: 49 02 01 4A 48 4D\r1: 47 4D 35 38 31 30 30\r2: 30 30 30 30 30 30 31")] // multi-frame VIN
    public void Clean_KeepsTheModulesThatAnswered(string raw, string expected) =>
        Assert.Equal(expected, MultiEcuResponseFilter.Clean(raw));
}

/// <summary>Phantom C0300 / C0700 seen on the City: two modules each answering "no codes".</summary>
public class TroubleCodeMergeTests
{
    [Theory]
    [InlineData("43 00\r43 00", "43 00")]                                  // was decoded as C0300
    [InlineData("47 00\r47 00", "47 00")]                                  // was decoded as C0700
    [InlineData("43 01 01 33\r43 00", "43 01 01 33")]                      // engine P0133, CVT none
    [InlineData("43 00\r43 01 07 00", "43 01 07 00")]
    [InlineData("43 01 01 33\r43 01 07 00", "43 02 01 33 07 00")]          // codes from both modules
    [InlineData("43 01 03 01\r43 01 03 01", "43 01 03 01")]                // same code twice → once
    [InlineData("43 00", "43 00")]                                         // single module: untouched
    public void MergesPerModuleReplies(string raw, string expected) =>
        Assert.Equal(expected, MultiEcuResponseFilter.MergeTroubleCodeReplies(raw));

    sealed class FakeTransport(string reply) : Shiny.Obd.IObdTransport
    {
        public bool IsConnected => true;
        public Task Connect(CancellationToken ct = default) => Task.CompletedTask;
        public Task Disconnect() => Task.CompletedTask;
        public Task<string> Send(string command, CancellationToken ct = default) =>
            Task.FromResult(command.StartsWith("AT") ? (command.StartsWith("ATI") ? "ELM327 v2.3" : "OK") : reply);
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Theory]
    [InlineData("43 00\r43 00")]
    [InlineData("43 00\r7F 03 11")]
    public async Task TwoModulesWithNoCodes_ReadAsNoCodes(string reply)
    {
        await using var connection = new Shiny.Obd.ObdConnection(new MultiEcuResponseFilter(new FakeTransport(reply)), new Shiny.Obd.Elm327AdapterProfile("7"));
        await connection.Connect();
        Assert.Empty(await connection.Execute(Shiny.Obd.Commands.DtcReadCommand.Stored));
    }

    [Fact]
    public async Task CodesFromBothModules_AreAllReported()
    {
        await using var connection = new Shiny.Obd.ObdConnection(new MultiEcuResponseFilter(new FakeTransport("43 01 01 33\r43 01 07 00")), new Shiny.Obd.Elm327AdapterProfile("7"));
        await connection.Connect();
        var codes = await connection.Execute(Shiny.Obd.Commands.DtcReadCommand.Stored);
        Assert.Equal(["P0133", "P0700"], codes.OrderBy(x => x));
    }
}

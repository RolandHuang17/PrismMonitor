using PrismMonitor.Telemetry.Network;
using Xunit;

namespace PrismMonitor.Tests;

public class MihomoControlTests
{
    [Theory]
    [InlineData("""{"delay":85}""", 85)]
    [InlineData("""{"delay":142,"meanDelay":150}""", 142)]
    [InlineData("""{"delay":0}""", null)]
    [InlineData("""{"message":"timeout"}""", null)]
    [InlineData("", null)]
    [InlineData("not-json", null)]
    public void ParseDelayResponse_ExtractsPositiveMilliseconds(string json, int? expected)
    {
        Assert.Equal(expected, MihomoPipeClient.ParseDelayResponse(json));
    }
}

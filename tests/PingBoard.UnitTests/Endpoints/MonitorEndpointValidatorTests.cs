using AwesomeAssertions;
using PingBoard.Application.Features.Endpoints;
using Xunit;

namespace PingBoard.UnitTests.Endpoints;

public sealed class MonitorEndpointValidatorTests
{
    [Fact]
    public void Validate_WithValidRequest_ReturnsNull()
    {
        var req = new UpsertMonitorEndpointRequest(
            Name: "Orders API",
            Url: "https://api.example.com/orders/health",
            IntervalSeconds: 60,
            TimeoutSeconds: 10,
            ExpectedStatusCodes: "200-299,301");

        MonitorEndpointValidator.Validate(req).Should().BeNull();
    }

    [Fact]
    public void Validate_WhenTimeoutNotLessThanInterval_ReturnsError()
    {
        var req = new UpsertMonitorEndpointRequest(
            Name: "Fast Check",
            Url: "https://api.example.com/health",
            IntervalSeconds: 30,
            TimeoutSeconds: 30);

        MonitorEndpointValidator.Validate(req).Should().NotBeNull();
    }

    [Theory]
    [InlineData("ftp://example.com")]
    [InlineData("file:///etc/passwd")]
    [InlineData("not-a-url")]
    public void Validate_WithNonHttpUrl_ReturnsError(string badUrl)
    {
        var req = new UpsertMonitorEndpointRequest(Name: "Bad", Url: badUrl);

        MonitorEndpointValidator.Validate(req).Should().NotBeNull();
    }
}

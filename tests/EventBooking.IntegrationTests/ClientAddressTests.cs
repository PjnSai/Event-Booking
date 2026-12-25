using System.Net;
using EventBooking.Web.Security;

namespace EventBooking.IntegrationTests;

public class ClientAddressTests
{
    private static string Key(string? address) => ClientAddress.Key(address is null ? null : IPAddress.Parse(address));

    [Theory]
    [InlineData("203.0.113.7", "203.0.113.7")]
    [InlineData("203.0.113.7", "::ffff:203.0.113.7")]
    [InlineData("2001:db8:1:2::1", "2001:db8:1:2:ffff:ffff:ffff:ffff")]
    [InlineData("fe80::1%3", "fe80::2")]
    [InlineData(null, null)]
    public void The_same_visitor_gets_the_same_key(string? first, string? second) => Assert.Equal(Key(first), Key(second));

    [Theory]
    [InlineData("203.0.113.7", "203.0.113.8")]
    [InlineData("::ffff:203.0.113.7", "::ffff:203.0.113.8")]
    [InlineData("2001:db8:1:2::1", "2001:db8:1:3::1")]
    [InlineData("2001:db8:1:2::1", "2001:db9:1:2::1")]
    [InlineData(null, "203.0.113.7")]
    [InlineData(null, "::")]
    public void Different_visitors_get_different_keys(string? first, string? second) =>
        Assert.NotEqual(Key(first), Key(second));
}

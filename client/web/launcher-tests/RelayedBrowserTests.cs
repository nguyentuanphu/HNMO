using System.Net;
using Microsoft.AspNetCore.Http;
using NUnit.Framework;

/// <summary>
/// i230: the game server takes a player for the host only when the relay sends this computer's address with the
/// browser's port; everybody else who looks local gets port 0.
/// </summary>
[TestFixture]
public class RelayedBrowserTests
{
    [TestCase("127.0.0.1", "localhost", "", 51234)]
    [TestCase("127.0.0.1", "localhost", "", 0, false)]
    [TestCase("::1", "[::1]", "", 51234)]
    [TestCase("::ffff:127.0.0.1", "127.0.0.1", "", 51234)]
    [TestCase("127.0.0.1", "play.example.test", "", 0)]
    [TestCase("::ffff:127.0.0.1", "play.example.test", "", 0)]
    [TestCase("127.0.0.1", "localhost", "X-Forwarded-For", 0)]
    [TestCase("127.0.0.1", "localhost", "X-Original-Proto", 0)]
    [TestCase("198.51.100.25", "play.example.test", "", 51234)]
    public void OnlyTheHostsOwnBrowserKeepsItsLocalPort(string address, string host, string header, int expectedPort, bool hasHostCookie = true)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse(address);
        context.Connection.RemotePort = 51234;
        context.Request.Method = HttpMethods.Get;
        context.Request.Host = new HostString(host, 8080);
        if (header.Length > 0)
        {
            context.Request.Headers[header] = "198.51.100.25";
        }

        const string secret = "0123456789abcdef0123456789abcdef";
        if (hasHostCookie)
        {
            context.Request.Headers.Cookie = $"{HostOnly.HostTokenCookieName}={secret}";
        }

        var browser = HostOnly.RelayedBrowser(context, secret);

        Assert.That(browser, Is.EqualTo(new IPEndPoint(IPAddress.Parse(address), expectedPort)));
    }
}

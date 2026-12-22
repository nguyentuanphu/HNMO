using System.Net;
using HNMO.Interfaces;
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

        var secret = new string('c', 64);
        if (hasHostCookie)
        {
            context.Request.Headers.Cookie = $"{HostOnly.HostTokenCookieName}={secret}";
        }

        var browser = HostOnly.RelayedBrowser(context, secret);

        Assert.That(browser, Is.EqualTo(new IPEndPoint(IPAddress.Parse(address), expectedPort)));
    }

    /// <summary>The link of the test tools page marks the browser once; the mark opens nothing of the control page.</summary>
    [TestCase("localhost", "same-site", 0, true)]
    [TestCase("127.0.0.1", null, 0, true)]
    [TestCase("localhost", "cross-site", 0, false)]
    [TestCase("play.example.test", null, 0, false)]
    [TestCase("localhost", null, 2, false)]
    public void TheLinkOfTheTestToolsPageMarksTheHostsBrowserOnce(string host, string? site, int minutesOld, bool marked)
    {
        var secret = new string('d', 64);
        var code = HostPlayerLink.CreateCode(secret, DateTimeOffset.UtcNow.AddMinutes(-minutesOld));

        var cookie = Open(code);
        Assert.That(cookie, marked ? Does.StartWith(HostPlayerLink.CookieName + "=") : Is.Empty);
        Assert.That(cookie, Does.Not.Contain(secret));
        Assert.That(Open(code), Is.Empty, "the same code again");
        Assert.That(Open(HostPlayerLink.CreateCode(new string('e', 64), DateTimeOffset.UtcNow)), Is.Empty, "made with another secret");
        Assert.That(Open(null), Is.Empty);
        if (!marked)
        {
            return;
        }

        var game = Request(host, null);
        game.Request.Headers.Cookie = cookie.Split(';')[0];
        Assert.That(HostOnly.RelayedBrowser(game, secret)!.Port, Is.EqualTo(51234));
        Assert.That(HostOnly.RelayedBrowser(game, new string('e', 64))!.Port, Is.Zero, "after a new start of HNMO");
        Assert.That(HostOnly.HasHostToken(game, secret), Is.False, "the control page stays closed");

        string Open(string? given)
        {
            var context = Request(host, site);
            context.Request.QueryString = new QueryString(given is null ? string.Empty : "?code=" + given);
            var result = HostOnly.OpenGameAsHost(context, secret);
            Assert.That((result as Microsoft.AspNetCore.Http.HttpResults.RedirectHttpResult)?.Url, Is.EqualTo("/index.html"));
            return context.Response.Headers.SetCookie.ToString();
        }
    }

    private static DefaultHttpContext Request(string host, string? site)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Loopback;
        context.Connection.RemotePort = 51234;
        context.Request.Method = HttpMethods.Get;
        context.Request.Host = new HostString(host, 8080);
        if (site is not null)
        {
            context.Request.Headers["Sec-Fetch-Site"] = site;
        }

        return context;
    }
}

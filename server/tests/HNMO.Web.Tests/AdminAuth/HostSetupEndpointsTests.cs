// <copyright file="HostSetupEndpointsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.AdminAuth;

using System.Net;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.Auth;
using Microsoft.AspNetCore.Http;

/// <summary>
/// Tests who may call the host setup endpoints: only the launcher on this computer.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class HostSetupEndpointsTests
{
    private string? _previousToken;

    /// <summary>
    /// Remembers the secret of the machine running the tests.
    /// </summary>
    [SetUp]
    public void SetUp()
    {
        this._previousToken = Environment.GetEnvironmentVariable(HostSetupEndpoints.TokenVariableName);
        Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, null);
    }

    /// <summary>
    /// Puts the secret back.
    /// </summary>
    [TearDown]
    public void TearDown() => Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, this._previousToken);

    /// <summary>
    /// Tests that a program on this computer may create the first account.
    /// </summary>
    [Test]
    public void AllowsAProgramOnThisComputer()
    {
        Assert.That(HostSetupEndpoints.IsAllowedCaller(Request(), tokenRequired: false), Is.True);
        Assert.That(HostSetupEndpoints.IsAllowedCaller(Request(host: "127.0.0.1:8095"), tokenRequired: false), Is.True);
    }

    /// <summary>
    /// Tests that other computers, forwarded requests, the website's path and browsers are refused.
    /// </summary>
    /// <param name="what">What differs from a launcher call.</param>
    [TestCase("remote")]
    [TestCase("host")]
    [TestCase("forwarded")]
    [TestCase("forwarded-host")]
    [TestCase("website")]
    [TestCase("origin")]
    [TestCase("fetch-site")]
    public void RefusesEverybodyElse(string what)
    {
        var context = what switch
        {
            "remote" => Request(remote: "192.168.1.20"),
            "host" => Request(host: "play.example.com"),
            "forwarded" => Request(headers: ("X-Forwarded-For", "203.0.113.5")),
            "forwarded-host" => Request(headers: ("X-Forwarded-Host", "play.example.com")),
            "website" => Request(headers: (WebsitePrefixMiddleware.HeaderName, "/admin-abcdef0123456789")),
            "origin" => Request(headers: ("Origin", "http://evil.example")),
            _ => Request(headers: ("Sec-Fetch-Site", "cross-site")),
        };

        Assert.That(HostSetupEndpoints.IsAllowedCaller(context, tokenRequired: false), Is.False);
    }

    /// <summary>
    /// Tests that the password reset needs the launcher's secret, and that a configured secret must match everywhere.
    /// </summary>
    [Test]
    public void ChecksTheLauncherSecret()
    {
        Assert.That(HostSetupEndpoints.IsAllowedCaller(Request(), tokenRequired: true), Is.False, "No secret configured: no reset.");

        Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, "s3cret");
        Assert.That(HostSetupEndpoints.IsAllowedCaller(Request(), tokenRequired: false), Is.False);
        Assert.That(HostSetupEndpoints.IsAllowedCaller(Request(headers: (HostSetupEndpoints.TokenHeaderName, "wrong")), tokenRequired: true), Is.False);
        Assert.That(HostSetupEndpoints.IsAllowedCaller(Request(headers: (HostSetupEndpoints.TokenHeaderName, "s3cret")), tokenRequired: true), Is.True);
        Assert.That(HostSetupEndpoints.IsAllowedCaller(Request(headers: (HostSetupEndpoints.TokenHeaderName, "s3cret")), tokenRequired: false), Is.True);
    }

    private static DefaultHttpContext Request(string remote = "127.0.0.1", string host = "127.0.0.1:8095", params (string Name, string Value)[] headers)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse(remote);
        context.Request.Host = new HostString(host);
        foreach (var (name, value) in headers)
        {
            context.Request.Headers[name] = value;
        }

        return context;
    }
}

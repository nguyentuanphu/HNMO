// <copyright file="LauncherConsoleControllerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.AdminAuth;

using System.Net;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Auth;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

/// <summary>
/// Tests the admin server-control console frame redirect, including proxy/origin checks and host token delivery (i072).
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class LauncherConsoleControllerTests
{
    private string? _previousToken;
    private string? _previousWebPort;

    /// <summary>
    /// Captures existing host environment settings before each test.
    /// </summary>
    [SetUp]
    public void SetUp()
    {
        this._previousToken = Environment.GetEnvironmentVariable(HostSetupEndpoints.TokenVariableName);
        this._previousWebPort = Environment.GetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName);
        Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, "8081");
    }

    /// <summary>
    /// Restores host environment settings after each test.
    /// </summary>
    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, this._previousToken);
        Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, this._previousWebPort);
    }

    /// <summary>
    /// Ensures a genuine local admin iframe redirect passes the host secret in the URL fragment (never in query).
    /// </summary>
    [Test]
    public void OpenRedirectsLocalAdminIframeWithHostFragment()
    {
        const string secret = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
        Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, secret);

        var controller = CreateController(IPAddress.Loopback, "127.0.0.1:8095", "iframe");
        var result = controller.Open();

        Assert.That(result, Is.TypeOf<RedirectResult>());
        var redirect = (RedirectResult)result;
        Assert.That(redirect.Url, Does.StartWith("http://127.0.0.1:8081/control/console?lang="));
        Assert.That(redirect.Url, Does.EndWith($"#host={secret}"));
    }

    /// <summary>
    /// Ensures proxied or non-iframe callers never receive the console redirect or host secret.
    /// </summary>
    [Test]
    public void OpenRefusesProxiedOrNonIframeRequests()
    {
        Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef");

        var nonIframe = CreateController(IPAddress.Loopback, "127.0.0.1:8095", "document").Open();
        Assert.That((nonIframe as StatusCodeResult)?.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));

        var proxied = CreateController(IPAddress.Loopback, "127.0.0.1:8095", "iframe", ("X-Forwarded-For", "192.0.2.10")).Open();
        Assert.That((proxied as StatusCodeResult)?.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));

        var remote = CreateController(IPAddress.Parse("192.0.2.10"), "127.0.0.1:8095", "iframe").Open();
        Assert.That((remote as StatusCodeResult)?.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));
    }

    private static LauncherConsoleController CreateController(IPAddress remoteIp, string host, string fetchDest, params (string Key, string Value)[] extraHeaders)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = remoteIp;
        context.Request.Scheme = "http";
        context.Request.Host = new HostString(host.Split(':')[0], int.Parse(host.Split(':')[1]));
        context.Request.Headers["Sec-Fetch-Dest"] = fetchDest;
        foreach (var (key, value) in extraHeaders)
        {
            context.Request.Headers[key] = value;
        }

        return new LauncherConsoleController
        {
            ControllerContext = new ControllerContext { HttpContext = context },
        };
    }
}

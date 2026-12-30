// <copyright file="SetupCookiePreflightTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.AdminAuth;

using System.Net;
using HNMO.Web.AdminPanel.API;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="SetupCookiePreflightController"/> (<c>SO-AS-02</c>).
/// </summary>
[TestFixture]
public sealed class SetupCookiePreflightTests
{
    /// <summary>Verifies deterministic preflight reason codes for ok, cookies_blocked, insecure_origin, and offline.</summary>
    [Test]
    public void EvaluateReasonReturnsExpectedCodes()
    {
        Assert.Multiple(() =>
        {
            Assert.That(SetupCookiePreflightController.EvaluateReason(true, true, false), Is.EqualTo("ok"));
            Assert.That(SetupCookiePreflightController.EvaluateReason(false, true, false), Is.EqualTo("cookies_blocked"));
            Assert.That(SetupCookiePreflightController.EvaluateReason(true, false, false), Is.EqualTo("insecure_origin"));
            Assert.That(SetupCookiePreflightController.EvaluateReason(true, true, true), Is.EqualTo("offline"));
        });
    }

    /// <summary>Verifies IssueNonce sets HttpOnly SameSite=Lax cookie and VerifyNonce validates matching vs missing cookie.</summary>
    [Test]
    public void IssueAndVerifyNonceDetectHealthyAndBlockedCookies()
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Scheme = "https";
        httpContext.Connection.RemoteIpAddress = IPAddress.Loopback;

        var controller = new SetupCookiePreflightController
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
        };

        var issueResult = controller.IssueNonce() as OkObjectResult;
        Assert.That(issueResult, Is.Not.Null);
        var setCookie = httpContext.Response.Headers.SetCookie.ToString();
        Assert.That(setCookie, Does.Contain(SetupCookiePreflightController.PreflightCookieName));
        Assert.That(setCookie, Does.Contain("httponly").IgnoreCase);
        Assert.That(setCookie, Does.Contain("samesite=lax").IgnoreCase);

        // Extract nonce from the response value
        var nonceProp = issueResult!.Value!.GetType().GetProperty("nonce");
        var nonce = nonceProp!.GetValue(issueResult.Value) as string;
        Assert.That(nonce, Is.Not.Null.And.Not.Empty);

        // Without cookie -> cookies_blocked
        var blockedContext = new DefaultHttpContext();
        blockedContext.Request.Scheme = "https";
        blockedContext.Connection.RemoteIpAddress = IPAddress.Loopback;
        var blockedController = new SetupCookiePreflightController
        {
            ControllerContext = new ControllerContext { HttpContext = blockedContext },
        };
        var blockedResult = blockedController.VerifyNonce(nonce) as OkObjectResult;
        Assert.That(blockedResult, Is.Not.Null);
        Assert.That(blockedResult!.Value!.GetType().GetProperty("cookiesOk")!.GetValue(blockedResult.Value), Is.False);
        Assert.That(blockedResult.Value.GetType().GetProperty("reasonCode")!.GetValue(blockedResult.Value), Is.EqualTo("cookies_blocked"));

        // With matching cookie -> ok
        var okContext = new DefaultHttpContext();
        okContext.Request.Scheme = "https";
        okContext.Connection.RemoteIpAddress = IPAddress.Loopback;
        okContext.Request.Headers.Cookie = $"{SetupCookiePreflightController.PreflightCookieName}={nonce}";
        var okController = new SetupCookiePreflightController
        {
            ControllerContext = new ControllerContext { HttpContext = okContext },
        };
        var okResult = okController.VerifyNonce(nonce) as OkObjectResult;
        Assert.That(okResult, Is.Not.Null);
        Assert.That(okResult!.Value!.GetType().GetProperty("cookiesOk")!.GetValue(okResult.Value), Is.True);
        Assert.That(okResult.Value.GetType().GetProperty("reasonCode")!.GetValue(okResult.Value), Is.EqualTo("ok"));
    }
}

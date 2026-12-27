// <copyright file="WebAdminPanelTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Security.Claims;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;

/// <summary>Tests for <c>HNMO.Core.Web.AdminPanel</c>.</summary>
[TestFixture]
internal sealed class WebAdminPanelTests
{
    /// <summary>ReturnUrlValidator accepts safe local paths and rejects open redirects.</summary>
    [Test]
    public void ReturnUrlValidatorRejectsOpenRedirects()
    {
        Assert.That(ReturnUrlValidator.NormalizeLocalUrl("/accounts?p=1"), Is.EqualTo("/accounts?p=1"));
        Assert.That(ReturnUrlValidator.NormalizeLocalUrl("//evil.example"), Is.EqualTo("/"));
        Assert.That(ReturnUrlValidator.NormalizeLocalUrl("/\\evil.example"), Is.EqualTo("/"));
        Assert.That(ReturnUrlValidator.NormalizeLocalUrl("https://evil.example"), Is.EqualTo("/"));
        Assert.That(ReturnUrlValidator.NormalizeLocalUrl(null), Is.EqualTo("/"));
    }

    /// <summary>SignInTicketService redeems tickets once and rejects replay.</summary>
    [Test]
    public void SignInTicketServiceRedeemsOnce()
    {
        var tickets = new SignInTicketService();
        var token = tickets.Issue([new Claim(ClaimTypes.Name, "admin")], isPersistent: true);

        Assert.That(tickets.TryRedeem(token, out var redeemed), Is.True);
        Assert.That(redeemed?.IsPersistent, Is.True);
        Assert.That(tickets.TryRedeem(token, out _), Is.False);
    }

    /// <summary>AdminOperationExceptionFilter maps operational exceptions to HTTP status codes.</summary>
    [Test]
    public void AdminOperationExceptionFilterMapsStatusCodes()
    {
        var filter = new AdminOperationExceptionFilter();
        var actionContext = new ActionContext(new DefaultHttpContext(), new RouteData(), new ActionDescriptor());

        var exCtx = new ExceptionContext(actionContext, [])
        {
            Exception = new AdminOperationException("denied", AdminOperationErrorKind.Forbidden),
        };
        filter.OnException(exCtx);
        Assert.That(exCtx.ExceptionHandled, Is.True);
        Assert.That((exCtx.Result as ObjectResult)?.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));

        var notFoundCtx = new ExceptionContext(actionContext, [])
        {
            Exception = new AdminResourceNotFoundException("missing", "id"),
        };
        filter.OnException(notFoundCtx);
        Assert.That(notFoundCtx.Result, Is.TypeOf<NotFoundObjectResult>());
    }
}

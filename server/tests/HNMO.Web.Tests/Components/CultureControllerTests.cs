// <copyright file="CultureControllerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Components;

using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Options;
using Moq;

/// <summary>
/// Tests the redirect used by the admin language selector.
/// </summary>
[TestFixture]
public class CultureControllerTests
{
    /// <summary>
    /// A missing or non-local return address is rejected before setting the preference cookie.
    /// </summary>
    /// <param name="redirectUri">The address supplied by the caller.</param>
    [TestCase(null)]
    [TestCase("")]
    [TestCase("https://example.invalid/")]
    public void InvalidReturnAddressIsRejected(string? redirectUri)
    {
        var controller = CreateController();
        var response = controller.Set("vi", redirectUri);

        Assert.That(response, Is.TypeOf<BadRequestResult>());
        Assert.That(controller.Response.Headers.SetCookie, Is.Empty);
    }

    /// <summary>
    /// A valid local return address retains the language selection flow.
    /// </summary>
    [Test]
    public void LocalReturnAddressKeepsTheSelectedCulture()
    {
        var controller = CreateController();
        var response = controller.Set("vi", "/users");

        Assert.That(response, Is.TypeOf<LocalRedirectResult>().With.Property(nameof(LocalRedirectResult.Url)).EqualTo("/users"));
        Assert.That(controller.Response.Headers.SetCookie.ToString(), Does.Contain(".AspNetCore.Culture="));
    }

    /// <summary>
    /// An unsupported or malformed culture is rejected without setting the cookie, instead of failing with an exception.
    /// </summary>
    /// <param name="culture">The culture supplied by the caller.</param>
    [TestCase("xx-YY")]
    [TestCase("!!not a culture!!")]
    [TestCase("")]
    public void UnsupportedCultureIsRejected(string culture)
    {
        var controller = CreateController();
        var response = controller.Set(culture, "/users");

        Assert.That(response, Is.TypeOf<BadRequestResult>());
        Assert.That(controller.Response.Headers.SetCookie, Is.Empty);
    }

    /// <summary>
    /// The cookie of a supported culture is written with the name of the supported culture.
    /// </summary>
    [Test]
    public void SupportedCultureIsStoredWithItsName()
    {
        var controller = CreateController();
        var response = controller.Set("VI", "/users");

        Assert.That(response, Is.TypeOf<LocalRedirectResult>());
        Assert.That(Uri.UnescapeDataString(controller.Response.Headers.SetCookie.ToString()), Does.Contain("c=vi|uic=vi"));
    }

    private static CultureController CreateController()
    {
        var url = new Mock<IUrlHelper>();
        url.Setup(helper => helper.IsLocalUrl("/users")).Returns(true);
        var options = Options.Create(new RequestLocalizationOptions().AddSupportedUICultures("en", "vi"));
        return new CultureController(options)
        {
            Url = url.Object,
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
    }
}

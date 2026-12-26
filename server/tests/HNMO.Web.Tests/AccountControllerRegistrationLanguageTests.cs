// <copyright file="AccountControllerRegistrationLanguageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Tests.Mcp;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;

/// <summary>
/// Verifies that website registration via <see cref="AccountController"/> stores the visitor's
/// UI language on the newly created account.
/// </summary>
[TestFixture]
public class AccountControllerRegistrationLanguageTests
{
    private readonly GameConfiguration _configuration = new();

    private (AccountController Controller, AccountWriteOperations Operations, InMemoryPersistenceContextProvider Shared) CreateSut()
    {
        var shared = new InMemoryPersistenceContextProvider();
        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(this._configuration);
        var ops = new AccountWriteOperations(shared, source.Object, Mock.Of<ILoginServer>(), AdminOperationTestServices.CreateExecutor("api"));
        var controller = new AccountController(ops)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
        return (controller, ops, shared);
    }

    /// <summary>
    /// Verifies that valid language tags (<c>vi</c>, <c>vi-VN</c>) persist as normalized ISO codes while
    /// missing or unrecognized languages fall back cleanly to <c>en</c>.
    /// </summary>
    /// <param name="inputLanguage">The language sent during registration.</param>
    /// <param name="expectedIso">The persisted ISO code.</param>
    [TestCase("vi", "vi")]
    [TestCase("vi-VN", "vi")]
    [TestCase("en-US", "en")]
    [TestCase(null, "en")]
    [TestCase("zz-invalid", "en")]
    public async Task RegisterAsyncPersistsNormalizedLanguageIsoCodeAsync(string? inputLanguage, string expectedIso)
    {
        var (controller, _, shared) = this.CreateSut();
        var login = $"lang{(inputLanguage ?? "none").Replace("-", string.Empty, StringComparison.Ordinal)}";
        if (login.Length > 10)
        {
            login = login[..10];
        }

        var response = await controller.RegisterAsync(
            new AccountRegistration
            {
                LoginName = login,
                Password = "secret1",
                LanguageIsoCode = inputLanguage,
            },
            CancellationToken.None).ConfigureAwait(false);

        Assert.That(response, Is.TypeOf<ObjectResult>());
        Assert.That(((ObjectResult)response).StatusCode, Is.EqualTo(StatusCodes.Status201Created));

        using var context = shared.CreateNewPlayerContext(this._configuration);
        var created = await context.GetAccountByLoginNameAsync(login).ConfigureAwait(false);
        Assert.That(created, Is.Not.Null);
        Assert.That(created!.LanguageIsoCode, Is.EqualTo(expectedIso));
    }

    /// <summary>
    /// Keeps the single <see cref="AccountWriteOperations.CreateAsync"/> overload contract expected by admin tooling.
    /// </summary>
    [Test]
    public void AccountWriteOperationsKeepsSingleCreateAsyncOverload()
    {
        var overloads = typeof(AccountWriteOperations).GetMethods()
            .Where(m => m.Name == nameof(AccountWriteOperations.CreateAsync))
            .ToList();
        Assert.That(overloads, Has.Count.EqualTo(1));
    }
}

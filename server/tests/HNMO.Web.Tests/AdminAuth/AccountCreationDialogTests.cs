// <copyright file="AccountCreationDialogTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.AdminAuth;

using Bunit;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Services;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Tests the dialog which creates a game account.
/// </summary>
[TestFixture]
public class AccountCreationDialogTests
{
    private const string FakePassword = "fake-pw-1";
    private const string FakeCode = "fake-sc-1";

    /// <summary>
    /// The password and the security code are masked, the login name and the e-mail are not.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task PasswordAndSecurityCodeAreMaskedAsync()
    {
        using var context = new BunitContext();
        var (container, dialog) = await OpenAsync(context).ConfigureAwait(false);

        container.WaitForAssertion(() => Assert.That(container.Find("input#Password").GetAttribute("type"), Is.EqualTo("password")));
        Assert.That(container.Find("input#SecurityCode").GetAttribute("type"), Is.EqualTo("password"));
        Assert.That(container.Find("input#LoginName").GetAttribute("type"), Is.EqualTo("text"));
        Assert.That(container.Find("input#EMail").GetAttribute("type"), Is.EqualTo("text"));

        await Close(container, dialog).ConfigureAwait(false);
    }

    /// <summary>
    /// A masked field is still validated, and the messages never show what was typed.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task MaskedFieldsAreStillValidatedWithoutShowingTheirValuesAsync()
    {
        using var context = new BunitContext();
        var (container, dialog) = await OpenAsync(context).ConfigureAwait(false);

        container.WaitForAssertion(() => Assert.That(container.Find("input#Password").GetAttribute("type"), Is.EqualTo("password")));
        container.Find("input#LoginName").Change("player1");
        container.Find("input#Password").Change("ab");
        container.Find("input#SecurityCode").Change(FakeCode);
        container.Find("form").Submit();

        container.WaitForAssertion(() => Assert.That(container.FindAll(".validation-message"), Is.Not.Empty, "a password of 2 characters (minimum 3) must be refused"));
        var messages = string.Join(" | ", container.FindAll(".validation-message").Select(m => m.TextContent));
        Assert.That(messages, Does.Not.Contain(FakeCode));
        Assert.That(messages, Does.Not.Contain("ab,"));
        Assert.That(dialog.IsCompleted, Is.False, "the dialog must stay open while the password is invalid");

        // A valid password but a login name of 1 character (minimum 3): still refused, so the dialog stays open and nothing is saved.
        container.Find("input#LoginName").Change("p");
        container.Find("input#Password").Change(FakePassword);
        container.Find("form").Submit();
        Assert.That(dialog.IsCompleted, Is.False, "the dialog must stay open while the login name is invalid");
        Assert.That(string.Join(" | ", container.FindAll(".validation-message").Select(m => m.TextContent)), Does.Not.Contain(FakePassword));

        await Close(container, dialog).ConfigureAwait(false);
    }

    private static async Task<(IRenderedComponent<ModalContainer> Container, Task Dialog)> OpenAsync(BunitContext context)
    {
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        var modals = new ModalService();
        context.Services.AddSingleton(modals);
        context.Services.AddSingleton<IChangeNotificationService, ChangeNotificationService>();
        var container = context.Render<ModalContainer>();
        var service = new AccountService(null!, modals, null!, null!);

        Task dialog = null!;
        await container.InvokeAsync(() =>
        {
            dialog = service.CreateNewInModalDialogAsync();
        }).ConfigureAwait(false);
        return (container, dialog);
    }

    private static async Task Close(IRenderedComponent<ModalContainer> container, Task dialog)
    {
        await container.Find(".btn-close").ClickAsync(new()).ConfigureAwait(false);
        await dialog.ConfigureAwait(false);
    }
}

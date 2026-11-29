// <copyright file="AccountSecretFieldsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using Bunit;
using HNMO.DataModel.Entities;
using HNMO.Web.Shared.Components.Form;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;

/// <summary>Checks the account edit form does not show the security code and the vault password as plain text.</summary>
[TestFixture]
public sealed class AccountSecretFieldsTests
{
    /// <summary>The security code is masked in the edit form.</summary>
    [Test]
    public void SecurityCodeIsMasked()
    {
        using var context = new BunitContext();
        context.Services.AddSingleton<IChangeNotificationService, ChangeNotificationService>();
        var account = new Account { SecurityCode = "123456" };
        var component = context.Render<CascadingValue<EditContext>>(parameters => parameters
            .Add(cascade => cascade.Value, new EditContext(account))
            .AddChildContent<TextField>(field => field
                .Add(value => value.Value, account.SecurityCode)
                .Add(value => value.ValueExpression, () => account.SecurityCode)));
        Assert.That(component.Find("input").GetAttribute("type"), Is.EqualTo("password"));
    }

    /// <summary>The vault password is masked in the edit form.</summary>
    [Test]
    public void VaultPasswordIsMasked()
    {
        using var context = new BunitContext();
        context.Services.AddSingleton<IChangeNotificationService, ChangeNotificationService>();
        var account = new Account { VaultPassword = "secret-vault" };
        var component = context.Render<CascadingValue<EditContext>>(parameters => parameters
            .Add(cascade => cascade.Value, new EditContext(account))
            .AddChildContent<TextField>(field => field
                .Add(value => value.Value, account.VaultPassword)
                .Add(value => value.ValueExpression, () => account.VaultPassword)));
        Assert.That(component.Find("input").GetAttribute("type"), Is.EqualTo("password"));
    }
}

// <copyright file="AccountPasswordRuleTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Reflection;
using Bunit;
using HNMO.Web.Shared.Components.Form;
using HNMO.Web.Shared.Properties;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;

/// <summary>Verifies that admin panel new-account and change-password fields enforce unaccented ASCII passwords.</summary>
[TestFixture]
public class AccountPasswordRuleTests
{
    /// <summary>Creating an account in the admin panel rejects an accented password with the shared rule message.</summary>
    [Test]
    public void AccountCreationRejectsAccentedPassword()
    {
        var paramType = typeof(AccountService).GetNestedType("AccountCreationParameters", BindingFlags.NonPublic)!;
        var instance = Activator.CreateInstance(paramType)!;
        paramType.GetProperty("LoginName")!.SetValue(instance, "player01");
        paramType.GetProperty("Password")!.SetValue(instance, "mật khẩu1");
        paramType.GetProperty("SecurityCode")!.SetValue(instance, "123456");

        var results = new List<ValidationResult>();
        var valid = Validator.TryValidateObject(instance, new ValidationContext(instance), results, validateAllProperties: true);

        Assert.That(valid, Is.False);
        Assert.That(results.Select(r => r.ErrorMessage), Does.Contain(Resources.AccountCreationParameters_Password_Invalid));
    }

    /// <summary>Changing an existing account's password in the admin panel rejects accented characters and preserves the existing hash.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ChangePasswordRejectsAccentedPasswordAndKeepsExistingHashAsync()
    {
        using var ui = new BunitContext();
        ui.Services.AddSingleton<IChangeNotificationService, ChangeNotificationService>();
        var model = new PasswordHolder { PasswordHash = "existing-hash" };
        var editContext = new EditContext(model);

        var cut = ui.Render<PasswordHashField>(p => p
            .AddCascadingValue(editContext)
            .Add(c => c.Value, model.PasswordHash)
            .Add(c => c.ValueChanged, EventCallback.Factory.Create<string>(this, v => model.PasswordHash = v))
            .Add(c => c.ValueExpression, () => model.PasswordHash));

        await cut.Find("button").ClickAsync(new MouseEventArgs());
        await cut.FindAll("input[type='password']")[0].ChangeAsync(new ChangeEventArgs { Value = "mật khẩu1" });
        await cut.FindAll("input[type='password']")[1].ChangeAsync(new ChangeEventArgs { Value = "mật khẩu1" });
        await cut.Find("button.btn-outline-primary").ClickAsync(new MouseEventArgs());

        Assert.That(cut.Find(".text-danger").TextContent, Is.EqualTo(Resources.AccountCreationParameters_Password_Invalid));
        Assert.That(model.PasswordHash, Is.EqualTo("existing-hash"));
    }

    private sealed class PasswordHolder
    {
        public string PasswordHash { get; set; } = string.Empty;
    }
}

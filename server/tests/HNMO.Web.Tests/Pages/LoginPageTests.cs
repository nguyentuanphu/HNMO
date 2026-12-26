// <copyright file="LoginPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Bunit;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components.Layout;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// Regression tests for <see cref="Login"/> and <see cref="LoginLayout"/> language switcher placement
/// and 2FA step preservation.
/// </summary>
[TestFixture]
public sealed class LoginPageTests
{
    [Test]
    public void LoginPage_WithLoginLayout_RendersExactlyOneLanguageSwitch()
    {
        using var ctx = CreateLoginContext();
        var layout = ctx.Render<LoginLayout>(p => p
            .Add<Login>(l => l.Body));

        Assert.That(layout.FindAll("#language-switch"), Has.Count.EqualTo(1));
        Assert.That(layout.FindAll("#language-en"), Has.Count.EqualTo(1));
        Assert.That(layout.FindAll("#language-vi"), Has.Count.EqualTo(1));
    }

    [Test]
    public void LoginPage_TwoFactorStep_DoesNotRenderReloadingLanguageSwitch()
    {
        using var ctx = CreateLoginContext();
        var cut = ctx.Render<Login>();

        var stepField = typeof(Login).GetField("_step", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var twoFactorValue = Enum.Parse(stepField.FieldType, "TwoFactor");
        cut.InvokeAsync(() =>
        {
            stepField.SetValue(cut.Instance, twoFactorValue);
            cut.Render();
        }).GetAwaiter().GetResult();

        Assert.That(cut.FindAll("#login-code"), Has.Count.EqualTo(1));
        Assert.That(cut.FindAll("#language-switch"), Is.Empty, "2FA step must not expose a full-page-reloading language switch that would reset back to Password.");
    }

    private static BunitContext CreateLoginContext()
    {
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;

        var httpContext = new DefaultHttpContext();
        ctx.Services.AddSingleton<IHttpContextAccessor>(new HttpContextAccessor { HttpContext = httpContext });
        ctx.Services.AddSingleton<ToastService>();
        ctx.Services.AddSingleton<Microsoft.Extensions.Logging.ILogger<Login>>(NullLogger<Login>.Instance);
        ctx.Services.AddSingleton(new AdminAuthenticationStateProvider(NullLoggerFactory.Instance, null!));
        ctx.Services.AddSingleton((AdminLoginService)RuntimeHelpers.GetUninitializedObject(typeof(AdminLoginService)));
        var bootstrap = (BootstrapAdminUserProvider)RuntimeHelpers.GetUninitializedObject(typeof(BootstrapAdminUserProvider));
        ctx.Services.AddSingleton(new AdminUserAvailabilityService(new EmptyAdminUserRepository(), bootstrap));

        return ctx;
    }

    private sealed class EmptyAdminUserRepository : IAdminUserRepository
    {
        public ValueTask<bool> EnsureStorageAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(true);
        public ValueTask<int> GetCountAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(1);
        public ValueTask<IList<AdminUser>> GetAllAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult<IList<AdminUser>>([]);
        public ValueTask<AdminUser?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) => ValueTask.FromResult<AdminUser?>(null);
        public ValueTask<AdminUser?> GetByNormalizedLoginNameAsync(string normalizedLoginName, CancellationToken cancellationToken = default) => ValueTask.FromResult<AdminUser?>(null);
        public ValueTask AddAsync(AdminUser user, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask UpdateAsync(AdminUser user, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask<bool> TryAdvanceTotpStepAsync(Guid userId, long step, CancellationToken cancellationToken = default) => ValueTask.FromResult(true);
        public ValueTask DeleteAsync(AdminUser user, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }
}

// <copyright file="PasswordLoginTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.MacOs.Tests;

using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using HNMO.ClientLauncher.Core;
using HNMO.ClientLauncher.MacOs;
using NUnit.Framework;

/// <summary>
/// Unit and XAML contract tests for the macOS launcher <c>i501</c> password sign-in flow.
/// </summary>
[TestFixture]
public sealed class PasswordLoginTests
{
    [Test]
    public void MapPasswordLoginFailure_CoversStatusCodesAndBridgeMessages()
    {
        Assert.Multiple(() =>
        {
            Assert.That(
                PasswordLoginHelper.MapPasswordLoginFailure(HttpStatusCode.TooManyRequests, null, LauncherLanguage.English),
                Is.EqualTo(LauncherLocalization.Get("PasswordLoginTooManyTries", LauncherLanguage.English)));
            Assert.That(
                PasswordLoginHelper.MapPasswordLoginFailure(HttpStatusCode.Unauthorized, null, LauncherLanguage.Vietnamese),
                Is.EqualTo(LauncherLocalization.Get("PasswordLoginWrongCredentials", LauncherLanguage.Vietnamese)));
            Assert.That(
                PasswordLoginHelper.MapPasswordLoginFailure(HttpStatusCode.BadRequest, null, LauncherLanguage.English),
                Is.EqualTo(LauncherLocalization.Get("PasswordLoginInvalidFields", LauncherLanguage.English)));
            Assert.That(
                PasswordLoginHelper.MapPasswordLoginFailure(
                    HttpStatusCode.Forbidden,
                    "{\"messageEn\":\"Account banned\",\"messageVi\":\"Tài khoản bị khóa\"}",
                    LauncherLanguage.Vietnamese),
                Is.EqualTo("Tài khoản bị khóa"));
            Assert.That(
                PasswordLoginHelper.MapPasswordLoginFailure(
                    HttpStatusCode.Conflict,
                    "{\"messageEn\":\"Already online\"}",
                    LauncherLanguage.Vietnamese),
                Is.EqualTo("Already online"));
            Assert.That(
                PasswordLoginHelper.MapPasswordLoginFailure(HttpStatusCode.InternalServerError, "oops", LauncherLanguage.English),
                Is.EqualTo(LauncherLocalization.Get("PasswordLoginWebsiteUnavailable", LauncherLanguage.English)));
        });
    }

    [Test]
    public async Task RequestDesktopTicketWithPasswordAsync_PostsExpectedPayloadAndParsesTicket()
    {
        Uri? capturedUri = null;
        string? capturedBody = null;
        using var handler = new StubHandler(async req =>
        {
            capturedUri = req.RequestUri;
            capturedBody = req.Content is null ? null : await req.Content.ReadAsStringAsync().ConfigureAwait(false);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"ticket\":\"t-123\",\"loginName\":\"hero01\"}", Encoding.UTF8, "application/json"),
            };
        });
        using var http = new HttpClient(handler);

        var (ok, loginName, ticket, error) = await PasswordLoginHelper.RequestDesktopTicketWithPasswordAsync(
            http,
            new Uri("http://127.0.0.1:8080/"),
            "hero01",
            "secret123",
            "srv-1",
            "s6",
            LauncherLanguage.English,
            CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.True);
            Assert.That(loginName, Is.EqualTo("hero01"));
            Assert.That(ticket, Is.EqualTo("t-123"));
            Assert.That(error, Is.Null);
            Assert.That(capturedUri?.ToString(), Is.EqualTo("http://127.0.0.1:8080/portal/desktop-ticket"));
            Assert.That(capturedBody, Is.Not.Null);
        });

        using var doc = JsonDocument.Parse(capturedBody!);
        Assert.Multiple(() =>
        {
            Assert.That(doc.RootElement.GetProperty("loginName").GetString(), Is.EqualTo("hero01"));
            Assert.That(doc.RootElement.GetProperty("password").GetString(), Is.EqualTo("secret123"));
            Assert.That(doc.RootElement.GetProperty("serverId").GetString(), Is.EqualTo("srv-1"));
            Assert.That(doc.RootElement.GetProperty("season").GetString(), Is.EqualTo("s6"));
        });
    }

    [Test]
    public void MainWindowXaml_DeclaresEqualSizedPasswordFieldsAndCollapsiblePanel()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "server", "src", "ClientLauncher.MacOs")))
        {
            dir = dir.Parent;
        }

        Assert.That(dir, Is.Not.Null, "Could not locate repo root.");
        var axamlPath = Path.Combine(dir!.FullName, "server", "src", "ClientLauncher.MacOs", "MainWindow.axaml");
        var doc = XDocument.Load(axamlPath);
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";

        XElement? FindByName(string name)
        {
            foreach (var el in doc.Descendants())
            {
                if (el.Attribute(x + "Name")?.Value == name)
                {
                    return el;
                }
            }

            return null;
        }

        var toggle = FindByName("UsePasswordToggleButton");
        var panel = FindByName("PasswordLoginPanel");
        var userBox = FindByName("PasswordUsernameBox");
        var passBox = FindByName("PasswordSecretBox");
        var remember = FindByName("PasswordRememberCheckBox");
        var showBtn = FindByName("ShowPasswordButton");
        var submitBtn = FindByName("PasswordSignInPlayButton");

        Assert.Multiple(() =>
        {
            Assert.That(toggle, Is.Not.Null);
            Assert.That(panel, Is.Not.Null);
            Assert.That(panel!.Attribute("IsVisible")?.Value, Is.EqualTo("False"));
            Assert.That(userBox, Is.Not.Null);
            Assert.That(passBox, Is.Not.Null);
            Assert.That(userBox!.Attribute("Height")?.Value, Is.EqualTo("34"));
            Assert.That(passBox!.Attribute("Height")?.Value, Is.EqualTo(userBox.Attribute("Height")?.Value));
            Assert.That(userBox.Attribute("HorizontalAlignment")?.Value, Is.EqualTo("Stretch"));
            Assert.That(passBox.Attribute("HorizontalAlignment")?.Value, Is.EqualTo("Stretch"));
            Assert.That(passBox.Attribute("PasswordChar")?.Value, Is.EqualTo("•"));
            Assert.That(remember, Is.Not.Null);
            Assert.That(showBtn, Is.Not.Null);
            Assert.That(submitBtn, Is.Not.Null);
        });
    }

    private sealed class StubHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            responder(request);
    }
}

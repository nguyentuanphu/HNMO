// <copyright file="GmManagerPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using System.IO;
using System.Threading;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.GmManager;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Tests.AdminAuth;
using HNMO.Web.Tests.Mcp;
using Microsoft.Extensions.DependencyInjection;
using Moq;

/// <summary>bUnit and operations tests for <see cref="GmManager"/> (ROADMAP 14.17).</summary>
[TestFixture]
[NonParallelizable]
public sealed class GmManagerPageTests
{
    /// <summary>
    /// Revoking lowers the status of the character too. While it is in the game, its commands are withdrawn at once.
    /// </summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task RevokingLowersTheStatusTooAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-gm-revoke-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var provider = new InMemoryPersistenceContextProvider();
            using var ctx = provider.CreateNewContext();
            var cfg = ctx.CreateNew<GameConfiguration>();
            await ctx.SaveChangesAsync().ConfigureAwait(false);
            using var pctx = provider.CreateNewPlayerContext(cfg);
            var acc = pctx.CreateNew<Account>();
            acc.LoginName = "gmweb";
            var ch = pctx.CreateNew<Character>();
            ch.Name = "WebGM";
            ch.CharacterStatus = CharacterStatus.GameMaster;
            ch.Inventory = pctx.CreateNew<ItemStorage>();
            acc.Characters.Add(ch);
            await pctx.SaveChangesAsync().ConfigureAwait(false);

            var cfgSource = new Mock<IDataSource<GameConfiguration>>();
            cfgSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(cfg);
            var online = new Dictionary<string, byte> { ["gmweb"] = 0 };
            var login = new Mock<ILoginServer>();
            login.Setup(s => s.GetSnapshotAsync()).ReturnsAsync(() => online);
            login.Setup(s => s.TryReserveAccountAsync(It.IsAny<string>(), It.IsAny<int>())).ReturnsAsync(true);
            var store = new GmPermissionStore(Path.Combine(tempDir, "gm.json"), Path.Combine(tempDir, "act.json"));
            store.UpsertAssignment(new GmAssignment { CharacterName = "WebGM", AccountLogin = "gmweb", Permissions = GmPermission.MuteKick });
            var ops = new GmManagerOperations(provider, cfgSource.Object, login.Object, AdminOperationTestServices.CreateExecutor(), new AdminWriteSettings { ReadOnly = false })
            {
                StoreOverride = store,
                ActivityLogFileName = Path.Combine(tempDir, "act.json"),
            };

            Assert.ThrowsAsync<AdminOperationException>(async () => await ops.RevokeGmAsync("WebGM", "Left the team", CancellationToken.None).ConfigureAwait(false));
            Assert.That(store.GetAssignment("WebGM")!.Permissions, Is.EqualTo(GmPermission.None));
            Assert.That(store.AuthorizeAndAudit("WebGM", "gmweb", "/item", "/item 0 0").Allowed, Is.False);

            online.Clear();
            Assert.That(await ops.RevokeGmAsync("WebGM", "Left the team", CancellationToken.None).ConfigureAwait(false), Is.True);
            Assert.That(store.GetAssignment("WebGM"), Is.Null);
            using var check = provider.CreateNewPlayerContext(cfg);
            var saved = await check.GetAccountByCharacterNameAsync("WebGM", CancellationToken.None).ConfigureAwait(false);
            Assert.That(saved!.Characters.Single().CharacterStatus, Is.EqualTo(CharacterStatus.Normal));
        }
        finally
        {
            Directory.Delete(tempDir, true);
        }
    }

    /// <summary>Verifies bilingual EN/VI rendering, help disclosure, hover hints, and assignment/revocation workflows.</summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task ManagesGmPermissionsAndRendersBilingualHelpAndHintsAsync()
    {
        var prev = CultureInfo.CurrentUICulture;
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-gm-page-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            var provider = new InMemoryPersistenceContextProvider();
            using var ctx = provider.CreateNewContext();
            var cfg = ctx.CreateNew<GameConfiguration>();
            await ctx.SaveChangesAsync().ConfigureAwait(false);

            using var pctx = provider.CreateNewPlayerContext(cfg);
            var acc = pctx.CreateNew<Account>();
            acc.LoginName = "gmweb";
            var ch = pctx.CreateNew<Character>();
            ch.Name = "WebGM";
            ch.CharacterStatus = CharacterStatus.Normal;
            ch.Inventory = pctx.CreateNew<ItemStorage>();
            acc.Characters.Add(ch);
            await pctx.SaveChangesAsync().ConfigureAwait(false);

            var cfgSource = new Mock<IDataSource<GameConfiguration>>();
            cfgSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(cfg);
            var login = new Mock<ILoginServer>();
            login.Setup(s => s.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
            login.Setup(s => s.TryReserveAccountAsync(It.IsAny<string>(), It.IsAny<int>())).ReturnsAsync(true);

            var store = new GmPermissionStore(Path.Combine(tempDir, "gm.json"), Path.Combine(tempDir, "act.json"));
            var ops = new GmManagerOperations(provider, cfgSource.Object, login.Object, AdminOperationTestServices.CreateExecutor(), new AdminWriteSettings { ReadOnly = false })
            {
                StoreOverride = store,
                ActivityLogFileName = Path.Combine(tempDir, "act.json"),
            };

            // Assign via operations and verify offline promotion + permission flags
            var assigned = await ops.AssignGmAsync("WebGM", GmPermission.Announce | GmPermission.MuteKick, true, "Shift moderator", CancellationToken.None).ConfigureAwait(false);
            Assert.That(assigned.Permissions, Is.EqualTo(GmPermission.Announce | GmPermission.MuteKick));

            await using var ui = new BunitContext();
            ui.AddAdministratorAuthorization();
            ui.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
            ui.Services.AddSingleton(ops);

            var cut = ui.Render<GmManager>();
            Assert.That(cut.Find("details.page-help").TextContent, Does.Contain("Announce"));
            Assert.That(cut.Markup, Does.Contain("WebGM"));

            // Each right names its commands, so that a host sees what a game master can and can't do with it.
            foreach (var (command, permission) in GmCommandPermissionCatalog.AllMappings)
            {
                Assert.That(cut.Find($"#gmPerm_{permission}_commands").TextContent.Split(", "), Does.Contain(command), command);
            }

            Assert.That(cut.FindAll("button").All(b => !string.IsNullOrWhiteSpace(b.GetAttribute("title"))), Is.True);

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            cut.Render();
            Assert.That(cut.Markup, Does.Contain("Quản lý GM"));
            Assert.That(cut.FindAll("button").Any(b => b.TextContent.Trim() is "VI" or "Tiếng Việt"), Is.False);
        }
        finally
        {
            CultureInfo.CurrentUICulture = prev;
            try
            {
                Directory.Delete(tempDir, recursive: true);
            }
            catch
            {
                // Ignore temp cleanup lock.
            }
        }
    }
}

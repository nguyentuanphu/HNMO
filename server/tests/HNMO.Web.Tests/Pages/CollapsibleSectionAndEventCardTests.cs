// <copyright file="CollapsibleSectionAndEventCardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.GmManager;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.Components.EasyForm;
using HNMO.Web.AdminPanel.Components.ItemDrops;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.Mcp;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;

/// <summary>
/// Verifies EventCard and CollapsibleSection folding behavior: visible summary when folded,
/// GM edit auto-expand, fragment-link auto-expand, keyboard-focusable header button, and localStorage persistence.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class CollapsibleSectionAndEventCardTests
{
    private BunitContext _context = null!;
    private CultureInfo _previousCulture = null!;

    [SetUp]
    public void SetUp()
    {
        this._previousCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        this._context = new BunitContext();
        this._context.JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [TearDown]
    public void TearDown()
    {
        this._context.Dispose();
        CultureInfo.CurrentUICulture = this._previousCulture;
    }

    [Test]
    public void FoldedEventCard_KeepsSummarySentenceVisible()
    {
        var cut = this._context.Render<EventCard>(p => p
            .Add(x => x.Id, "test-card")
            .Add(x => x.Title, "Test Card")
            .Add(x => x.Summary, "Players get 100 Zen.")
            .Add(x => x.InitiallyExpanded, false)
            .AddChildContent("<div id=\"inner-fields\">Inner Settings</div>"));

        Assert.That(cut.Find("summary .event-card__summary").TextContent, Does.Contain("Players get 100 Zen."));
        Assert.That(cut.Find(".card-body").GetAttribute("hidden"), Is.EqualTo("until-found"));
    }

    [Test]
    public void EventCard_MatchingUrlFragment_OpensClosedCard()
    {
        var nav = this._context.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("http://localhost/resets-relife#resets-delegated");
        this._context.JSInterop.Setup<string?>("localStorage.getItem", "hnmo:fold:resets-relife:resets-delegated").SetResult("closed");

        var cut = this._context.Render<EventCard>(p => p
            .Add(x => x.Id, "resets-delegated")
            .Add(x => x.Title, "Delegated Reset")
            .Add(x => x.InitiallyExpanded, false)
            .AddChildContent("<div id=\"delegated-body\">Delegated Body</div>"));

        Assert.That(cut.FindAll("#delegated-body"), Has.Count.EqualTo(1));
        Assert.That(cut.Find(".event-card__fold").GetAttribute("aria-expanded"), Is.EqualTo("true"));
    }

    [Test]
    public void CollapsibleSection_HeaderIsButton_And_PersistsFoldAcrossReopen()
    {
        var cut1 = this._context.Render<CollapsibleSection>(p => p
            .Add(x => x.Title, "Monsters")
            .Add(x => x.StorageKey, "monsters")
            .Add(x => x.InitiallyExpanded, true)
            .AddChildContent("<div id=\"sec-body\">Body</div>"));

        var btn = cut1.Find(".collapsible-section__header");
        Assert.That(btn.GetAttribute("aria-expanded"), Is.EqualTo("true"));

        btn.Click();
        Assert.That(cut1.Find("#sec-body").ParentElement?.GetAttribute("hidden"), Is.EqualTo("until-found"));
        var setInvocation = this._context.JSInterop.Invocations["localStorage.setItem"].Last();
        var savedKey = (string)setInvocation.Arguments[0]!;
        var savedVal = (string)setInvocation.Arguments[1]!;
        Assert.That(savedVal, Is.EqualTo("closed"));

        // Re-open the page fresh with saved state in localStorage.
        this._context.JSInterop.Setup<string?>("localStorage.getItem", savedKey).SetResult(savedVal);
        var cut2 = this._context.Render<CollapsibleSection>(p => p
            .Add(x => x.Title, "Monsters")
            .Add(x => x.StorageKey, "monsters")
            .Add(x => x.InitiallyExpanded, true)
            .AddChildContent("<div id=\"sec-body\">Body</div>"));

        cut2.WaitForAssertion(() => Assert.That(cut2.Find("#sec-body").ParentElement?.GetAttribute("hidden"), Is.EqualTo("until-found")), TimeSpan.FromSeconds(5));
        Assert.That(cut2.Find(".collapsible-section__header").GetAttribute("aria-expanded"), Is.EqualTo("false"));
    }

    [Test]
    public void CollapsibleSection_TypingIntoField_FoldAndReopen_PreservesValue()
    {
        var typedValue = string.Empty;
        var cut = this._context.Render<CollapsibleSection>(p => p
            .Add(x => x.Title, "AutoPlay")
            .Add(x => x.StorageKey, "autoplay")
            .Add(x => x.InitiallyExpanded, true)
            .AddChildContent(builder =>
            {
                builder.OpenElement(0, "input");
                builder.AddAttribute(1, "id", "typed-field");
                builder.AddAttribute(2, "type", "text");
                builder.AddAttribute(3, "value", typedValue);
                builder.AddAttribute(4, "oninput", EventCallback.Factory.Create<ChangeEventArgs>(this, e => typedValue = e.Value?.ToString() ?? string.Empty));
                builder.CloseElement();
            }));

        cut.Find("#typed-field").Input("12345");
        Assert.That(typedValue, Is.EqualTo("12345"));

        var btn = cut.Find(".collapsible-section__header");
        btn.Click(); // fold
        Assert.That(cut.Find("#typed-field").ParentElement?.GetAttribute("hidden"), Is.EqualTo("until-found"));

        btn.Click(); // reopen
        Assert.That(cut.Find("#typed-field").ParentElement?.HasAttribute("hidden"), Is.False);
        Assert.That(cut.Find("#typed-field").GetAttribute("value"), Is.EqualTo("12345"));

        // Fold and trigger native toggle (e.g. browser Ctrl+F) -> chevron/aria-expanded syncs.
        btn.Click();
        var foldModule = this._context.JSInterop.SetupModule("./_content/HNMO.Web.AdminPanel/js/fold-details.js");
        foldModule.Setup<bool>("isOpen", _ => true).SetResult(false);
        cut.Find("details").TriggerEvent("ontoggle", EventArgs.Empty);
        cut.WaitForAssertion(() => Assert.That(cut.Find(".collapsible-section__header").GetAttribute("aria-expanded"), Is.EqualTo("false")));

        foldModule.Setup<bool>("isOpen", _ => true).SetResult(true);
        cut.Find("details").TriggerEvent("ontoggle", EventArgs.Empty);
        cut.WaitForAssertion(() => Assert.That(cut.Find(".collapsible-section__header").GetAttribute("aria-expanded"), Is.EqualTo("true")));
        Assert.That(cut.Find(".card-body").HasAttribute("hidden"), Is.False);
    }

    [Test]
    public void CollapsibleSection_NoDuplicateIds_And_AriaLabelledByTargetExists()
    {
        var cut = this._context.Render<CollapsibleSection>(p => p
            .Add(x => x.Title, "Your server")
            .Add(x => x.StorageKey, "brand-editor")
            .Add(x => x.InitiallyExpanded, true)
            .AddChildContent("<div id=\"inner-brand\">Body</div>"));

        var ids = cut.FindAll("[id]")
            .Select(e => e.GetAttribute("id"))
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .ToList();
        Assert.That(ids.Distinct(StringComparer.Ordinal).Count(), Is.EqualTo(ids.Count), "Duplicate element id found.");
        Assert.That(cut.FindAll("#brand-editor-title"), Has.Count.EqualTo(1));
    }

    [Test]
    public async Task GmManager_EditButton_OpensFoldedAssignFormAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-gm-fold-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var provider = new InMemoryPersistenceContextProvider();
            using var db = provider.CreateNewContext();
            var cfg = db.CreateNew<GameConfiguration>();
            await db.SaveChangesAsync().ConfigureAwait(false);

            var cfgSource = new Mock<IDataSource<GameConfiguration>>();
            cfgSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(cfg);
            var login = new Mock<ILoginServer>();
            login.Setup(s => s.GetSnapshotAsync()).ReturnsAsync(() => new Dictionary<string, byte>());

            var store = new GmPermissionStore(Path.Combine(tempDir, "gm.json"), Path.Combine(tempDir, "act.json"));
            store.UpsertAssignment(new GmAssignment
            {
                CharacterName = "AdminGM",
                AccountLogin = "admin1",
                Permissions = GmPermission.All,
                UpdatedAtUtc = DateTime.UtcNow,
                Notes = "Lead GM",
            });

            var ops = new GmManagerOperations(provider, cfgSource.Object, login.Object, AdminOperationTestServices.CreateExecutor(), new AdminWriteSettings { ReadOnly = false })
            {
                StoreOverride = store,
                ActivityLogFileName = Path.Combine(tempDir, "act.json"),
            };

            this._context.Services.AddSingleton(ops);
            this._context.Services.AddSingleton<LoadingOverlayService>();
            this._context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();

            var cut = this._context.Render<GmManager>();
            cut.WaitForAssertion(() => Assert.That(cut.FindAll("#gmCharName"), Has.Count.EqualTo(1)), TimeSpan.FromSeconds(10));

            // Fold the Assign / Update GM Permissions section.
            cut.Find("#gm-assign .collapsible-section__header").Click();
            Assert.That(cut.Find("#gm-assign .card-body").GetAttribute("hidden"), Is.EqualTo("until-found"));

            // Click Edit in the GM table below -> form opens and populates character name.
            cut.FindAll("button").First(b => b.TextContent.Trim() == "Edit").Click();
            cut.WaitForAssertion(() => Assert.That(cut.Find("#gm-assign .card-body").HasAttribute("hidden"), Is.False), TimeSpan.FromSeconds(5));
            Assert.That(cut.Find("#gmCharName").GetAttribute("value"), Is.EqualTo("AdminGM"));
        }
        finally
        {
            Directory.Delete(tempDir, true);
        }
    }

    /// <summary>
    /// Verifies shared forms.css suppresses the stray open-details ::before icon on EventCard and
    /// CollapsibleSection titles and hides empty EditRow picture boxes outside media queries (desktop = mobile).
    /// </summary>
    [Test]
    public void FormsCss_SuppressesStrayCardHeaderIcons_And_HidesEmptyEditRowPicturesOnDesktopAndMobile()
    {
        var dir = new DirectoryInfo(NUnit.Framework.TestContext.CurrentContext.TestDirectory);
        while (dir is not null && !(Directory.Exists(Path.Combine(dir.FullName, "server")) && Directory.Exists(Path.Combine(dir.FullName, "client"))))
        {
            dir = dir.Parent;
        }

        Assert.That(dir, Is.Not.Null, "Could not locate repository root.");
        var cssPath = Path.Combine(dir!.FullName, "server", "src", "Web", "Shared", "wwwroot", "css", "forms.css");
        var css = File.ReadAllText(cssPath);

        var openSummaryRuleIndex = css.IndexOf("details[open] > summary::before", StringComparison.Ordinal);
        var suppressRule = "details.event-card > summary::before,\r\ndetails[open].event-card > summary::before,\r\ndetails > summary.collapsible-section__header::before,\r\ndetails[open] > summary.collapsible-section__header::before";
        var normalizedCss = css.Replace("\r\n", "\n", StringComparison.Ordinal);
        var suppressRuleIndex = normalizedCss.IndexOf(suppressRule.Replace("\r\n", "\n", StringComparison.Ordinal), StringComparison.Ordinal);

        Assert.Multiple(() =>
        {
            Assert.That(openSummaryRuleIndex, Is.GreaterThanOrEqualTo(0));
            Assert.That(suppressRuleIndex, Is.GreaterThan(openSummaryRuleIndex), "Suppression rule must follow details[open] > summary::before.");

            var afterSuppress = normalizedCss[suppressRuleIndex..];
            var closeBrace = afterSuppress.IndexOf('}');
            Assert.That(afterSuppress[..closeBrace], Does.Contain("content: none"));

            var mediaIndex = normalizedCss.IndexOf("@media", StringComparison.Ordinal);
            Assert.That(mediaIndex, Is.GreaterThan(0));
            var baseCss = normalizedCss[..mediaIndex];
            var mobileCss = normalizedCss[mediaIndex..];
            Assert.That(baseCss, Does.Contain(".edit-row__picture:empty { display: none; }"), "Desktop CSS must also hide empty edit-row picture placeholders.");
            Assert.That(mobileCss, Does.Not.Contain(".edit-row__picture:empty"), "Duplicate mobile-only empty picture rule should not be needed.");
        });
    }
}

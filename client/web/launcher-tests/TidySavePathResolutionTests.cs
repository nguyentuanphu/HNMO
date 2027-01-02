// <copyright file="TidySavePathResolutionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System;
using System.IO;
using NUnit.Framework;

[TestFixture]
public sealed class TidySavePathResolutionTests
{
    private string _root = null!;

    [SetUp]
    public void SetUp()
    {
        this._root = Path.Combine(Path.GetTempPath(), $"hnmo-tidy-save-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._root);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._root))
        {
            Directory.Delete(this._root, recursive: true);
        }
    }

    [Test]
    public void ResolveSaveRelativePath_MapsDefaultSaveAndApiKeyToRootSave_InTidyAndFlatLayouts()
    {
        var rootSave = Path.Combine(this._root, "save");
        var tidyWeb = Path.Combine(this._root, "app", "web");
        var flatWeb = Path.Combine(this._root, "web");
        Directory.CreateDirectory(tidyWeb);
        Directory.CreateDirectory(flatWeb);
        Directory.CreateDirectory(Path.Combine(rootSave, "s9"));
        Directory.CreateDirectory(Path.Combine(rootSave, "arena"));
        Directory.CreateDirectory(Path.Combine(rootSave, "classic"));

        // Tidy layout (app/web/ -> ../../save)
        var tidySaveRel = Portal.ResolveSaveRelativePath(tidyWeb, rootSave, "../save");
        var tidyKeyRel = Portal.ResolveSaveRelativePath(tidyWeb, rootSave, "../save/api-key.txt");
        Assert.That(Path.GetFullPath(Path.Combine(tidyWeb, tidySaveRel)), Is.EqualTo(rootSave));
        Assert.That(Path.GetFullPath(Path.Combine(tidyWeb, tidyKeyRel)), Is.EqualTo(Path.Combine(rootSave, "api-key.txt")));

        // Verify per-season secondary API keys resolve under <root>/save/<season>/api-key.txt (never app/save/...)
        File.WriteAllText(Path.Combine(rootSave, "s9", "api-key.txt"), "s9-key-value-1234567890");
        File.WriteAllText(Path.Combine(rootSave, "arena", "api-key.txt"), "arena-key-value-1234567890");
        File.WriteAllText(Path.Combine(rootSave, "classic", "api-key.txt"), "classic-key-value-1234567890");

        var tidyPortalOpts = new PortalOptions { ApiKeyFile = tidyKeyRel };
        Assert.That(Portal.ResolveSecondaryApiKeyFile("s9", tidyPortalOpts, tidyWeb), Is.EqualTo("s9-key-value-1234567890"));
        Assert.That(Portal.ResolveSecondaryApiKeyFile("arena", tidyPortalOpts, tidyWeb), Is.EqualTo("arena-key-value-1234567890"));
        Assert.That(Portal.ResolveSecondaryApiKeyFile("classic", tidyPortalOpts, tidyWeb), Is.EqualTo("classic-key-value-1234567890"));

        // Flat 1.0.9 layout (web/ -> ../save) unchanged
        Assert.That(Portal.ResolveSaveRelativePath(flatWeb, null, "../save"), Is.EqualTo("../save"));
        Assert.That(Portal.ResolveSaveRelativePath(flatWeb, null, "../save/api-key.txt"), Is.EqualTo("../save/api-key.txt"));
        var flatPortalOpts = new PortalOptions { ApiKeyFile = "../save/api-key.txt" };
        Assert.That(Portal.ResolveSecondaryApiKeyFile("s9", flatPortalOpts, flatWeb), Is.EqualTo("s9-key-value-1234567890"));

        // Custom non-default path left untouched even in tidy layout
        Assert.That(Portal.ResolveSaveRelativePath(tidyWeb, rootSave, "custom/my-key.txt"), Is.EqualTo("custom/my-key.txt"));
    }
}

// <copyright file="Coverage46To60Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.Operations;
using Moq;
using NUnit.Framework;

/// <summary>
/// Unit tests for server coverage rows 54 and 57 in <see cref="HNMO.Web.Tests"/>.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class Coverage46To60Tests
{
    private DirectoryInfo _tempDir = null!;
    private string? _previousKeyStoreOverride;

    /// <summary>Sets up an isolated temp directory for key store tests.</summary>
    [SetUp]
    public void SetUp()
    {
        this._tempDir = Directory.CreateTempSubdirectory("hnmo-cov-46-60-");
        this._previousKeyStoreOverride = LicenceBeatKeyStore.StoreDirectoryOverrideForTests;
        LicenceBeatKeyStore.StoreDirectoryOverrideForTests = Path.Combine(this._tempDir.FullName, "licence-beat");
    }

    /// <summary>Restores static overrides and deletes temporary files.</summary>
    [TearDown]
    public void TearDown()
    {
        LicenceBeatKeyStore.StoreDirectoryOverrideForTests = this._previousKeyStoreOverride;
        try
        {
            this._tempDir.Delete(true);
        }
        catch (IOException)
        {
        }
    }

    /// <summary>Row 54: <see cref="AccountReadOperations.FindByExactEmailAsync"/> matches case-insensitively and skips templates.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task FindByExactEmailAsyncFiltersExactAndTemplates()
    {
        var provider = new InMemoryPersistenceContextProvider();
        var config = new GameConfiguration();
        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        var login = new Mock<ILoginServer>();

        using (var ctx = provider.CreateNewPlayerContext(config))
        {
            var real = ctx.CreateNew<Account>();
            real.LoginName = "realuser";
            real.EMail = "Alice@Example.com";
            real.IsTemplate = false;

            var template = ctx.CreateNew<Account>();
            template.LoginName = "tmpluser";
            template.EMail = "alice@example.com";
            template.IsTemplate = true;

            var partial = ctx.CreateNew<Account>();
            partial.LoginName = "otheruser";
            partial.EMail = "alice@example.com.extra";
            partial.IsTemplate = false;

            await ctx.SaveChangesAsync().ConfigureAwait(false);
        }

        var ops = new AccountReadOperations(provider, source.Object, login.Object);

        var empty = await ops.FindByExactEmailAsync("   ", CancellationToken.None).ConfigureAwait(false);
        Assert.That(empty, Is.Empty);

        var matches = await ops.FindByExactEmailAsync("alice@example.com", CancellationToken.None).ConfigureAwait(false);
        Assert.That(matches.Count, Is.EqualTo(1));
        Assert.That(matches[0].LoginName, Is.EqualTo("realuser"));
    }

    /// <summary>Row 57: <see cref="LicenceBeatKeyStore"/> persists, re-reads, and recovers damaged seeds.</summary>
    [Test]
    public void LicenceBeatKeyStorePersistsReadsAndRecoversDamagedSeed()
    {
        var first = LicenceBeatKeyStore.GetOrCreatePublicKeySpkiBase64("machine-cov-57");
        Assert.That(first, Is.Not.Null.And.Not.Empty);

        var second = LicenceBeatKeyStore.GetOrCreatePublicKeySpkiBase64("machine-cov-57");
        Assert.That(second, Is.EqualTo(first));

        var signed = LicenceBeatKeyStore.SignProof("machine-cov-57", Encoding.UTF8.GetBytes("hello"));
        Assert.That(signed, Is.Not.Null);
        Assert.That(signed!.Value.PubKeySpkiBase64, Is.EqualTo(first));
        Assert.That(signed.Value.SignatureBase64, Is.Not.Empty);

        var files = Directory.GetFiles(LicenceBeatKeyStore.StoreDirectoryOverrideForTests!);
        Assert.That(files.Length, Is.GreaterThanOrEqualTo(1));
        foreach (var file in files)
        {
            File.WriteAllBytes(file, [1, 2, 3]);
        }

        var recovered = LicenceBeatKeyStore.GetOrCreatePublicKeySpkiBase64("machine-cov-57");
        Assert.That(recovered, Is.Not.Null.And.Not.EqualTo(first));
    }
}

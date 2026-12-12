// <copyright file="DataProtectionKeyRestoreTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.AdminAuth;

using System.IO;
using System.Security.Cryptography;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Auth;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

/// <summary>
/// The admin panel's key ring lives in the save folder, so a save backup restored onto a new HNMO folder can still read
/// what was protected with it (admin sign-in codes, the e-mail password, payment test keys).
/// </summary>
[TestFixture]
public class DataProtectionKeyRestoreTests
{
    private const string Purpose = "HNMO.Tests.RestoredSecret";
    private const string Secret = "smtp-password-for-the-test";

    private string _root = string.Empty;

    /// <summary>Makes a temporary folder.</summary>
    [SetUp]
    public void SetUp()
    {
        this._root = Path.Combine(Path.GetTempPath(), $"hnmo-dprestore-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._root);
    }

    /// <summary>Removes the temporary folder.</summary>
    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._root))
        {
            Directory.Delete(this._root, recursive: true);
        }
    }

    /// <summary>
    /// Protected on one folder, backed up, restored onto a new folder: the value is readable there. Negative control: the
    /// same new folder without the restore can't read it.
    /// </summary>
    [Test]
    public void AProtectedValueIsReadableAfterARestoreOntoANewFolder()
    {
        var oldSave = Path.Combine(this._root, "old", "save");
        string protectedText;
        using (var oldPanel = BuildAuthServices(DataProtectionKeyFolder.PathIn(oldSave)))
        {
            protectedText = Protector(oldPanel).Protect(Secret);
        }

        Assert.That(Directory.GetFiles(DataProtectionKeyFolder.PathIn(oldSave), "key-*.xml"), Is.Not.Empty, "the key ring is in the save folder");
        var backup = ControlOperations.CreateBackupZip(oldSave);

        // Negative control: a new folder without the restore has its own keys only.
        var otherSave = Path.Combine(this._root, "other", "save");
        using (var otherPanel = BuildAuthServices(DataProtectionKeyFolder.PathIn(otherSave)))
        {
            Assert.That(() => Protector(otherPanel).Unprotect(protectedText), Throws.InstanceOf<CryptographicException>());
        }

        var newSave = Path.Combine(this._root, "new", "save");
        Directory.CreateDirectory(Path.Combine(newSave, "backups"));
        File.Copy(Path.Combine(oldSave, "backups", backup.FileName), Path.Combine(newSave, "backups", backup.FileName));
        ControlOperations.RestoreBackupZip(newSave, backup.FileName, InstallIdChoice.KeepThisFolder);

        using var newPanel = BuildAuthServices(DataProtectionKeyFolder.PathIn(newSave));
        Assert.That(Protector(newPanel).Unprotect(protectedText), Is.EqualTo(Secret));
    }

    /// <summary>
    /// Without a configured path the key ring is the save folder's <c>keys/data-protection</c>; the keys of the old folder
    /// beside the server are copied there, so a value protected by an older version stays readable.
    /// </summary>
    [Test]
    public void TheDefaultFolderIsInTheSaveFolderAndTakesTheOldKeys()
    {
        var oldKeys = Path.Combine(this._root, "server", DataProtectionKeyFolder.OldFolderName);
        string protectedText;
        using (var olderVersion = BuildAuthServices(oldKeys))
        {
            protectedText = Protector(olderVersion).Protect(Secret);
        }

        var save = Path.Combine(this._root, "save");
        var folder = AdminPanelAuthExtensions.ResolveDataProtectionKeyDirectory(null, save, [oldKeys], out var log);

        Assert.That(folder, Is.EqualTo(DataProtectionKeyFolder.PathIn(save)));
        Assert.That(log, Has.Some.Contains("Copied the key file"));
        Assert.That(Directory.GetFiles(oldKeys, "key-*.xml"), Is.Not.Empty, "the old folder stays");
        using var newVersion = BuildAuthServices(folder);
        Assert.That(Protector(newVersion).Unprotect(protectedText), Is.EqualTo(Secret));

        // Negative control: the save folder without the copied keys can't read it.
        File.Delete(Directory.GetFiles(folder, "key-*.xml").Single());
        using var withoutKeys = BuildAuthServices(folder);
        Assert.That(() => Protector(withoutKeys).Unprotect(protectedText), Throws.InstanceOf<CryptographicException>());
    }

    /// <summary>A configured path (the docker images' mounted volume) is used as it is, with nothing copied.</summary>
    [Test]
    public void AConfiguredPathIsUsedAsItIs()
    {
        var configured = Path.Combine(this._root, "volume");
        var folder = AdminPanelAuthExtensions.ResolveDataProtectionKeyDirectory(configured, Path.Combine(this._root, "save"), [Path.Combine(this._root, "server", "data-protection-keys")], out var log);
        Assert.That(folder, Is.EqualTo(configured));
        Assert.That(log, Is.Empty);
        Assert.That(Directory.Exists(Path.Combine(this._root, "save")), Is.False);
    }

    private static IDataProtector Protector(ServiceProvider provider) =>
        provider.GetRequiredService<IDataProtectionProvider>().CreateProtector(Purpose);

    private static ServiceProvider BuildAuthServices(string dataProtectionKeyPath)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AdminPanel:Auth:DataProtectionKeyPath"] = dataProtectionKeyPath,
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Warning));
        services.AddAdminPanelAuth(configuration);
        return services.BuildServiceProvider();
    }
}

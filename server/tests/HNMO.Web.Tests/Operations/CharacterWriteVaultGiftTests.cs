// <copyright file="CharacterWriteVaultGiftTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Operations;

using System.Threading;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Tests.Mcp;

/// <summary>
/// Tests <see cref="CharacterWriteOperations.AddItemAsync"/> when gifting to an account vault.
/// </summary>
[TestFixture]
public sealed class CharacterWriteVaultGiftTests
{
    /// <summary>
    /// Verifies gifting an item to the vault succeeds when the account has never opened its vault yet (<c>Account.Vault == null</c>).
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AddItemAsync_ToVault_CreatesVaultWhenMissingAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        GameConfiguration config;
        ItemDefinition sword;
        using (var setup = persistence.CreateNewContext())
        {
            config = setup.CreateNew<GameConfiguration>();
            sword = setup.CreateNew<ItemDefinition>();
            sword.Group = 0;
            sword.Number = 1;
            sword.Name = "Short Sword";
            sword.Width = 1;
            sword.Height = 2;
            sword.Durability = 20;
            sword.MaximumItemLevel = 15;
            sword.IsActive = true;
            config.Items.Add(sword);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        using (var playerContext = persistence.CreateNewPlayerContext(config))
        {
            var account = playerContext.CreateNew<Account>();
            account.LoginName = "vaultless";
            account.State = AccountState.Normal;
            var character = playerContext.CreateNew<Character>();
            character.Name = "VaultlessHero";
            character.Inventory = playerContext.CreateNew<ItemStorage>();
            account.Characters.Add(character);
            await playerContext.SaveChangesAsync().ConfigureAwait(false);
        }

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        source.Setup(s => s.GetContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => persistence.CreateNewContext());

        var actor = new AdminActor(K3TestHostSetup.HostId, K3TestHostSetup.HostLogin, "panel", [AdminRoles.Administrator]);
        var executor = AdminOperationTestServices.CreateExecutor(actor: () => actor);
        var confirmations = new AdminChangeConfirmation(TimeProvider.System);
        var writeSettings = new AdminWriteSettings { ReadOnly = false };
        var login = new Mock<ILoginServer>();
        login.Setup(l => l.TryReserveAccountAsync("vaultless", It.IsAny<int>())).ReturnsAsync(true);

        var charOps = new CharacterWriteOperations(persistence, source.Object, login.Object, executor, confirmations, writeSettings);

        var preview = await charOps.AddItemAsync("VaultlessHero", sword.GetId(), 0, vault: true, apply: false, null, default, "Compensation item").ConfigureAwait(false);
        var token = preview["confirmationToken"]!.GetValue<string>();

        await charOps.AddItemAsync("VaultlessHero", sword.GetId(), 0, vault: true, apply: true, token, default, "Compensation item").ConfigureAwait(false);

        using var verifyContext = persistence.CreateNewPlayerContext(config);
        var updatedAccount = await verifyContext.GetAccountByLoginNameAsync("vaultless").ConfigureAwait(false);
        Assert.That(updatedAccount?.Vault, Is.Not.Null);
        Assert.That(updatedAccount!.Vault!.Items, Has.Count.EqualTo(1));
        Assert.That(updatedAccount.Vault.Items.Single().Definition?.GetId(), Is.EqualTo(sword.GetId()));
    }
}

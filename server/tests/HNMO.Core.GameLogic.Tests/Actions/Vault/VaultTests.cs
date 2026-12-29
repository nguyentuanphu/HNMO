// <copyright file="VaultTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions.Vault;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Vault;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.Views.Vault;

/// <summary>Tests the PIN and the money of the vault.</summary>
[TestFixture]
internal class VaultTests : ActionTestBase
{
    // It's made for each run, so that no password stands here.
    private static readonly string Password = Guid.NewGuid().ToString("N")[..10];
    private static readonly string Hash = BCrypt.Net.BCrypt.HashPassword(Password, 4);

    /// <summary>Gives the account a password.</summary>
    [SetUp]
    public void SetUp()
    {
        this.Player.Account!.PasswordHash = Hash;
        this.World.Configuration.MaximumVaultMoney = 600;
    }

    /// <summary>Without a setting, the vault has no limit, like the bag.</summary>
    [Test]
    public async Task WithoutMaximumAsync()
    {
        this.World.Configuration.MaximumVaultMoney = 0;
        await this.TalkAsync(NpcWindow.VaultStorage).ConfigureAwait(false);
        Assert.That((this.Player.TryDepositVaultMoney(500), this.Player.Vault!.ItemStorage.Money), Is.EqualTo((true, 500)));
    }

    /// <summary>VAULT-PIN-001: only the right PIN unlocks the vault.</summary>
    /// <param name="pin">The PIN which the player enters.</param>
    /// <param name="isRight">Whether it's right.</param>
    [TestCase("4829", true)]
    [TestCase("4828", false)]
    [TestCase("", false)]
    public async Task UnlockAsync(string pin, bool isRight)
    {
        this.Player.Account!.VaultPassword = "4829";
        Assert.That(this.Player.IsVaultLocked, Is.True);
        await new UnlockVaultAction().UnlockVaultAsync(this.Player, pin).ConfigureAwait(false);
        Assert.That(this.Player.IsVaultLocked, Is.EqualTo(!isRight));
        this.AssertViews($"vault {(isRight ? VaultLockChangeResult.Unlocked : VaultLockChangeResult.UnlockFailedByWrongPin)}");
    }

    /// <summary>Whoever knows the password sets a PIN. It counts from the next login on.</summary>
    [Test]
    public async Task SetPinAsync()
    {
        await new SetVaultPinAction().SetPinAsync(this.Player, "17", Password).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(VaultPinSecurity.IsBcryptHash(this.Player.Account!.VaultPassword), Is.True);
            Assert.That(VaultPinSecurity.VerifyPin("17", this.Player.Account!.VaultPassword), Is.True);
            Assert.That(this.Player.IsVaultLocked, Is.False);
        });
        this.AssertViews("vault locked False");
        await new SetVaultPinAction().SetPinAsync(this.Player, "18", Password).ConfigureAwait(false);
        Assert.That(VaultPinSecurity.VerifyPin("18", this.Player.Account!.VaultPassword), Is.True);
    }

    /// <summary>No PIN is set with a wrong password or while the vault is locked.</summary>
    /// <param name="isLocked">Whether it's locked.</param>
    /// <param name="hasHash">Whether the account has a password at all.</param>
    [Test]
    public async Task PinNotSetAsync([Values] bool isLocked, [Values] bool hasHash)
    {
        this.Player.Account!.VaultPassword = isLocked ? "17" : string.Empty;
        this.Player.Account.PasswordHash = hasHash ? Hash : string.Empty;
        await new SetVaultPinAction().SetPinAsync(this.Player, "18", isLocked ? Password : Password + "x").ConfigureAwait(false);
        Assert.That(this.Player.Account.VaultPassword, Is.EqualTo(isLocked ? "17" : string.Empty));
        this.AssertViews($"vault {(isLocked ? VaultLockChangeResult.SetPinFailedBecauseLock : VaultLockChangeResult.RemovePinFailedByWrongPassword)}");
    }

    /// <summary>The password removes the PIN, also from a locked vault.</summary>
    /// <param name="isRight">Whether the password is right.</param>
    [Test]
    public async Task RemovePinAsync([Values] bool isRight)
    {
        this.Player.Account!.VaultPassword = "17";
        await new RemoveVaultPinAction().RemovePinAsync(this.Player, isRight ? Password : Password + "x").ConfigureAwait(false);
        Assert.That((this.Player.Account.VaultPassword, this.Player.IsVaultLocked), Is.EqualTo(isRight ? (string.Empty, false) : ("17", true)));
        this.AssertViews(isRight ? "vault locked False" : $"vault {VaultLockChangeResult.RemovePinFailedByWrongPassword}");
    }

    /// <summary>A stored hash which can't be read never fits.</summary>
    [Test]
    public async Task BrokenHashAsync()
    {
        this.Player.Account!.PasswordHash = "nothing";
        this.Player.Account.VaultPassword = "17";
        await new RemoveVaultPinAction().RemovePinAsync(this.Player, Password).ConfigureAwait(false);
        Assert.That(this.Player.Account.VaultPassword, Is.EqualTo("17"));
        Assert.That(this.World.Logger.Errors, Has.Count.EqualTo(1));
        this.World.Logger.Errors.Clear();
    }

    /// <summary>The realm can have no vault.</summary>
    [Test]
    public async Task RefusedInRealmAsync()
    {
        this.Player.Account!.VaultPassword = "17";
        this.Restrictions.Refused.Add(RestrictedAction.Vault);
        await new UnlockVaultAction().UnlockVaultAsync(this.Player, "17").ConfigureAwait(false);
        await new SetVaultPinAction().SetPinAsync(this.Player, "18", Password).ConfigureAwait(false);
        await new RemoveVaultPinAction().RemovePinAsync(this.Player, Password).ConfigureAwait(false);
        Assert.That((this.Player.Account.VaultPassword, this.Player.IsVaultLocked), Is.EqualTo(("17", true)));
        this.AssertViews("BlueNormal: realm", "BlueNormal: realm", "BlueNormal: realm");
    }

    /// <summary>Money goes into the vault up to its maximum.</summary>
    /// <param name="before">What is in the vault.</param>
    /// <param name="amount">The amount.</param>
    /// <param name="isPossible">Whether it's possible.</param>
    [TestCase(100, 500, true)]
    [TestCase(101, 500, false)]
    [TestCase(0, 501, false)]
    [TestCase(100, 0, true)]
    [TestCase(100, -1, false)]
    public async Task DepositAsync(int before, int amount, bool isPossible)
    {
        await this.TalkAsync(NpcWindow.VaultStorage).ConfigureAwait(false);
        this.Player.Account!.Vault!.Money = before;
        Assert.That(this.Player.TryDepositVaultMoney(amount), Is.EqualTo(isPossible));
        Assert.That((this.Player.Money, this.Player.Account.Vault.Money), Is.EqualTo(isPossible ? (500 - amount, before + amount) : (500, before)));
    }

    /// <summary>Money comes out of the vault up to the maximum of the bag.</summary>
    /// <param name="amount">The amount.</param>
    /// <param name="isPossible">Whether it's possible.</param>
    [TestCase(500, true)]
    [TestCase(501, false)]
    [TestCase(601, false)]
    [TestCase(-1, false)]
    public async Task TakeAsync(int amount, bool isPossible)
    {
        await this.TalkAsync(NpcWindow.VaultStorage).ConfigureAwait(false);
        this.Player.Account!.Vault!.Money = 600;
        Assert.That(this.Player.TryTakeVaultMoney(amount), Is.EqualTo(isPossible));
        Assert.That((this.Player.Money, this.Player.Account.Vault.Money), Is.EqualTo(isPossible ? (500 + amount, 600 - amount) : (500, 600)));
    }

    /// <summary>A locked vault keeps its money, but takes more. A closed one does neither.</summary>
    [Test]
    public async Task LockedOrClosedVaultAsync()
    {
        this.Player.Account!.VaultPassword = "17";
        await this.TalkAsync(NpcWindow.VaultStorage).ConfigureAwait(false);
        Assert.That((this.Player.TryDepositVaultMoney(100), this.Player.TryTakeVaultMoney(100)), Is.EqualTo((true, false)));
        await new UnlockVaultAction().UnlockVaultAsync(this.Player, "17").ConfigureAwait(false);
        Assert.That(this.Player.TryTakeVaultMoney(50), Is.True);
        await new CloseNpcDialogAction().CloseNpcDialogAsync(this.Player).ConfigureAwait(false);
        Assert.That((this.Player.TryDepositVaultMoney(1), this.Player.TryTakeVaultMoney(1)), Is.EqualTo((false, false)));
        Assert.That((this.Player.Money, this.Player.Account.Vault!.Money), Is.EqualTo((450, 50)));
    }

    private void AssertViews(params string[] expected) => Assert.That(this.Views.TakeLog(), Is.EqualTo(expected));
}

// <copyright file="ViewTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Views;

using System.ComponentModel.Design;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.Login;
using HNMO.GameLogic.Views.NPC;
using HNMO.GameLogic.Views.Trade;
using HNMO.GameLogic.Views.Vault;
using Microsoft.Extensions.Logging.Abstractions;
using IViewPlugIn = HNMO.GameLogic.Views.IViewPlugIn;

/// <summary>Tests what all views have in common.</summary>
[TestFixture]
internal class ViewTests
{
    private static IEnumerable<Type> Interfaces => typeof(IViewPlugIn).Assembly.GetExportedTypes().Where(x => x.IsInterface && x.Name.EndsWith("PlugIn", StringComparison.Ordinal) && x != typeof(IViewPlugIn));

    /// <summary>The container of the plug-ins finds a view by its interface.</summary>
    [Test]
    public void ViewsAreFoundByTheContainer()
    {
        using var services = new ServiceContainer();
        var manager = new PlugInManager(null, NullLoggerFactory.Instance, services, null);
        manager.RegisterPlugIn<ICloseVaultPlugIn, CloseVault>();
        using var container = new ViewPlugInContainer(manager, new ClientVersion(6, 3, ClientLanguage.English), NullLoggerFactory.Instance);
        Assert.That(container.GetPlugIn<ICloseVaultPlugIn>(), Is.InstanceOf<CloseVault>());
        Assert.That(container.GetPlugIn<ITradeFinishedPlugIn>(), Is.Null);
    }

    /// <summary>All views can be found by their base.</summary>
    [Test]
    public void AllViewsHaveTheBase() => Assert.That(Interfaces.Where(x => !x.IsAssignableTo(typeof(IViewPlugIn))), Is.Empty);

    /// <summary>A view never holds up the game, so everything which shows something can be awaited.</summary>
    [Test]
    public void ViewsCanBeAwaited()
        => Assert.That(Interfaces.SelectMany(x => x.GetMethods()).Where(x => x.Name.EndsWith("Async", StringComparison.Ordinal) != (x.ReturnType == typeof(ValueTask))), Is.Empty);

    /// <summary>Clients know these numbers.</summary>
    /// <param name="value">The value.</param>
    /// <param name="expected">The expected number.</param>
    [TestCase(LoginResult.InvalidPassword, 0)]
    [TestCase(LoginResult.SubscriptionTimeOver, 11)]
    [TestCase(LoginResult.OnlyPlayersOver15Yrs, 0x11)]
    [TestCase(LoginResult.TemporaryBlocked, 0x0E)]
    [TestCase(LoginResult.BadCountry, 0xD2)]
    [TestCase(ItemBuyResult.LackOfPriceCurrency, 10)]
    [TestCase(StoreKind.ChaosMachine, 3)]
    [TestCase(StoreKind.ResurrectionFailed, 5)]
    [TestCase(LogoutType.BackToServerSelection, 2)]
    public void NumbersOfResults(Enum value, int expected) => Assert.That(Convert.ToInt32(value), Is.EqualTo(expected));

    /// <summary>A player sees itself under a fixed number, and other objects under their own one.</summary>
    [Test]
    public void NumbersOfObjects()
    {
        var (player, other) = (new Thing(7), new Thing(7));
        Assert.That((player.GetId(player), other.GetId(player), ((Thing?)null).GetId(player)), Is.EqualTo(((ushort)512, (ushort)7, (ushort)0)));
    }

    /// <summary>A view for the test.</summary>
    [Guid("5D0B2C1E-0A55-4B0B-9C55-3C1B4B8C7A10")]
    [PlugIn]
    public sealed class CloseVault : ICloseVaultPlugIn
    {
        /// <inheritdoc />
        public ValueTask CloseVaultAsync() => default;
    }

    private sealed record Thing(ushort Id) : IIdentifiable;
}

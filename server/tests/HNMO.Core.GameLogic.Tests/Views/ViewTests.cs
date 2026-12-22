// <copyright file="ViewTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Views;

using System.ComponentModel.Design;
using System.Globalization;
using System.IO;
using System.Reflection;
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
    private static IEnumerable<Type> Interfaces => typeof(IViewPlugIn).Assembly.GetExportedTypes().Where(x => x.IsInterface && x.Namespace!.StartsWith(typeof(IViewPlugIn).Namespace!, StringComparison.Ordinal) && x != typeof(IViewPlugIn));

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
        => Assert.That(Interfaces.SelectMany(x => x.GetMethods()).Where(x => x.Name.EndsWith("Async", StringComparison.Ordinal) != IsAwaitable(x.ReturnType)), Is.Empty);

    /// <summary>A class can be the view for several things.</summary>
    [Test]
    public void OneClassForSeveralViews()
    {
        using var services = new ServiceContainer();
        var manager = new PlugInManager(null, NullLoggerFactory.Instance, services, null);
        manager.RegisterPlugIn<ICloseVaultPlugIn, CloseVaultAndTrade>();
        using var container = new ViewPlugInContainer(manager, new ClientVersion(6, 3, ClientLanguage.English), NullLoggerFactory.Instance);
        Assert.That(container.GetPlugIn<ICloseVaultPlugIn>(), Is.InstanceOf<CloseVaultAndTrade>());
        Assert.That(container.GetPlugIn<ITradeFinishedPlugIn>(), Is.SameAs(container.GetPlugIn<ICloseVaultPlugIn>()));
    }

    /// <summary>Clients and other parts of the server know the numbers and sizes of all these values (views catalog).</summary>
    [Test]
    public void EnumsAreLikeTheCatalog()
    {
        var expected = ReadCatalog().ToDictionary(x => x[..x.IndexOf(':', StringComparison.Ordinal)]);
        var found = typeof(IViewPlugIn).Assembly.GetExportedTypes().Where(x => x.IsEnum && expected.ContainsKey(x.FullName!)).ToList();
        Assert.That(found.Select(Describe), Is.EquivalentTo(found.Select(x => expected[x.FullName!])));
        Assert.That(found, Has.Count.EqualTo(expected.Count));
    }

    private static bool IsAwaitable(Type type) => type == typeof(ValueTask) || (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ValueTask<>));

    private static string Describe(Type type)
    {
        var size = Enum.GetUnderlyingType(type) == typeof(int) ? "int" : Enum.GetUnderlyingType(type).Name.ToLowerInvariant();
        var members = type.GetFields(BindingFlags.Public | BindingFlags.Static).Select(x => $"{x.Name}={Convert.ToInt64(x.GetRawConstantValue(), CultureInfo.InvariantCulture)}");
        return $"{type.FullName}:{size}:{string.Join(',', members)}";
    }

    private static string[] ReadCatalog()
    {
        using var reader = new StreamReader(typeof(ViewTests).Assembly.GetManifestResourceStream("view-enums.txt")!);
        return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    /// <summary>A view for the test.</summary>
    [Guid("5D0B2C1E-0A55-4B0B-9C55-3C1B4B8C7A10")]
    [PlugIn]
    public sealed class CloseVault : ICloseVaultPlugIn
    {
        /// <inheritdoc />
        public ValueTask CloseVaultAsync() => default;
    }

    /// <summary>A class with two views.</summary>
    [Guid("5D0B2C1E-0A55-4B0B-9C55-3C1B4B8C7A11")]
    [PlugIn]
    public sealed class CloseVaultAndTrade : ICloseVaultPlugIn, ITradeFinishedPlugIn
    {
        /// <inheritdoc />
        public ValueTask CloseVaultAsync() => default;

        /// <inheritdoc />
        public ValueTask TradeFinishedAsync(TradeResult tradeResult) => default;
    }
}

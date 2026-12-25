// <copyright file="TradeSaverTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Trades;

using System.Reflection;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.Persistence;

/// <summary>Tests for <see cref="TradeSaver"/>.</summary>
[TestFixture]
internal class TradeSaverTests
{
    private static readonly string[] Exchanged =
    [
        "B detach toA", "A attach toA", "A detach toB", "B attach toB",
    ];

    private static readonly string[] Returned =
    [
        "A detach toA", "B attach toA", "B detach toB", "A attach toB",
    ];

    /// <summary>
    /// Each item goes to the data of its new owner before both are saved. If the first one isn't saved, the items go back. If only the
    /// second one isn't, or if there is an error, nobody knows what the database has kept.
    /// </summary>
    /// <param name="isFirstSaved">Whether the first player is saved; <c>null</c> for an error.</param>
    /// <param name="isSecondSaved">Whether the second player is saved.</param>
    /// <param name="expected">The expected result.</param>
    [TestCase(true, true, TradeSaveResult.Saved)]
    [TestCase(true, false, TradeSaveResult.Unknown)]
    [TestCase(false, true, TradeSaveResult.NotSaved)]
    [TestCase(null, true, TradeSaveResult.Unknown)]
    public async Task SaveAsync(bool? isFirstSaved, bool isSecondSaved, TradeSaveResult expected)
    {
        var world = new PlayerWorld();
        var log = new List<string>();
        var (toFirst, toSecond) = (ModelBuilder.Item(ModelBuilder.Definition()), ModelBuilder.Item(ModelBuilder.Definition()));
        string NameOf(object item) => item == toFirst ? "toA" : "toB";
        var first = await EnterAsync("A", isFirstSaved).ConfigureAwait(false);
        var second = await EnterAsync("B", isSecondSaved).ConfigureAwait(false);
        log.Clear();
        Assert.That(await new TradeSaver().SaveAsync(first, second, [toFirst], [toSecond]).ConfigureAwait(false), Is.EqualTo(expected));
        Assert.That(log, Is.EqualTo(isFirstSaved switch
        {
            true => [.. Exchanged, "A save", "B save"],
            false => [.. Exchanged, "A save", .. Returned],
            null => (string[])[.. Exchanged, "A save"],
        }));
        Assert.That(world.Logger.Errors, Has.Count.EqualTo(expected == TradeSaveResult.Saved ? 0 : 1));
        await first.DisposeAsync().ConfigureAwait(false);
        await second.DisposeAsync().ConfigureAwait(false);

        async Task<Player> EnterAsync(string name, bool? isSaved)
        {
            var context = DispatchProxy.Create<IPlayerContext, LoggingContext>();
            var state = (LoggingContext)(object)context;
            (state.Log, state.Name, state.IsSaved, state.NameOf) = (log, name, isSaved, NameOf);
            var provider = DispatchProxy.Create<IPersistenceContextProvider, PlayerPersistenceTests.OneContextProvider>();
            ((PlayerPersistenceTests.OneContextProvider)(object)provider).Context = context;
            world.PersistenceContextProvider = provider;
            return (await world.EnterAsync(world.Character()).ConfigureAwait(false)).Player;
        }
    }

    /// <summary>A context which writes down what is done with it.</summary>
    internal class LoggingContext : DispatchProxy
    {
        public List<string> Log { get; set; } = [];

        public string Name { get; set; } = string.Empty;

        public bool? IsSaved { get; set; }

        public Func<object, string> NameOf { get; set; } = _ => string.Empty;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            switch (targetMethod?.Name)
            {
                case nameof(IPlayerContext.SaveChangesAsync):
                    this.Log.Add($"{this.Name} save");
                    return this.IsSaved is { } isSaved ? new ValueTask<bool>(isSaved) : ValueTask.FromException<bool>(new TimeoutException("Test"));
                case nameof(IPlayerContext.AttachWithoutParent) or nameof(IPlayerContext.Detach) when args is [Item item, ..]:
                    this.Log.Add($"{this.Name} {(targetMethod.Name == nameof(IPlayerContext.AttachWithoutParent) ? "attach" : "detach")} {this.NameOf(item)}");
                    break;
            }

            return targetMethod?.ReturnType is { IsValueType: true } type && type != typeof(void) ? Activator.CreateInstance(type) : null;
        }
    }
}

// <copyright file="TradeSaverTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Trades;

using System.Reflection;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.Persistence;

/// <summary>Tests for atomic <see cref="TradeSaver"/> commits and rollback.</summary>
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
    /// Verifies that both players commit atomically via <see cref="IContext.SavePairAtomicallyAsync"/>.
    /// Split/unsupported saves or rollbacks return items to their original owners with <see cref="TradeSaveResult.NotSaved"/>;
    /// indeterminate errors return <see cref="TradeSaveResult.Unknown"/>.
    /// </summary>
    /// <param name="outcome">Simulated atomic commit outcome.</param>
    /// <param name="expected">The expected trade save result.</param>
    [TestCase("saved", TradeSaveResult.Saved)]
    [TestCase("rollback", TradeSaveResult.NotSaved)]
    [TestCase("unsupported", TradeSaveResult.NotSaved)]
    [TestCase("timeout", TradeSaveResult.Unknown)]
    public async Task SaveAsync(string outcome, TradeSaveResult expected)
    {
        var world = new PlayerWorld();
        var log = new List<string>();
        var (toFirst, toSecond) = (ModelBuilder.Item(ModelBuilder.Definition()), ModelBuilder.Item(ModelBuilder.Definition()));
        string NameOf(object item) => item == toFirst ? "toA" : "toB";
        var first = await EnterAsync("A", outcome).ConfigureAwait(false);
        var second = await EnterAsync("B", "saved").ConfigureAwait(false);
        log.Clear();

        Assert.That(await new TradeSaver().SaveAsync(first, second, [toFirst], [toSecond]).ConfigureAwait(false), Is.EqualTo(expected));
        Assert.That(log, Is.EqualTo(expected switch
        {
            TradeSaveResult.Saved => [.. Exchanged, "A pair-save B"],
            TradeSaveResult.NotSaved => [.. Exchanged, "A pair-save B", .. Returned],
            _ => (string[])[.. Exchanged, "A pair-save B"],
        }));
        Assert.That(world.Logger.Errors, Has.Count.EqualTo(expected == TradeSaveResult.Saved ? 0 : 1));
        await first.DisposeAsync().ConfigureAwait(false);
        await second.DisposeAsync().ConfigureAwait(false);

        async Task<Player> EnterAsync(string name, string saveOutcome)
        {
            var context = DispatchProxy.Create<IPlayerContext, LoggingContext>();
            var state = (LoggingContext)(object)context;
            (state.Log, state.Name, state.Outcome, state.NameOf) = (log, name, saveOutcome, NameOf);
            var provider = DispatchProxy.Create<IPersistenceContextProvider, PlayerPersistenceTests.OneContextProvider>();
            ((PlayerPersistenceTests.OneContextProvider)(object)provider).Context = context;
            world.PersistenceContextProvider = provider;
            return (await world.EnterAsync(world.Character()).ConfigureAwait(false)).Player;
        }
    }

    /// <summary>A context which records item transfer and atomic pair save calls.</summary>
    internal class LoggingContext : DispatchProxy
    {
        public List<string> Log { get; set; } = [];

        public string Name { get; set; } = string.Empty;

        public string Outcome { get; set; } = "saved";

        public Func<object, string> NameOf { get; set; } = _ => string.Empty;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            switch (targetMethod?.Name)
            {
                case nameof(IPlayerContext.SavePairAtomicallyAsync) when args is [IContext other, ..]:
                    var partnerName = (other as LoggingContext)?.Name ?? "?";
                    this.Log.Add($"{this.Name} pair-save {partnerName}");
                    return this.Outcome switch
                    {
                        "saved" => new ValueTask<bool>(true),
                        "rollback" => new ValueTask<bool>(false),
                        "unsupported" => ValueTask.FromException<bool>(new NotSupportedException("Split save refused.")),
                        _ => ValueTask.FromException<bool>(new TimeoutException("Test")),
                    };
                case nameof(IPlayerContext.SaveChangesAsync):
                    this.Log.Add($"{this.Name} save");
                    return new ValueTask<bool>(true);
                case nameof(IPlayerContext.AttachWithoutParent) or nameof(IPlayerContext.Detach) when args is [Item item, ..]:
                    this.Log.Add($"{this.Name} {(targetMethod.Name == nameof(IPlayerContext.AttachWithoutParent) ? "attach" : "detach")} {this.NameOf(item)}");
                    break;
            }

            return targetMethod?.ReturnType is { IsValueType: true } type && type != typeof(void) ? Activator.CreateInstance(type) : null;
        }
    }
}

// <copyright file="RaklionRestartTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Raklion;

using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Raklion;
using HNMO.GameLogic.Tests.Players;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests that the hatchery of Raklion stays closed when the server starts again.</summary>
[TestFixture]
internal class RaklionRestartTests : RaklionTestBase
{
    private const string HostSettings = """{"IronKnightStabChance":77,"Later":[1,2]}""";

    private Model.PlugInConfiguration _known = null!;

    private DateTime Now => this.World.Clock.UtcNow;

    /// <summary>Stores settings which a host has changed.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task StoreSettingsAsync()
    {
        this._known = new() { Id = Guid.NewGuid(), TypeId = typeof(RaklionPlugIn).GUID, IsActive = true };
        this.World.Configuration.PlugInConfigurations.Add(this._known);
        await this.ChangeStoredAsync(HostSettings, true).ConfigureAwait(false);
        this.AddSpawns(1);
    }

    /// <summary>The end is stored as soon as the fight is over, also after a host has saved without it. When the time is over, it's empty again.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EndIsStoredAsync()
    {
        await this.WinAsync().ConfigureAwait(false);
        var end = this.Now + TimeSpan.FromHours(12);
        Assert.That(this.Settings.HatcheryClosedUntilUtc, Is.EqualTo(end));
        var stored = await this.GetStoredAsync().ConfigureAwait(false);
        Assert.That(stored["HatcheryClosedUntilUtc"]!.GetValue<string>(), Is.EqualTo(end.ToString("O")).And.Match(@"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{7}Z$"));
        Assert.That((stored["IronKnightStabChance"]!.GetValue<int>(), stored["Later"]!.ToJsonString(), stored.Count), Is.EqualTo((77, "[1,2]", 3)));
        Assert.That(this._known.CustomConfiguration, Does.Contain(end.ToString("O")));

        await this.ChangeStoredAsync("""{"IronKnightStabChance":5}""").ConfigureAwait(false);
        this.PlugIn.Configuration = RaklionEventDefinition.CreateDefault();
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That((await this.GetStoredAsync().ConfigureAwait(false)).ToJsonString(), Is.EqualTo($$"""{"IronKnightStabChance":5,"HatcheryClosedUntilUtc":"{{end:O}}"}"""));

        await this.UpdateAsync((12 * 3600) - 2).ConfigureAwait(false);
        Assert.That((this.Event.State, this.Settings.HatcheryClosedUntilUtc), Is.EqualTo((RaklionState.Notify4, end)));
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That((this.Event.State, this.Settings.HatcheryClosedUntilUtc), Is.EqualTo((RaklionState.End, (DateTime?)null)));
        Assert.That((await this.GetStoredAsync().ConfigureAwait(false)).ToJsonString(), Is.EqualTo("""{"IronKnightStabChance":5,"HatcheryClosedUntilUtc":null}"""));
    }

    /// <summary>It's only told when the time couldn't be stored. The event goes on.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FailureIsToldAsync()
    {
        this.World.Logger.Messages.Clear();
        await RaklionContext.SaveClosedTimeAsync(this.World, this.Settings, this.Now).ConfigureAwait(false);
        Assert.That(this.World.Logger.Messages, Is.Empty);

        this._known.TypeId = Guid.NewGuid();
        await RaklionContext.SaveClosedTimeAsync(this.World, this.Settings, null).ConfigureAwait(false);
        Assert.That(this.World.Logger.Messages.Single(), Does.Contain("hatchery of Raklion"));
        Assert.That(this.Settings.HatcheryClosedUntilUtc, Is.Null);
    }

    /// <summary>Without stored settings, the ones of the running event are stored together with the time.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NothingWasStoredAsync()
    {
        await this.ChangeStoredAsync(null).ConfigureAwait(false);
        this.Settings.HatcheryOpenDelay = TimeSpan.FromHours(3);
        await this.WinAsync().ConfigureAwait(false);
        var stored = (await this.GetStoredAsync().ConfigureAwait(false)).Deserialize<RaklionEventDefinition>()!;
        Assert.That((stored.HatcheryClosedUntilUtc, stored.HatcheryOpenDelay, stored.HatcheryClosedUntilUtc?.Kind), Is.EqualTo((this.Now + TimeSpan.FromHours(3), TimeSpan.FromHours(3), DateTimeKind.Utc)));
    }

    /// <summary>The time of another game server stays when it's later, so that they don't overwrite each other all the time.</summary>
    /// <param name="hours">The difference.</param>
    /// <param name="stays">Whether the other one stays.</param>
    /// <returns>The task.</returns>
    [TestCase(1, true)]
    [TestCase(-1, false)]
    public async Task OtherServerAsync(int hours, bool stays)
    {
        await this.WinAsync().ConfigureAwait(false);
        var end = this.Now + TimeSpan.FromHours(12);
        var other = end + TimeSpan.FromHours(hours);
        this.Settings.HatcheryClosedUntilUtc = other;
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That(this.Settings.HatcheryClosedUntilUtc, Is.EqualTo(stays ? other : end));
        await this.UpdateAsync((12 * 3600) - 1).ConfigureAwait(false);
        Assert.That((this.Event.State, this.Settings.HatcheryClosedUntilUtc), Is.EqualTo((RaklionState.End, stays ? other : (DateTime?)null)));
        await this.UpdateAsync(3599).ConfigureAwait(false);
        Assert.That((this.Event.CanEnterHatchery, this.Settings.HatcheryClosedUntilUtc), Is.EqualTo((true, stays ? other : (DateTime?)null)));
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That(this.Settings.HatcheryClosedUntilUtc, Is.Null);
    }

    /// <summary>A time which another server stores after the start doesn't close this hatchery.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OtherServerClosesOnlyItsOwnAsync()
    {
        await this.UpdateAsync().ConfigureAwait(false);
        this.Settings.HatcheryClosedUntilUtc = this.Now + TimeSpan.FromHours(1);
        await this.ComeAsync().ConfigureAwait(false);
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That((this.Event.State, this.Event.CanEnterHatchery, this.Settings.HatcheryClosedUntilUtc), Is.EqualTo((RaklionState.Idle, true, this.Now + TimeSpan.FromSeconds(3599))));
    }

    /// <summary>After a start before the end, nobody gets in. Whoever is there is brought out, and then the event begins as usual.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StartBeforeTheEndAsync()
    {
        this.Settings.HatcheryClosedUntilUtc = this.Now + TimeSpan.FromHours(1);
        var visitor = await this.EnterAsync("Visitor").ConfigureAwait(false);
        var views = (PlayerViews)visitor.ViewPlugIns;
        for (var i = 0; i < 2; i++)
        {
            views.TakeLog();
            Assert.That(await this.IsRefusedAsync(visitor).ConfigureAwait(false), Is.True);
            Assert.That(views.TakeLog(), Is.EqualTo(new[] { $"BlueNormal: {PlayerMessage.RaklionHatcheryIsClosed}", $"BlueNormal: {string.Format(System.Globalization.CultureInfo.InvariantCulture, PlayerMessage.RaklionHatcheryOpensIn, RaklionContext.GetText(TimeSpan.FromHours(1)))}" }));
            await this.UpdateAsync().ConfigureAwait(false);
        }

        // For example, who has left the game there.
        var (player, _) = await this.ComeAsync().ConfigureAwait(false);
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That((this.Event.State, this.Event.SelupanState, this.Event.CanEnterHatchery, this.Event.RemainingTime.TotalSeconds), Is.EqualTo((RaklionState.Notify4, SelupanState.None, false, 3599)));
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That(player.CurrentMap!.Definition.Number, Is.EqualTo(57));
        await this.UpdateAsync(3598).ConfigureAwait(false);
        Assert.That((this.Event.State, await this.IsRefusedAsync(visitor).ConfigureAwait(false)), Is.EqualTo((RaklionState.Notify4, true)));
        await this.UpdateAsync(1).ConfigureAwait(false);
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That((this.Event.CanEnterHatchery, this.Settings.HatcheryClosedUntilUtc, await this.IsRefusedAsync(visitor).ConfigureAwait(false)), Is.EqualTo((true, (DateTime?)null, false)));
        Assert.That((await this.GetStoredAsync().ConfigureAwait(false))["HatcheryClosedUntilUtc"], Is.Null);
    }

    /// <summary>An end which is over doesn't matter any more, whether the event is there already or not.</summary>
    /// <param name="seconds">The end, seen from the start.</param>
    /// <returns>The task.</returns>
    [TestCase(0)]
    [TestCase(-60)]
    public async Task StartAfterTheEndAsync(int seconds)
    {
        this.Settings.HatcheryClosedUntilUtc = this.Now + TimeSpan.FromSeconds(seconds);
        var visitor = await this.EnterAsync("Visitor").ConfigureAwait(false);
        Assert.That(await this.IsRefusedAsync(visitor).ConfigureAwait(false), Is.False);
        await this.ComeAsync().ConfigureAwait(false);
        await this.UpdateAsync().ConfigureAwait(false);
        Assert.That((this.Event.State, this.Event.CanEnterHatchery, this.Settings.HatcheryClosedUntilUtc), Is.EqualTo((RaklionState.Idle, true, (DateTime?)null)));
    }

    /// <summary>The command of a game master opens the hatchery, although nobody has been there since the start.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ForcedAfterTheStartAsync()
    {
        this.Settings.HatcheryClosedUntilUtc = this.Now + TimeSpan.FromHours(1);
        var visitor = await this.EnterAsync("Visitor").ConfigureAwait(false);
        await this.UpdateAsync().ConfigureAwait(false);
        this.PlugIn.ForceStart();
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That((await this.IsRefusedAsync(visitor).ConfigureAwait(false), this.Settings.HatcheryClosedUntilUtc), Is.EqualTo((false, (DateTime?)null)));
        await this.ComeAsync().ConfigureAwait(false);
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That(this.Event.State, Is.EqualTo(RaklionState.Idle));
    }

    /// <summary>When the time can't be stored, the running event goes on.</summary>
    /// <param name="settings">What is stored.</param>
    /// <returns>The task.</returns>
    [TestCase("[")]
    [TestCase("[]")]
    [TestCase(null)]
    public async Task CannotBeStoredAsync(string? settings)
    {
        if (settings is null)
        {
            this.World.Configuration.PlugInConfigurations.Clear();
        }

        await this.ChangeStoredAsync(settings).ConfigureAwait(false);
        await this.WinAsync().ConfigureAwait(false);
        Assert.That((this.Event.State, this.Settings.HatcheryClosedUntilUtc), Is.EqualTo((RaklionState.Notify4, this.Now + TimeSpan.FromHours(12))));
        await this.UpdateAsync(12 * 3600).ConfigureAwait(false);
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That(this.Event.State, Is.EqualTo(RaklionState.Idle));
        Assert.That(this._known.CustomConfiguration, Is.EqualTo(settings));
    }

    /// <summary>A time which can't be read is no time, and the other settings can still be read.</summary>
    /// <param name="json">The stored value.</param>
    /// <param name="expected">The time.</param>
    [TestCase("\"2026-12-25T08:00:00.1234567Z\"", "2026-12-25T08:00:00.1234567Z")]
    [TestCase("\"2026-12-25T19:00:00+11:00\"", "2026-12-25T08:00:00.0000000Z")]
    [TestCase("\"2026-12-25T08:00:00\"", "2026-12-25T08:00:00.0000000Z")]
    [TestCase("\"soon\"", null)]
    [TestCase("\"\"", null)]
    [TestCase("5", null)]
    [TestCase("{\"a\":[1]}", null)]
    [TestCase("null", null)]
    public void StoredTimes(string json, string? expected)
    {
        var settings = JsonSerializer.Deserialize<RaklionEventDefinition>($$"""{"HatcheryClosedUntilUtc":{{json}},"IronKnightStabChance":77}""")!;
        Assert.That((settings.HatcheryClosedUntilUtc?.ToString("O"), settings.IronKnightStabChance), Is.EqualTo((expected, 77)));
        Assert.That(JsonSerializer.SerializeToNode(settings)!["HatcheryClosedUntilUtc"]?.GetValue<string>(), Is.EqualTo(expected));
    }

    private async Task WinAsync()
    {
        var (player, _) = await this.ComeAsync().ConfigureAwait(false);
        await this.UpdateAsync().ConfigureAwait(false);
        foreach (var number in new[] { Egg, Selupan })
        {
            foreach (var monster in player.CurrentMap!.GetObjects().OfType<AttackableNpcBase>().Where(x => x.Definition.Number == number).ToList())
            {
                await KillAsync(monster, player).ConfigureAwait(false);
            }

            await this.UpdateAsync(number == Egg ? 5 : 0).ConfigureAwait(false);
        }

        Assert.That(this.Event.State, Is.EqualTo(RaklionState.Notify4));
    }

    private async Task<bool> IsRefusedAsync(Player player)
    {
        var args = new WarpGateEnteringArgs(player, new Model.ExitGate { Id = Guid.NewGuid(), Map = this.EventMap, X1 = 20, X2 = 20, Y1 = 20, Y2 = 20 });
        await this.PlugIn.WarpGateEnteringAsync(args).ConfigureAwait(false);
        return args.Cancel;
    }

    private async Task ChangeStoredAsync(string? json, bool isNew = false)
    {
        this._known.CustomConfiguration = json;
        using var context = this.World.PersistenceContextProvider.CreateNewContext();
        var row = isNew ? context.CreateNew<PlugInConfiguration>() : await context.GetByIdAsync<PlugInConfiguration>(this._known.Id).ConfigureAwait(false);
        if (isNew)
        {
            ((Model.PlugInConfiguration)row!).Id = this._known.Id;
        }

        row!.CustomConfiguration = json;
        await context.SaveChangesAsync().ConfigureAwait(false);
    }

    private async Task<JsonObject> GetStoredAsync()
    {
        using var context = this.World.PersistenceContextProvider.CreateNewContext();
        return JsonNode.Parse((await context.GetByIdAsync<PlugInConfiguration>(this._known.Id).ConfigureAwait(false))!.CustomConfiguration!)!.AsObject();
    }
}

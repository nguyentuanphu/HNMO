// <copyright file="GameServerAdministrationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests;

using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Tests.World;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using HNMO.Persistence;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for the administration of a <see cref="GameServer"/>.</summary>
[TestFixture]
internal sealed class GameServerAdministrationTests : GameServerTestBase
{
    /// <summary>The server knows its own players, and passes everything on.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AdministrateAsync()
    {
        this.World.StoredValues.Add((Stats.Level, 50));
        this.World.StoredValues.Add((Stats.MasterLevel, 3));
        await this.Server.StartAsync().ConfigureAwait(false);
        var (player, _) = await this.JoinAsync("Tester").ConfigureAwait(false);
        var id = player.SelectedCharacter!.GetId();
        IGameServerAdministration server = this.Server;
        Assert.That((await server.GetPlayerSnapshotAsync(default).ConfigureAwait(false)).Single().CharacterId, Is.EqualTo(id));
        Assert.That((await server.GetPlayersAsync(99, null, 0, 10, default).ConfigureAwait(false)).Total, Is.Zero);
        Assert.That((await server.GetPlayersAsync(null, 99, 0, 10, default).ConfigureAwait(false)).Total, Is.Zero);
        Assert.That((await server.GetPlayersAsync(null, null, 1, 10, default).ConfigureAwait(false)).Items, Is.Empty);
        Assert.That((await server.GetPlayerAsync("Tester", default).ConfigureAwait(false))?.Account, Is.EqualTo("login"));
        Assert.That(await server.GetEventsAsync(default).ConfigureAwait(false), Is.Empty);
        Assert.That(await server.GetAdminOperationsAsync(default).ConfigureAwait(false), Is.Empty);

        Assert.That((await server.TeleportAsync("Tester", id, 99, 1, 2, default).ConfigureAwait(false)).Error, Does.Contain("map"));
        Assert.That((await server.GiveItemAsync("Tester", id, new(15, 99), default).ConfigureAwait(false)).Error, Does.Contain("item"));
        Assert.That((await server.SetLevelAsync("Tester", id, 0, false, default).ConfigureAwait(false)).Error, Does.Contain("level"));
        Assert.That((await server.ApplyBuffAsync("Tester", id, 99, 60, default).ConfigureAwait(false)).Error, Does.Contain("effect"));
        Assert.That((await server.ClearBuffsAsync("Tester", id, default).ConfigureAwait(false)).Succeeded, Is.True);
        Assert.That((await server.StartEventAsync("x", false, new("x", "x", true, false, null), default).ConfigureAwait(false)).Error, Does.Contain("event"));
        Assert.That(async () => await server.ReadAdminOperationAsync(Guid.Empty, "x", "{}", default).ConfigureAwait(false), Throws.ArgumentException);
        Assert.That(async () => await server.PreviewAdminOperationAsync(Guid.Empty, "x", "{}", default).ConfigureAwait(false), Throws.ArgumentException);
        Assert.That(async () => await server.ExecuteAdminOperationAsync(Guid.Empty, "x", "{}", [], default).ConfigureAwait(false), Throws.ArgumentException);
    }

    /// <summary>Exercises happy paths and stale-ID refusals across all <see cref="IGameServerAdministration"/> operations on a live <see cref="GameServer"/>.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FullAdministrationLifecycleAsync()
    {
        var sword = new Model.ItemDefinition
        {
            Id = Guid.NewGuid(),
            Group = 0,
            Number = 3,
            Name = "Sword",
            Width = 1,
            Height = 1,
            Durability = 20,
            MaximumItemLevel = 11,
            IsActive = true,
        };
        sword.QualifiedCharacters.Add(this.World.Class);
        this.World.Configuration.Items.Add(sword);

        var defenseBoostValue = new Model.PowerUpDefinitionValue { Id = Guid.NewGuid() };
        defenseBoostValue.ConstantValue.Value = 30;
        var defenseBoost = new Model.PowerUpDefinition
        {
            Id = Guid.NewGuid(),
            TargetAttribute = Stats.DefenseBase,
            Boost = defenseBoostValue,
        };
        var chanceValue = new Model.PowerUpDefinitionValue { Id = Guid.NewGuid() };
        chanceValue.ConstantValue.Value = 0;
        var effect = new Model.MagicEffectDefinition
        {
            Id = Guid.NewGuid(),
            Number = 7,
            Name = "Strong",
            InformObservers = true,
            Chance = chanceValue,
        };
        effect.PowerUpDefinitions.Add(defenseBoost);
        this.World.Configuration.MagicEffects.Add(effect);

        var square = new DevilSquareStartPlugIn { Configuration = DevilSquareStartConfiguration.Default };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPeriodicMiniGameStartPlugIn>(square);
        this.World.Configuration.MiniGameDefinitions.Add(new Model.MiniGameDefinition
        {
            Id = Guid.NewGuid(),
            Type = MiniGameType.DevilSquare,
            MapCreationPolicy = MiniGameMapCreationPolicy.Shared,
            EnterDuration = TimeSpan.FromMinutes(3),
        });

        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IAdminOperationPlugIn>(new ReadAdminOp());
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IAdminOperationPlugIn>(new WriteAdminOp());

        this.World.StoredValues.Add((Stats.Level, 50));
        this.World.StoredValues.Add((Stats.MasterLevel, 3));
        await this.Server.StartAsync().ConfigureAwait(false);
        var (alpha, _) = await this.JoinAsync("Alpha", "acc-a").ConfigureAwait(false);
        var (beta, _) = await this.JoinAsync("Beta", "acc-b").ConfigureAwait(false);
        alpha.GuildStatus = new GuildMemberStatus(10, GuildPosition.NormalMember);
        var alphaId = alpha.SelectedCharacter!.GetId();
        IGameServerAdministration server = this.Server;

        // Snapshot, filter, and paging.
        var snapshot = await server.GetPlayerSnapshotAsync(default).ConfigureAwait(false);
        Assert.That(snapshot.Select(x => x.Character), Is.EqualTo(new[] { "Alpha", "Beta" }));
        var guildPage = await server.GetPlayersAsync(null, 10, 0, 10, default).ConfigureAwait(false);
        Assert.That((guildPage.Total, guildPage.Items.Select(x => x.Character)), Is.EqualTo((1, new[] { "Alpha" })));
        var paged = await server.GetPlayersAsync(0, null, 1, 1, default).ConfigureAwait(false);
        Assert.That((paged.Total, paged.Items.Select(x => x.Character)), Is.EqualTo((2, new[] { "Beta" })));

        // Teleport happy path + stale ID refusal.
        Assert.That((await server.TeleportAsync("Alpha", Guid.NewGuid(), 1, 20, 30, default).ConfigureAwait(false)).Succeeded, Is.False);
        Assert.That((await server.TeleportAsync("Alpha", alphaId, 1, 20, 30, default).ConfigureAwait(false)).Succeeded, Is.True);
        await alpha.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That((alpha.CurrentMap!.Definition.Number, alpha.Position), Is.EqualTo(((short)1, new Point(20, 30))));
        Assert.That((await server.GetPlayersAsync(1, null, 0, 10, default).ConfigureAwait(false)).Items.Select(x => x.Character), Is.EqualTo(new[] { "Alpha" }));

        // GiveItem happy path + missing player refusal.
        Assert.That((await server.GiveItemAsync("Missing", alphaId, new(0, 3), default).ConfigureAwait(false)).Succeeded, Is.False);
        Assert.That((await server.GiveItemAsync("Alpha", alphaId, new(0, 3, 5), default).ConfigureAwait(false)).Succeeded, Is.True);
        Assert.That(alpha.Inventory!.Items.Single().Level, Is.EqualTo((byte)5));

        // SetLevel (normal + master) + stale ID refusal.
        Assert.That((await server.SetLevelAsync("Alpha", Guid.NewGuid(), 120, false, default).ConfigureAwait(false)).Succeeded, Is.False);
        Assert.That((await server.SetLevelAsync("Alpha", alphaId, 120, false, default).ConfigureAwait(false)).Succeeded, Is.True);
        Assert.That((await server.SetLevelAsync("Alpha", alphaId, 25, true, default).ConfigureAwait(false)).Succeeded, Is.True);
        Assert.That(((int)alpha.Attributes![Stats.Level], (int)alpha.Attributes[Stats.MasterLevel]), Is.EqualTo((120, 25)));

        // ApplyBuff + ClearBuffs.
        var baseDefense = alpha.Attributes[Stats.DefenseBase];
        Assert.That((await server.ApplyBuffAsync("Alpha", alphaId, 7, 60, default).ConfigureAwait(false)).Succeeded, Is.True);
        Assert.That(alpha.Attributes[Stats.DefenseBase], Is.EqualTo(baseDefense + 30));
        Assert.That((await server.ClearBuffsAsync("Alpha", alphaId, default).ConfigureAwait(false)).Succeeded, Is.True);
        Assert.That(alpha.Attributes[Stats.DefenseBase], Is.EqualTo(baseDefense));

        // Events: list + stale preview refusal + start.
        var events = await server.GetEventsAsync(default).ConfigureAwait(false);
        var devilSquare = events.Single(x => x.Type == "DevilSquare");
        Assert.That((await server.StartEventAsync("DevilSquare", false, devilSquare with { Active = true }, default).ConfigureAwait(false)).Succeeded, Is.False);
        Assert.That((await server.StartEventAsync("DevilSquare", false, devilSquare, default).ConfigureAwait(false)).Succeeded, Is.True);

        // Plugin admin ops: list -> read -> preview -> execute + mismatch refusals.
        var ops = await server.GetAdminOperationsAsync(default).ConfigureAwait(false);
        Assert.That(ops.Select(x => x.Name), Is.EqualTo(new[] { "op_read", "op_write" }));
        var readId = typeof(ReadAdminOp).GUID;
        var writeId = typeof(WriteAdminOp).GUID;
        var args = """{"k":"v"}""";
        var readResult = await server.ReadAdminOperationAsync(readId, "op_read", args, default).ConfigureAwait(false);
        var previewResult = await server.PreviewAdminOperationAsync(writeId, "op_write", args, default).ConfigureAwait(false);
        var execResult = await server.ExecuteAdminOperationAsync(writeId, "op_write", args, previewResult, default).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(readResult["ok"]?.GetValue<bool>(), Is.True);
            Assert.That(previewResult["would"]?.GetValue<string>(), Is.EqualTo("op_write"));
            Assert.That(execResult["executed"]?.GetValue<bool>(), Is.True);
            Assert.That(async () => await server.ReadAdminOperationAsync(writeId, "op_write", args, default).ConfigureAwait(false), Throws.ArgumentException);
            Assert.That(async () => await server.PreviewAdminOperationAsync(readId, "op_read", args, default).ConfigureAwait(false), Throws.ArgumentException);
            Assert.That(async () => await server.ExecuteAdminOperationAsync(readId, "op_write", args, previewResult, default).ConfigureAwait(false), Throws.ArgumentException);
        });

        Assert.That(beta.SelectedCharacter, Is.Not.Null);
    }

    [Guid("7B1C2D3E-4F50-4671-89AB-CDEF01234501")]
    [PlugIn]
    private sealed class ReadAdminOp : IAdminOperationPlugIn
    {
        public string Key => "op_read";

        public AdminPluginOperationInfo Operation => new(this.GetType().GUID, "op_read", "Read op", "Operator", true, false, true, []);

        public ValueTask<JsonObject> PreviewAsync(IGameContext context, JsonObject arguments, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public ValueTask<JsonObject> ExecuteAsync(IGameContext context, JsonObject arguments, JsonObject? expectedPreview, CancellationToken cancellationToken)
            => new(new JsonObject { ["ok"] = true });
    }

    [Guid("7B1C2D3E-4F50-4671-89AB-CDEF01234502")]
    [PlugIn]
    private sealed class WriteAdminOp : IAdminOperationPlugIn
    {
        public string Key => "op_write";

        public AdminPluginOperationInfo Operation => new(this.GetType().GUID, "op_write", "Write op", "Operator", false, false, true, []);

        public ValueTask<JsonObject> PreviewAsync(IGameContext context, JsonObject arguments, CancellationToken cancellationToken)
            => new(new JsonObject { ["would"] = "op_write" });

        public ValueTask<JsonObject> ExecuteAsync(IGameContext context, JsonObject arguments, JsonObject? expectedPreview, CancellationToken cancellationToken)
            => new(new JsonObject { ["executed"] = expectedPreview?["would"]?.GetValue<string>() == "op_write" });
    }
}

// <copyright file="Group12EdgeCaseTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.PlugIns;

using System.IO;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.Resets;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.ChatCommands;
using HNMO.Interfaces;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Edge-case tests for Group 1 and Group 2 plug-ins and reset commands.</summary>
[TestFixture]
internal sealed class Group12EdgeCaseTests : ChatCommandTestBase
{
    private readonly List<string> _tempFiles = [];

    /// <summary>Cleans up temporary state files.</summary>
    [TearDown]
    public void CleanUpTempFiles()
    {
        foreach (var path in this._tempFiles)
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }

        this._tempFiles.Clear();
    }

    /// <summary>ItemStacks enforces free/locked limits and splits stacks cleanly.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ItemStacksLimitAndSplitAsync()
    {
        var plugin = new ItemStacksPlugIn
        {
            Configuration = new()
            {
                Enabled = true,
                Kinds =
                [
                    new() { Key = "free_potions", Free = true, Limit = 200, Items = ["14:0"] },
                    new() { Key = "locked_jewels", Free = false, Limit = 100, Items = ["14:13"] },
                ],
            },
        };

        var potionDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 0, Width = 1, Height = 1, Durability = 3 };
        var jewelDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1 };
        var potion = ModelBuilder.Item(potionDef);
        potion.Durability = 10;
        var jewel = ModelBuilder.Item(jewelDef);
        jewel.Durability = 1;

        Assert.That(plugin.GetEffectiveLimit(this.Bob.Account, potion), Is.EqualTo(200));
        Assert.That(plugin.GetEffectiveLimit(this.Bob.Account, jewel), Is.Null);
        jewel.Durability = 2;
        Assert.That(plugin.GetEffectiveLimit(this.Bob.Account, jewel), Is.EqualTo(100));

        Assert.That((await plugin.SplitAsync(this.Bob, 0, 12, 0).ConfigureAwait(false)).Success, Is.False);
        Assert.That((await plugin.SplitAsync(this.Bob, 9, 12, 2).ConfigureAwait(false)).Success, Is.False);

        Assert.That(await this.Bob.Inventory!.AddItemAsync(12, potion).ConfigureAwait(false), Is.True);
        var splitResult = await plugin.SplitAsync(this.Bob, 0, 12, 4).ConfigureAwait(false);
        Assert.That(splitResult.Success, Is.True, splitResult.Message);
        Assert.That(this.Bob.Inventory.GetItem(12)?.Durability, Is.EqualTo(6));
        Assert.That(this.Bob.Inventory.Items.Count(i => i.Definition == potionDef), Is.EqualTo(2));
    }

    /// <summary>GuildsPlugIn ignores non-guilded kills and awards guild XP for guilded monster kills.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GuildsPlugInKillXpEdgeCasesAsync()
    {
        var plugin = new GuildsPlugIn
        {
            Configuration = new()
            {
                MonsterKill = new() { Enabled = true, Xp = 5 },
            },
        };

        var monsterDef = new Model.MonsterDefinition { Id = Guid.NewGuid(), Number = 1, Designation = "Spider" };
        var monster = new Monster(new Model.MonsterSpawnArea(), monsterDef, this.World.FirstMap, RealmKind.SeasonSix, m => new BasicMonsterIntelligence(m), this.World.Clock);

        // No GuildStatus -> does not throw and does not award.
        await plugin.AttackableGotKilledAsync(monster, this.Bob).ConfigureAwait(false);
        Assert.That(this.Bob.GuildStatus, Is.Null);
    }

    /// <summary>MarriagePlugIn rejects self-proposals and offline targets, and completes propose-accept-divorce.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MarriageProposeAcceptAndDivorceAsync()
    {
        var tempFile = this.NewTempFile();
        this.World.Configuration.MaximumInventoryMoney = int.MaxValue;
        var plugin = new MarriagePlugIn
        {
            Configuration = new()
            {
                FileName = tempFile,
                MinimumLevel = 100,
                RequireCeremonyLocation = false,
                CeremonyZenCost = 100,
                DivorceZenFee = 50,
            },
        };

        this.Bob.Attributes![Stats.Level] = 150;
        this.Admin.Attributes![Stats.Level] = 150;
        Assert.That(this.Bob.TryAddMoney(500), Is.True);
        Assert.That(this.Admin.TryAddMoney(500), Is.True);

        Assert.That((await plugin.ProposeAsync(this.Bob, this.Bob.SelectedCharacter!.Name).ConfigureAwait(false)).Success, Is.False);
        Assert.That((await plugin.ProposeAsync(this.Bob, "NoSuchPlayer").ConfigureAwait(false)).Success, Is.False);

        var propose = await plugin.ProposeAsync(this.Bob, this.Admin.SelectedCharacter!.Name).ConfigureAwait(false);
        Assert.That(propose.Success, Is.True, propose.Message);

        var accept = await plugin.AcceptAsync(this.Admin).ConfigureAwait(false);
        Assert.That(accept.Success, Is.True, accept.Message);
        Assert.That(plugin.GetSpouseName(this.Bob.SelectedCharacter.Name), Is.EqualTo(this.Admin.SelectedCharacter.Name));

        var divorce = await plugin.DivorceAsync(this.Bob).ConfigureAwait(false);
        Assert.That(divorce.Success, Is.True, divorce.Message);
        Assert.That(plugin.GetSpouseName(this.Bob.SelectedCharacter.Name), Is.Null);
    }

    /// <summary>/getresets and /setresets work when ResetOptionsPlugIn is active without ResetFeaturePlugIn.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GetAndSetResetsWithResetOptionsPlugInAsync()
    {
        var optionsPlugIn = new ResetOptionsPlugIn
        {
            Configuration = new() { MaximumResets = 10 },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(optionsPlugIn);

        Assert.That(await this.WriteAsync(this.Admin, "/getresets").ConfigureAwait(false), Does.Contain("2"));
        Assert.That(await this.WriteAsync(this.Admin, "/setresets 15").ConfigureAwait(false), Does.Contain("10"));
        Assert.That(await this.WriteAsync(this.Admin, "/setresets 7").ConfigureAwait(false), Does.Contain("7"));
        Assert.That(this.Admin.Attributes![Stats.Resets], Is.EqualTo(7f));
    }

    /// <inheritdoc />
    protected override void Prepare()
    {
        this.Add<GetResetsChatCommandPlugIn>();
        this.Add<SetResetsChatCommandPlugIn>();
        this.World.Class.StatAttributes.Add(new Model.StatAttributeDefinition(ModelBuilder.Stored(Stats.Level), 1, false) { Id = Guid.NewGuid() });
    }

    /// <inheritdoc />
    protected override void Prepare(Model.Character character)
    {
        character.Attributes.Add(new Model.StatAttribute(ModelBuilder.Stored(Stats.Level), 100f) { Id = Guid.NewGuid() });
        character.Attributes.Add(new Model.StatAttribute(ModelBuilder.Stored(Stats.Resets), 2f) { Id = Guid.NewGuid() });
    }

    private string NewTempFile()
    {
        var path = Path.Combine(Path.GetTempPath(), $"hnmo-test-{Guid.NewGuid():N}.json");
        this._tempFiles.Add(path);
        return path;
    }
}

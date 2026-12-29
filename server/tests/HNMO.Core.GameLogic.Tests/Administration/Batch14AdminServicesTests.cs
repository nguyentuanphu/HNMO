// <copyright file="Batch14AdminServicesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Administration;

using System.Text.Json.Nodes;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.Social;
using HNMO.GameLogic.Tests.World;
using HNMO.Interfaces;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Null-safety and deterministic validation tests for Batch #14 administration services.</summary>
[TestFixture]
internal sealed class Batch14AdminServicesTests : MiniGameRunTestBase
{
    private GameServerAdministration _administration = null!;

    /// <summary>Creates the game server administration wrapper for each test.</summary>
    [SetUp]
    public void SetUpAdmin()
    {
        this._administration = new(this.Game);
    }

    /// <summary>Clamps negative paging values and rejects null/whitespace lookup or operation inputs deterministically.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GameServerAdministrationHandlesNullAndBoundaryInputsAsync()
    {
        await this.EnterAsync("Alice").ConfigureAwait(false);

        var negOffset = await this._administration.GetPlayersAsync(null, null, -5, 10, default).ConfigureAwait(false);
        Assert.That((negOffset.Items.Count, negOffset.Total), Is.EqualTo((1, 1)));

        var negLimit = await this._administration.GetPlayersAsync(null, null, 0, -3, default).ConfigureAwait(false);
        Assert.That((negLimit.Items.Count, negLimit.Total), Is.EqualTo((0, 1)));

        Assert.That(await this._administration.GetPlayerAsync("   ", default).ConfigureAwait(false), Is.Null);
        Assert.That(await this._administration.SetLevelAsync("   ", Guid.NewGuid(), 10, false, default).ConfigureAwait(false), Is.EqualTo(new GameServerAdminResult(false, "The character isn't in the game.")));

        var missingEvent = await this._administration.StartEventAsync(null!, false, new("DevilSquare", string.Empty, true, false, null), default).ConfigureAwait(false);
        Assert.That(missingEvent, Is.EqualTo(new GameServerAdminResult(false, "The event doesn't exist.")));

        Assert.ThrowsAsync<ArgumentException>(async () => await this._administration.ReadAdminOperationAsync(Guid.NewGuid(), " ", "{}", default).ConfigureAwait(false));
        Assert.ThrowsAsync<ArgumentException>(async () => await this._administration.ReadAdminOperationAsync(Guid.NewGuid(), "op", null!, default).ConfigureAwait(false));
        Assert.ThrowsAsync<ArgumentException>(async () => await this._administration.PreviewAdminOperationAsync(Guid.NewGuid(), "op", "   ", default).ConfigureAwait(false));
    }

    /// <summary>Public entry points reject null references with <see cref="ArgumentNullException"/>.</summary>
    [Test]
    public void GameMasterHelpersRejectNullArguments()
    {
        var def = ModelBuilder.Definition(0, 1);
        var spec = new ItemSpecification(0, 1);

        Assert.ThrowsAsync<ArgumentNullException>(async () => await GameMasterActions.SetLevelAsync(null!, 1, false).ConfigureAwait(false));
        Assert.ThrowsAsync<ArgumentNullException>(async () => await GameMasterActions.TeleportAsync(null!, 0, 10, 10).ConfigureAwait(false));
        Assert.ThrowsAsync<ArgumentNullException>(async () => await GameMasterActions.GiveItemAsync(null!, spec).ConfigureAwait(false));
        Assert.ThrowsAsync<ArgumentNullException>(async () => await GameMasterActions.ApplyBuffAsync(null!, 1, 60).ConfigureAwait(false));
        Assert.ThrowsAsync<ArgumentNullException>(async () => await GameMasterActions.ClearBuffsAsync(null!).ConfigureAwait(false));

        Assert.ThrowsAsync<ArgumentNullException>(async () => await GameMasterEventActions.StartAsync(null!, MiniGameType.DevilSquare, false, default).ConfigureAwait(false));

        Assert.Throws<ArgumentNullException>(() => GameMasterItemFactory.IsValid(null!, spec));
        Assert.Throws<ArgumentNullException>(() => GameMasterItemFactory.IsValid(def, null!));
        Assert.Throws<ArgumentNullException>(() => GameMasterItemFactory.CreateItem(null!, spec));
        Assert.Throws<ArgumentNullException>(() => GameMasterItemFactory.CreateItem(def, null!));
    }

    /// <summary>GiveItemAsync rejects a null item specification with <see cref="ArgumentNullException"/>.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GiveItemAsyncRejectsNullSpecificationAsync()
    {
        var player = await this.EnterAsync("Alice").ConfigureAwait(false);
        Assert.ThrowsAsync<ArgumentNullException>(async () => await GameMasterActions.GiveItemAsync(player, null!).ConfigureAwait(false));
    }

    /// <summary>Cash Shop coin grant plug-in rejects wrong JSON value types with <see cref="ArgumentException"/>.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CashShopCoinGrantsRejectsMismatchedJsonTypesAsync()
    {
        var player = await this.EnterAsync("Alice").ConfigureAwait(false);
        var plugIn = new CashShopCoinGrantsAdminOperationPlugIn();

        Assert.ThrowsAsync<ArgumentException>(async () =>
            await plugIn.PreviewAsync(this.Game, new JsonObject { ["loginName"] = 123 }, CancellationToken.None).ConfigureAwait(false));
        Assert.ThrowsAsync<ArgumentException>(async () =>
            await plugIn.PreviewAsync(this.Game, new JsonObject { ["loginName"] = true }, CancellationToken.None).ConfigureAwait(false));

        var validArgs = new JsonObject { ["loginName"] = player.Account!.LoginName };
        Assert.ThrowsAsync<ArgumentException>(async () =>
            await plugIn.ExecuteAsync(this.Game, validArgs, new JsonObject { ["loginName"] = 456 }, CancellationToken.None).ConfigureAwait(false));
    }

    /// <summary>High-ID skill admin plug-in rejects wrong JSON value types with <see cref="ArgumentException"/>.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task HnmoSkillsAdminPlugInRejectsMismatchedJsonTypesAsync()
    {
        var player = await this.EnterAsync("Alice").ConfigureAwait(false);
        var skill = new Model.Skill { Id = Guid.NewGuid(), Number = 700, Name = "TestSkill" };
        skill.QualifiedCharacters.Add(player.SelectedCharacter!.CharacterClass!);
        this.World.Configuration.Skills.Add(skill);

        var plugIn = new HnmoSkillsAdminOperationPlugIn();
        var validId = player.SelectedCharacter.Id.ToString();

        Assert.ThrowsAsync<ArgumentException>(async () =>
            await plugIn.PreviewAsync(this.Game, new JsonObject { ["characterName"] = 999, ["characterId"] = validId, ["skillNumber"] = 700, ["learn"] = true }, CancellationToken.None).ConfigureAwait(false));
        Assert.ThrowsAsync<ArgumentException>(async () =>
            await plugIn.PreviewAsync(this.Game, new JsonObject { ["characterName"] = "Alice", ["characterId"] = 123, ["skillNumber"] = 700, ["learn"] = true }, CancellationToken.None).ConfigureAwait(false));
        Assert.ThrowsAsync<ArgumentException>(async () =>
            await plugIn.PreviewAsync(this.Game, new JsonObject { ["characterName"] = "Alice", ["characterId"] = validId, ["skillNumber"] = 700, ["learn"] = "yes" }, CancellationToken.None).ConfigureAwait(false));

        var validArgs = new JsonObject { ["characterName"] = "Alice", ["characterId"] = validId, ["skillNumber"] = 700, ["learn"] = true };
        Assert.ThrowsAsync<ArgumentException>(async () =>
            await plugIn.ExecuteAsync(this.Game, validArgs, new JsonObject { ["before"] = "false", ["skillNumber"] = 700 }, CancellationToken.None).ConfigureAwait(false));
    }
}

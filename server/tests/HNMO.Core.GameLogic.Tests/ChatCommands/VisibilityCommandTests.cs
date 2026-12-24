// <copyright file="VisibilityCommandTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.ChatCommands;

using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.Tests.Players;

/// <summary>Tests for hiding, and for the look of a monster.</summary>
[TestFixture]
internal sealed class VisibilityCommandTests : ChatCommandTestBase
{
    /// <summary>A hidden game master disappears for the others, but still sees them.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task HideAsync()
    {
        this.AddCommands();
        Assert.That(await this.WriteAsync(this.Admin, "/hide").ConfigureAwait(false), Is.Empty);
        Assert.That((this.Admin.IsInvisible, All(this.Bob), All(this.Admin)), Is.EqualTo((true, "1 gone", string.Empty)));
        Assert.That(this.Admin.Attributes![Stats.IsInvisible], Is.EqualTo(1));
        await this.WriteAsync(this.Admin, "/hide").ConfigureAwait(false);
        Assert.That(All(this.Bob), Is.Empty);

        await this.Admin.MoveAsync(new(103, 103)).ConfigureAwait(false);
        Assert.That((All(this.Admin), All(this.Bob)), Is.EqualTo(("me Instant 103/103", string.Empty)));
        await this.Bob.MoveAsync(new(104, 104)).ConfigureAwait(false);
        Assert.That(All(this.Admin), Is.EqualTo("other Instant 104/104"));
        All(this.Bob);

        Assert.That(await this.WriteAsync(this.Admin, "/unhide").ConfigureAwait(false), Is.Empty);
        Assert.That((this.Admin.IsInvisible, All(this.Bob), All(this.Admin)), Is.EqualTo((false, "other here", string.Empty)));
        await this.WriteAsync(this.Admin, "/unhide").ConfigureAwait(false);
        Assert.That(All(this.Bob), Is.Empty);
        await this.Admin.MoveAsync(new(105, 105)).ConfigureAwait(false);
        Assert.That(All(this.Bob), Is.EqualTo("other Instant 105/105"));
    }

    /// <summary>Nobody who comes sees a hidden game master, and nobody is told when it goes away or comes to another map.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StayHiddenAsync()
    {
        this.AddCommands();
        await this.WriteAsync(this.Admin, "/hide").ConfigureAwait(false);
        var carl = await this.EnterAsync("Carl").ConfigureAwait(false);
        await using var _ = carl.ConfigureAwait(false);
        Assert.That((this.Admin.Observers.Contains(carl), this.Admin.Observers.Contains(this.Bob), this.Bob.Observers.Contains(carl)), Is.EqualTo((false, false, true)));
        await this.Bob.WarpToAsync(PlayerWorld.Gate(this.World.SecondMap, 100, 100, 100, 100)).ConfigureAwait(false);
        await this.Bob.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        All(this.Bob);
        All(carl);
        await this.Admin.WarpToAsync(PlayerWorld.Gate(this.World.SecondMap, 100, 100, 100, 100)).ConfigureAwait(false);
        await this.Admin.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That((this.Admin.IsInvisible, All(this.Bob), All(carl)), Is.EqualTo((true, string.Empty, string.Empty)));
        Assert.That(All(this.Admin), Does.Contain("other here"));
        await this.WriteAsync(this.Admin, "/unhide").ConfigureAwait(false);
        Assert.That((All(this.Bob), All(carl)), Is.EqualTo(("other here", string.Empty)));
    }

    /// <summary>A game master looks like a monster, and like itself again.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SkinAsync()
    {
        this.AddCommands();
        foreach (var (message, skin) in new[] { ("/skin 7", 7), ("/skin 12", 12), ("/skin 0", 0), ("/skin 3", 3), ("/skin -1", 0) })
        {
            await this.WriteAsync(this.Admin, message).ConfigureAwait(false);
            Assert.That((this.Admin.Attributes![Stats.TransformationSkin], All(this.Bob)), Is.EqualTo(((float)skin, "1 gone|other here")), message);
        }

        await this.Admin.WarpToAsync(PlayerWorld.Gate(this.World.SecondMap, 100, 100, 100, 100)).ConfigureAwait(false);
        Assert.That(this.Admin.CurrentMap, Is.Null);
        await this.WriteAsync(this.Admin, "/skin 9").ConfigureAwait(false);
        Assert.That(this.Admin.Attributes![Stats.TransformationSkin], Is.EqualTo(9), "It counts between two maps as well.");
    }

    private static string All(Player player) => string.Join('|', ((PlayerViews)player.ViewPlugIns).TakeLog());

    private void AddCommands()
    {
        this.Add<HideChatCommandPlugIn>();
        this.Add<UnHideChatCommandPlugIn>();
        this.Add<SkinChatCommandPlugIn>();
        All(this.Admin);
        All(this.Bob);
    }
}

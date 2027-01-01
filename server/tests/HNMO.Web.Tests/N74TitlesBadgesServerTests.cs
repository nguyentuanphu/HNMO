// <copyright file="N74TitlesBadgesServerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using HNMO.GameLogic.PlugIns.CustomRanks;
using NUnit.Framework;

/// <summary>Regression tests for N74 Push 1: single CustomRankStore, free grant without Hub pack, rename/delete safety, and key sanitization.</summary>
[TestFixture]
public class N74TitlesBadgesServerTests
{
    /// <summary>Granting works without a signed Hub pack; revoking active selection clears SelectedRankId.</summary>
    [Test]
    public void GrantAndRevoke_WorkWithoutHubPack_AndClearActiveSelection()
    {
        var store = new CustomRankStore(filePath: null);
        Assert.That(store.GrantAchievement("Hero", "castle_winner"), Is.True);
        Assert.That(store.GrantAchievement("Hero", "CASTLE_WINNER"), Is.False); // deduplicated case-insensitively
        store.SetSelection("Hero", "castle_winner");

        Assert.That(store.GetCharacter("Hero")?.AchievementKeys, Is.EqualTo(new[] { "castle_winner" }));
        Assert.That(store.GetCharacter("Hero")?.SelectedRankId, Is.EqualTo("castle_winner"));

        Assert.That(store.RevokeAchievement("Hero", "castle_winner"), Is.True);
        Assert.That(store.GetCharacter("Hero")?.AchievementKeys, Is.Empty);
        Assert.That(store.GetCharacter("Hero")?.SelectedRankId, Is.EqualTo(string.Empty));
    }

    /// <summary>Renaming or deleting a character never leaves its titles/badges to a future character with the old name.</summary>
    [Test]
    public void RenameAndDelete_DoNotLeakTitlesToOldName()
    {
        var store = new CustomRankStore(filePath: null);
        store.GrantAchievement("OldName", "founding_hero");
        store.SetSelection("OldName", "founding_hero");

        Assert.That(store.RenameCharacter("OldName", "NewName"), Is.True);
        Assert.That(store.GetCharacter("OldName"), Is.Null);
        Assert.That(store.GetCharacter("NewName")?.AchievementKeys, Is.EqualTo(new[] { "founding_hero" }));
        Assert.That(store.GetCharacter("NewName")?.SelectedRankId, Is.EqualTo("founding_hero"));

        Assert.That(store.DeleteCharacter("NewName"), Is.True);
        Assert.That(store.GetCharacter("NewName"), Is.Null);
        Assert.That(store.ListAchievementHolders(), Is.Empty);
    }

    /// <summary>Rejects HTML, control characters, quotes, empty strings, and oversized keys.</summary>
    [Test]
    public void SanitizeKey_RejectsUnsafeInputs()
    {
        Assert.That(CustomRankStore.SanitizeKey(null), Is.Null);
        Assert.That(CustomRankStore.SanitizeKey("   "), Is.Null);
        Assert.That(CustomRankStore.SanitizeKey("<script>x</script>"), Is.Null);
        Assert.That(CustomRankStore.SanitizeKey("a\"b"), Is.Null);
        Assert.That(CustomRankStore.SanitizeKey("a'b"), Is.Null);
        Assert.That(CustomRankStore.SanitizeKey("a\nb"), Is.Null);
        Assert.That(CustomRankStore.SanitizeKey(new string('x', 65)), Is.Null);
        Assert.That(CustomRankStore.SanitizeKey("  castle_winner  "), Is.EqualTo("castle_winner"));
    }
}

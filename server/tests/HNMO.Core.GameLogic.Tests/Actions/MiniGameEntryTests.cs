// <copyright file="MiniGameEntryTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions;

using HNMO.GameLogic.PlayerActions.MiniGames;

/// <summary>Tests who can enter a mini game.</summary>
[TestFixture]
internal class MiniGameEntryTests
{
    private static readonly MiniGameEntry Allowed = new()
    {
        IsAvailable = true,
        FulfillsMapRequirements = true,
        HasTicket = true,
        IsOpen = true,
        Level = 200,
        MinimumLevel = 200,
        MaximumLevel = 200,
        Money = 500,
        Fee = 500,
    };

    [Test]
    public void EverythingFits() => Assert.That(Allowed.Check(), Is.EqualTo(EnterResult.Success));

    /// <summary>Each condition has its own answer, and the first one which isn't fulfilled counts.</summary>
    [Test]
    public void TheFirstProblemCounts()
    {
        (Func<MiniGameEntry, MiniGameEntry> Break, EnterResult Expected)[] problems =
        [
            (entry => entry with { IsAvailable = false }, EnterResult.Failed),
            (entry => entry with { IsInMiniGame = true }, EnterResult.Failed),
            (entry => entry with { IsClassRefused = true }, EnterResult.Failed),
            (entry => entry with { IsBusy = true }, EnterResult.Failed),
            (entry => entry with { MinimumLevel = 201 }, EnterResult.CharacterLevelTooLow),
            (entry => entry with { MaximumLevel = 199 }, EnterResult.CharacterLevelTooHigh),
            (entry => entry with { FulfillsMapRequirements = false }, EnterResult.Failed),
            (entry => entry with { HasTicket = false }, EnterResult.Failed),
            (entry => entry with { Money = 499 }, EnterResult.NotEnoughMoney),
            (entry => entry with { IsRefusedAsOutlaw = true }, EnterResult.PlayerKillerCantEnter),
            (entry => entry with { IsInGuildWar = true }, EnterResult.Failed),
            (entry => entry with { IsOpen = false }, EnterResult.NotOpen),
        ];

        var broken = Allowed;
        foreach (var (breakIt, expected) in problems.Reverse())
        {
            Assert.That(breakIt(Allowed).Check(), Is.EqualTo(expected));
            broken = breakIt(broken);
            Assert.That(broken.Check(), Is.EqualTo(expected));
        }
    }

    /// <summary>Unconfirmed: the numbers follow the order of the names in the contract.</summary>
    [Test]
    public void NumbersOfTheResults()
        => Assert.That(Enum.GetValues<EnterResult>(), Is.EqualTo(new[] { EnterResult.Success, EnterResult.Failed, EnterResult.NotOpen, EnterResult.CharacterLevelTooHigh, EnterResult.CharacterLevelTooLow, EnterResult.Full, EnterResult.NotEnoughMoney, EnterResult.PlayerKillerCantEnter }));
}

// <copyright file="CloseLeftGameContextsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.GameLogic;

/// <summary>
/// Checks that a game context which a test leaves open is closed before the next test starts.
/// </summary>
[TestFixture]
[NonParallelizable]
public class CloseLeftGameContextsTests
{
    private static GameContext? _left;
    private GameContext _ofFixture = null!;

    /// <summary>Creates a context which all tests of this fixture use.</summary>
    [OneTimeSetUp]
    public void CreateForTheFixture() => this._ofFixture = (GameContext)GameContextTestHelper.CreateGameContext();

    /// <summary>Closes it.</summary>
    [OneTimeTearDown]
    public void CloseOfTheFixture() => this._ofFixture.Dispose();

    /// <summary>Leaves a context open, like many tests do; it runs until the test has ended.</summary>
    [Test]
    [Order(1)]
    public void ATestLeavesAContextOpen()
    {
        _left = (GameContext)GameContextTestHelper.CreateGameContext();
        Assert.That(_left.ShouldExecutePeriodicTasks, Is.True);
    }

    /// <summary>The next test finds it closed, but the fixture's own one still runs.</summary>
    [Test]
    [Order(2)]
    public void TheNextTestFindsItClosed()
    {
        Assert.That(_left, Is.Not.Null, "the test before has to run first");
        Assert.Multiple(() =>
        {
            Assert.That(_left!.IsDisposed, Is.True);
            Assert.That(_left.ShouldExecutePeriodicTasks, Is.False);
            Assert.That(this._ofFixture.ShouldExecutePeriodicTasks, Is.True);
        });
    }
}

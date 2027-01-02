// <copyright file="BotFirstStartTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.GameLogic.Bots;
using NUnit.Framework;

/// <summary>
/// Unit tests for multi-server first-start bot coordination and buffer shortage warnings.
/// </summary>
[TestFixture]
public sealed class BotFirstStartTests
{
    [TestCase(0, 0)]
    [TestCase(1, 0)]
    [TestCase(2, 1)]
    [TestCase(3, 1)]
    [TestCase(4, 2)]
    [TestCase(5, 2)]
    public void EstimatePartyCount_RespectsMinPartySize(int botCount, int expected)
    {
        Assert.That(BotPartyPolicy.EstimatePartyCount(botCount), Is.EqualTo(expected));
    }

    [Test]
    public void ShouldLogBufferShortage_SkipsSingleBotServerSlices()
    {
        Assert.Multiple(() =>
        {
            Assert.That(BotFeaturePlugIn.ShouldLogBufferShortage(online: 0, buffers: 0), Is.False);
            Assert.That(BotFeaturePlugIn.ShouldLogBufferShortage(online: 1, buffers: 0), Is.False);
            Assert.That(BotFeaturePlugIn.ShouldLogBufferShortage(online: 2, buffers: 0), Is.True);
            Assert.That(BotFeaturePlugIn.ShouldLogBufferShortage(online: 2, buffers: 1), Is.False);
        });
    }

    [Test]
    public void ShouldWaitForGeneration_BlocksNonGeneratorUntilFinishedAndScopesBySeason()
    {
        const string seasonA = "test-gen-season-a";
        const string seasonB = "test-gen-season-b";
        try
        {
            BotFeaturePlugIn.SetGenerationInProgress(true, seasonA);
            Assert.Multiple(() =>
            {
                Assert.That(BotFeaturePlugIn.ShouldWaitForGeneration(isGenerator: false, seasonA), Is.True);
                Assert.That(BotFeaturePlugIn.ShouldWaitForGeneration(isGenerator: true, seasonA), Is.False);
                Assert.That(BotFeaturePlugIn.ShouldWaitForGeneration(isGenerator: false, seasonB), Is.False);
            });

            BotFeaturePlugIn.SetGenerationInProgress(false, seasonA);
            Assert.That(BotFeaturePlugIn.ShouldWaitForGeneration(isGenerator: false, seasonA), Is.False);
        }
        finally
        {
            BotFeaturePlugIn.SetGenerationInProgress(false, seasonA);
            BotFeaturePlugIn.SetGenerationInProgress(false, seasonB);
        }
    }
}

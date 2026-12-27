// <copyright file="MagicEffectTimerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;

/// <summary>
/// Tests duration management for active magic effects.
/// </summary>
[TestFixture]
public class MagicEffectTimerTests
{
    /// <summary>
    /// An effect longer than one timer period (int.MaxValue ms, about 24.8 days), e.g. a kept elixir of 40 days, has its
    /// whole time left, also after its timer was changed. That its timer doesn't end it after the first period is tested
    /// with a short period below.
    /// </summary>
    [Test]
    public async Task AnEffectLongerThanOneTimerPeriodHasItsWholeTimeAsync()
    {
        var effect = new MagicEffect(TimeSpan.FromDays(40), new MagicEffectDefinition());
        try
        {
            Assert.That(effect.TimeLeft, Is.EqualTo(TimeSpan.FromDays(40)).Within(TimeSpan.FromSeconds(5)));
            effect.DecreaseTimer(1);
            Assert.That(effect.TimeLeft, Is.GreaterThan(TimeSpan.FromDays(39)));
            await Task.Delay(200).ConfigureAwait(false);
            Assert.That(effect.IsDisposed, Is.False);
        }
        finally
        {
            await effect.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// When one timer period is over but the effect isn't, the timer is armed again and the effect ends at its time,
    /// not at the end of the first period. With a period of 50 ms, which only changes how often the timer fires.
    /// </summary>
    [Test]
    [NonParallelizable]
    public async Task TheTimerIsArmedAgainUntilTheEffectEndsAsync()
    {
        var previous = MagicEffect.MaximumTimerPeriod;
        MagicEffect.MaximumTimerPeriod = TimeSpan.FromMilliseconds(50);
        var effect = new MagicEffect(TimeSpan.FromMilliseconds(600), new MagicEffectDefinition());
        try
        {
            var ended = new TaskCompletionSource();
            effect.EffectTimeOut += _ =>
            {
                ended.TrySetResult();
                return ValueTask.CompletedTask;
            };

            await Task.Delay(250).ConfigureAwait(false);
            Assert.That(effect.IsDisposed || effect.IsDisposing, Is.False, "not over after a few periods");
            Assert.That(await Task.WhenAny(ended.Task, Task.Delay(5000)).ConfigureAwait(false), Is.SameAs(ended.Task), "over at its time");
        }
        finally
        {
            MagicEffect.MaximumTimerPeriod = previous;
            await effect.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Decreasing the timer shortens its remaining time by the requested amount.
    /// </summary>
    [Test]
    public async Task DecreaseTimerShortensTimeLeftAsync()
    {
        var effect = new MagicEffect(TimeSpan.FromSeconds(20), new MagicEffectDefinition());
        try
        {
            var timeLeftBefore = effect.TimeLeft;

            effect.DecreaseTimer(5);

            Assert.That(effect.TimeLeft, Is.LessThanOrEqualTo(timeLeftBefore - TimeSpan.FromSeconds(5)));
            Assert.That(effect.TimeLeft, Is.GreaterThan(TimeSpan.Zero));
        }
        finally
        {
            await effect.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Decreasing the timer below zero clamps it to zero.
    /// </summary>
    [Test]
    public async Task DecreaseTimerClampsAtZeroAsync()
    {
        var effect = new MagicEffect(TimeSpan.FromSeconds(20), new MagicEffectDefinition());
        try
        {
            effect.DecreaseTimer(30);

            Assert.That(effect.TimeLeft, Is.EqualTo(TimeSpan.Zero));
        }
        finally
        {
            await effect.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// A negative decrement is rejected.
    /// </summary>
    [Test]
    public async Task DecreaseTimerRejectsNegativeSecondsAsync()
    {
        var effect = new MagicEffect(TimeSpan.FromSeconds(20), new MagicEffectDefinition());
        try
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => effect.DecreaseTimer(-1));
        }
        finally
        {
            await effect.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Shortening effects by stat only changes effects which produce that stat.
    /// </summary>
    [Test]
    public async Task ShortenEffectsProducingSpecificStatOnlyChangesMatchingEffectsAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var player = await PlayerTestHelper.CreateOfflineLevelingPlayerAsync(gameContext).ConfigureAwait(false);
        var frozenEffect = CreateEffect(1, Stats.IsFrozen);
        var unrelatedEffect = CreateEffect(2, Stats.IsAsleep);
        var effects = player.MagicEffectList;

        try
        {
            await effects.AddEffectAsync(frozenEffect).ConfigureAwait(false);
            await effects.AddEffectAsync(unrelatedEffect).ConfigureAwait(false);
            var frozenTimeBefore = frozenEffect.TimeLeft;
            var unrelatedTimeBefore = unrelatedEffect.TimeLeft;

            await effects.ShortenEffectsProducingSpecificStatAsync(Stats.IsFrozen, 1).ConfigureAwait(false);

            Assert.That(frozenEffect.TimeLeft, Is.LessThanOrEqualTo(frozenTimeBefore - TimeSpan.FromSeconds(1)));
            Assert.That(unrelatedEffect.TimeLeft, Is.GreaterThan(unrelatedTimeBefore - TimeSpan.FromSeconds(1)));
        }
        finally
        {
            await effects.ClearAllEffectsAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Shortening effects skips disposed, disposing, and already expired entries without throwing.
    /// </summary>
    [Test]
    public async Task ShortenEffectsProducingSpecificStatSkipsDisposedAndExpiredEffectsAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var player = await PlayerTestHelper.CreateOfflineLevelingPlayerAsync(gameContext).ConfigureAwait(false);
        var effects = player.MagicEffectList;

        try
        {
            var expired = new MagicEffect(
                TimeSpan.FromMilliseconds(10),
                new MagicEffectDefinition { Number = 1 },
                new MagicEffect.ElementWithTarget(new SimpleElement(1, AggregateType.AddRaw), Stats.IsFrozen));
            await Task.Delay(40).ConfigureAwait(false);
            Assert.That(expired.TryDecreaseTimer(1), Is.False);
            await expired.DisposeAsync().ConfigureAwait(false);
            Assert.That(expired.TryDecreaseTimer(1), Is.False);
            Assert.That(expired.TryResetTimer(), Is.False);
            Assert.Throws<ObjectDisposedException>(() => expired.DecreaseTimer(1));
            Assert.Throws<ObjectDisposedException>(() => expired.ResetTimer());

            // Hammer concurrent add / shorten / dispose to catch any timer disposal TOCTOU race.
            var writer = Task.Run(async () =>
            {
                for (int i = 0; i < 200; i++)
                {
                    var fx = CreateEffect((short)(1 + (i % 4)), Stats.IsFrozen);
                    await effects.AddEffectAsync(fx).ConfigureAwait(false);
                    await fx.DisposeAsync().ConfigureAwait(false);
                }
            });

            var shortener = Task.Run(async () =>
            {
                for (int i = 0; i < 400; i++)
                {
                    await effects.ShortenEffectsProducingSpecificStatAsync(Stats.IsFrozen, 1).ConfigureAwait(false);
                }
            });

            await Task.WhenAll(writer, shortener).ConfigureAwait(false);
        }
        finally
        {
            await effects.ClearAllEffectsAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The number of an effect is a setting of the host and may be any number of its type. Only the numbers which fit
    /// into the packets of the client are shown to other players.
    /// </summary>
    /// <param name="number">The number of the effect.</param>
    /// <param name="isVisible">Whether the client can show it.</param>
    [TestCase(55, true)]
    [TestCase(255, true)]
    [TestCase(256, false)]
    [TestCase(short.MaxValue, false)]
    [TestCase(-1, false)]
    public async Task AnEffectWithAnyNumberIsAddedAndRemovedAsync(short number, bool isVisible)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var definition = new MagicEffectDefinition { Number = number, InformObservers = true };
        await player.MagicEffectList.AddEffectAsync(new MagicEffect(TimeSpan.FromMinutes(1), definition)).ConfigureAwait(false);
        await player.MagicEffectList.AddEffectAsync(new MagicEffect(TimeSpan.FromMinutes(2), definition)).ConfigureAwait(false);

        Assert.That(player.MagicEffectList.ContainsEffect(number), Is.True);
        Assert.That(player.MagicEffectList.GetActiveEffectsSnapshot(), Has.Count.EqualTo(1));
        Assert.That(player.MagicEffectList.VisibleEffects, Has.Count.EqualTo(isVisible ? 1 : 0));

        await player.MagicEffectList.ClearAllEffectsAsync().ConfigureAwait(false);
        Assert.That(player.MagicEffectList.ContainsEffect(number), Is.False);
    }

    /// <summary>
    /// An effect which is renewed after its time was over, but before it was removed, stays active: the renewal replaces
    /// it, and the late removal of the old effect doesn't take the new one away.
    /// </summary>
    /// <param name="renewedValue">The value of the renewing effect; the old one has 2. Even a weaker effect counts,
    /// because nothing of the old one is left.</param>
    [TestCase(2)]
    [TestCase(1)]
    public async Task EffectRenewedInTheMomentItEndsStaysActiveAsync(int renewedValue)
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var player = await PlayerTestHelper.CreateOfflineLevelingPlayerAsync(gameContext).ConfigureAwait(false);
        var effects = player.MagicEffectList;
        var definition = new MagicEffectDefinition { Number = 1 };
        var before = player.Attributes![Stats.IsFrozen];
        var ending = new PausedRemovalEffect(TimeSpan.FromMilliseconds(50), definition, CreatePowerUp(2));

        try
        {
            await effects.AddEffectAsync(ending).ConfigureAwait(false);
            await ending.RemovalBegun.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);

            await effects.AddEffectAsync(new MagicEffect(TimeSpan.FromMinutes(10), definition, CreatePowerUp(renewedValue))).ConfigureAwait(false);
            ending.ContinueRemoval();
            await ending.Removed.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);

            Assert.That(effects.TryGetEffect(1, out var active), Is.True, "the renewed effect is still active");
            Assert.That(active!.TimeLeft, Is.GreaterThan(TimeSpan.FromMinutes(9)));
            Assert.That(player.Attributes[Stats.IsFrozen], Is.EqualTo(before + renewedValue), "its power-up counts exactly once");
        }
        finally
        {
            ending.ContinueRemoval();
            await effects.ClearAllEffectsAsync().ConfigureAwait(false);
        }

        Assert.That(player.Attributes[Stats.IsFrozen], Is.EqualTo(before));
    }

    private static MagicEffect.ElementWithTarget CreatePowerUp(float value)
        => new(new SimpleElement(value, AggregateType.AddRaw), Stats.IsFrozen);

    private static MagicEffect CreateEffect(short id, AttributeDefinition target)
    {
        return new MagicEffect(
            TimeSpan.FromMinutes(10),
            new MagicEffectDefinition { Number = id },
            new MagicEffect.ElementWithTarget(new SimpleElement(1, AggregateType.AddRaw), target));
    }

    /// <summary>
    /// An effect which waits between the end of its time and its removal, like a timer thread which is paused there.
    /// </summary>
    private sealed class PausedRemovalEffect(TimeSpan duration, MagicEffectDefinition definition, params MagicEffect.ElementWithTarget[] powerUps)
        : MagicEffect(duration, definition, powerUps)
    {
        private readonly TaskCompletionSource _removalBegun = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _continue = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _removed = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task RemovalBegun => this._removalBegun.Task;

        public Task Removed => this._removed.Task;

        public void ContinueRemoval() => this._continue.TrySetResult();

        protected override async ValueTask RemoveAfterTimeOutAsync()
        {
            this._removalBegun.TrySetResult();
            await this._continue.Task.ConfigureAwait(false);
            await base.RemoveAfterTimeOutAsync().ConfigureAwait(false);
            this._removed.TrySetResult();
        }
    }
}

// <copyright file="FirstDrawTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using Bunit;
using Microsoft.Extensions.DependencyInjection;
using HNMO.Web.AdminPanel.Services;

/// <summary>Tests of <see cref="FirstDraw"/>: the live page starts with what the first draw of the page loaded.</summary>
[TestFixture]
public class FirstDrawTests
{
    /// <summary>The live page gets the same values, once.</summary>
    [Test]
    public void TheLivePageGetsTheValuesOnce()
    {
        var store = new FirstDraw();
        using var first = new BunitContext();
        first.Services.AddSingleton(store);
        var page = first.AddBunitPersistentComponentState();
        using var registration = FirstDraw.Keep(first.Services, "part", () => "values");
        using var unfinished = FirstDraw.Keep(first.Services, "unfinished", () => null);
        Assert.That(FirstDraw.Take<string>(first.Services, "part"), Is.Null, "nothing was handed over yet");

        page.TriggerOnPersisting();
        Assert.That(store.Count, Is.EqualTo(1), "values that aren't complete are not kept");
        Assert.That(page.TryTake<string>("first-draw-part", out var key), Is.True);
        Assert.That(key, Does.Not.Contain("values"), "the page only carries a key");

        using var live = new BunitContext();
        live.Services.AddSingleton(store);
        live.AddBunitPersistentComponentState().Persist("first-draw-part", key);
        Assert.That(FirstDraw.Take<string>(live.Services, "part"), Is.EqualTo("values"));

        using var again = new BunitContext();
        again.Services.AddSingleton(store);
        again.AddBunitPersistentComponentState().Persist("first-draw-part", key);
        Assert.That(FirstDraw.Take<string>(again.Services, "part"), Is.Null, "the key works once");
    }

    /// <summary>Old values are dropped, and never more than the limit wait.</summary>
    [Test]
    public void OldValuesAndTooManyValuesAreDropped()
    {
        var clock = new TestClock();
        var store = new FirstDraw(clock);
        var old = store.Put("old");
        clock.Now += FirstDraw.Lifetime + TimeSpan.FromSeconds(1);
        Assert.That(store.Take(old), Is.Null);

        store.Put("old");
        clock.Now += FirstDraw.Lifetime + TimeSpan.FromSeconds(1);
        for (var i = 0; i < FirstDraw.Capacity + 20; i++)
        {
            clock.Now += TimeSpan.FromMilliseconds(1);
            store.Put(i);
        }

        Assert.That(store.Count, Is.EqualTo(FirstDraw.Capacity));
        Assert.That(store.Take(null), Is.Null);
        Assert.That(store.Take("unknown"), Is.Null);
    }

    /// <summary>Without the services a component loads as before.</summary>
    [Test]
    public void WithoutTheServicesNothingIsHandedOver()
    {
        using var services = new ServiceCollection().BuildServiceProvider();
        Assert.That(FirstDraw.Keep(services, "part", () => "values"), Is.Null);
        Assert.That(FirstDraw.Take<string>(services, "part"), Is.Null);
    }

    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 23, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => this.Now;
    }
}

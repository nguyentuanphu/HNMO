// <copyright file="WebServerCoverage181To195Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Collections;
using System.Reflection;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Pages;

/// <summary>Behavioral tests for server coverage audit rows 181-195 (<c>HNMO.Web.Tests</c>).</summary>
[TestFixture]
public class WebServerCoverage181To195Tests
{
    private static readonly MethodInfo CheckControlRateLimitMethod = typeof(WebsiteAccountLiveController)
        .GetMethod("CheckControlRateLimit", BindingFlags.Static | BindingFlags.NonPublic)!;

    private static readonly MethodInfo PruneStaleRatesMethod = typeof(WebsiteAccountLiveController)
        .GetMethod("PruneStaleRates", BindingFlags.Static | BindingFlags.NonPublic)!;

    private static readonly FieldInfo ControlRatesField = typeof(WebsiteAccountLiveController)
        .GetField("ControlRates", BindingFlags.Static | BindingFlags.NonPublic)!;

    /// <summary>Row 187: <see cref="WebsiteAccountLiveController"/> <c>PruneStaleRates</c> removes expired entries while keeping active ones.</summary>
    [Test]
    public void Row187_WebsiteAccountLiveController_PruneStaleRates_RemovesStaleEntriesOnly()
    {
        WebsiteAccountLiveController.ResetRateLimitsForTests();
        try
        {
            var t0 = new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);
            var argsOld = new object?[] { "198.51.100.1", "old_user", "OldHero", t0, 0 };
            var argsFresh = new object?[] { "198.51.100.2", "fresh_user", "FreshHero", t0.AddSeconds(50), 0 };

            Assert.That((bool)CheckControlRateLimitMethod.Invoke(null, argsOld)!, Is.False);
            Assert.That((bool)CheckControlRateLimitMethod.Invoke(null, argsFresh)!, Is.False);

            var dict = (IDictionary)ControlRatesField.GetValue(null)!;
            Assert.That(dict.Count, Is.EqualTo(2));

            // At t0 + 65s, t0 is >= 60s old (stale) while t0 + 50s is only 15s old (fresh).
            PruneStaleRatesMethod.Invoke(null, [t0.AddSeconds(65)]);
            Assert.That(dict.Count, Is.EqualTo(1));
        }
        finally
        {
            WebsiteAccountLiveController.ResetRateLimitsForTests();
        }
    }

    /// <summary>Row 190: <see cref="EditItemDrops"/> <c>MonsterDropOverview.Sentence</c> formats empty, guaranteed, and chance-based drop summaries.</summary>
    [Test]
    public void Row190_EditItemDrops_MonsterDropOverview_Sentence_FormatsEmptyAndActiveDrops()
    {
        var overviewType = typeof(EditItemDrops).GetNestedType("MonsterDropOverview", BindingFlags.NonPublic)!;
        var provider = new InMemoryPersistenceContextProvider();
        using var context = provider.CreateNewContext();

        var map = context.CreateNew<GameMapDefinition>();
        var emptyMonster = context.CreateNew<MonsterDefinition>();
        emptyMonster.NumberOfMaximumItemDrops = 0;

        var emptyOverview = Activator.CreateInstance(overviewType, emptyMonster, map)!;
        var sentenceProp = overviewType.GetProperty("Sentence", BindingFlags.Public | BindingFlags.Instance)!;
        Assert.That((string)sentenceProp.GetValue(emptyOverview)!, Is.EqualTo("Drops nothing."));

        var activeMonster = context.CreateNew<MonsterDefinition>();
        activeMonster.NumberOfMaximumItemDrops = 3;
        var sureGroup = context.CreateNew<DropItemGroup>();
        sureGroup.Chance = 1.0;
        var chanceGroup = context.CreateNew<DropItemGroup>();
        chanceGroup.Chance = 0.25;
        activeMonster.DropItemGroups.Add(sureGroup);
        activeMonster.DropItemGroups.Add(chanceGroup);

        var activeOverview = Activator.CreateInstance(overviewType, activeMonster, map)!;
        var sentence = (string)sentenceProp.GetValue(activeOverview)!;
        Assert.That(sentence, Does.Contain("1 sure drop(s)"));
        Assert.That(sentence, Does.Contain("2 drop(s) with a chance of 25% each"));
    }
}

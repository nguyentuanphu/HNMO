// <copyright file="InterfaceVectorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.Globalization;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.Interfaces;

/// <summary>The examples of the specification for the shared contracts.</summary>
[TestFixture]
internal sealed class InterfaceVectorTests
{
    /// <summary>How a translation is found (LOC-01).</summary>
    [Test]
    public void Translation()
    {
        var text = new LocalizedString(Cases.Input("LOC-01").GetProperty("raw").GetString()!);
        var translations = Cases.Input("LOC-01").Texts("requestedCultures").Select(x => text.GetTranslation(CultureInfo.GetCultureInfo(x)));
        Assert.That(translations, Is.EqualTo(Cases.Expected("LOC-01").Texts("translations")));
    }

    /// <summary>The stamp of a text says whether it was changed (LOC-02).</summary>
    [Test]
    public void Stamp()
    {
        var (input, expected) = (Cases.Input("LOC-02"), Cases.Expected("LOC-02"));
        var empty = new LocalizedString(input.GetProperty("emptyRaw").GetString()!);
        var stamped = new LocalizedString(input.GetProperty("stampedValue").GetString()!);
        var edited = new LocalizedString(input.GetProperty("editedValue").GetString()!);
        Assert.That(empty.ComputeContentHash(), Is.EqualTo(expected.GetProperty("emptyHash").GetString()));
        Assert.That(stamped.ComputeContentHash(), Is.EqualTo(expected.GetProperty("stampedContentHash").GetString()));
        Assert.That(edited.ComputeContentHash(), Is.EqualTo(expected.GetProperty("editedContentHash").GetString()));
        Assert.That(stamped.IsUnchangedSinceSourceStamp, Is.EqualTo(expected.GetProperty("isUnchangedBeforeEdit").GetBoolean()));
        Assert.That(edited.IsUnchangedSinceSourceStamp, Is.EqualTo(expected.GetProperty("isUnchangedAfterEdit").GetBoolean()));
    }

    /// <summary>The source and the stamp aren't translations (LOC-03).</summary>
    [Test]
    public void Metadata()
    {
        var text = new LocalizedString(Cases.Input("LOC-03").GetProperty("raw").GetString()!);
        var expected = Cases.Expected("LOC-03");
        Assert.That((text.SourceKey, text.SourceStamp), Is.EqualTo((expected.GetProperty("sourceKey").GetString(), expected.GetProperty("sourceStamp").GetString())));
        Assert.That(text.GetTranslations().Select(x => x.Key), Is.EqualTo(expected.Texts("getTranslationsKeys")));
    }

    /// <summary>The order of the members of a guild (GLD-01).</summary>
    [Test]
    public void GuildMembers()
    {
        var entries = Cases.Input("GLD-01").GetProperty("entries").EnumerateArray().Select(Read).Order(GuildPositionComparer.Instance);
        Assert.That(entries.Select(x => (x.PlayerName, x.PlayerPosition)), Is.EqualTo(Cases.Expected("GLD-01").GetProperty("sortedOrder").EnumerateArray().Select(Read).Select(x => (x.PlayerName, x.PlayerPosition))));

        static GuildListEntry Read(JsonElement x) => new() { PlayerName = x.GetProperty("playerName").GetString()!, PlayerPosition = Enum.Parse<GuildPosition>(x.GetProperty("position").GetString()!) };
    }

    /// <summary>The number of battle masters (GLD-02).</summary>
    [Test]
    public void BattleMasters()
        => Assert.That(Cases.Input("GLD-02").Numbers("masterTotalLevels").Select(x => (long)GuildRoleLimits.MaxBattleMasterCount((int)x)), Is.EqualTo(Cases.Expected("GLD-02").Numbers("maxBattleMasters")));

    /// <summary>Events keep their type and values in JSON (GEV-01).</summary>
    [Test]
    public void Events()
    {
        var rows = Cases.Input("GEV-01").GetProperty("events").EnumerateArray().ToList();
        var events = rows.ConvertAll(x => x.Deserialize<GameEvent>()!);
        Assert.That(events.Select(x => x.GetType().Name), Is.EqualTo(Cases.Expected("GEV-01").Texts("deserializedClrTypeNames")));
        Assert.That(events.Zip(rows), Is.All.Matches<(GameEvent Event, JsonElement Row)>(x => JsonElement.DeepEquals(JsonSerializer.SerializeToElement(x.Event), x.Row)));
    }

    /// <summary>The languages of the clients (LNG-01).</summary>
    [Test]
    public void Languages()
    {
        var expected = Cases.Expected("LNG-01");
        Assert.That(Enum.GetValues<ClientLanguage>().Select(x => (x.ToString(), (int)x)), Is.EqualTo(expected.GetProperty("enumValues").EnumerateObject().Select(x => (x.Name, x.Value.GetInt32()))));
        Assert.That(typeof(IGameClientVersion).GetProperties().Select(x => x.Name), Is.EquivalentTo(expected.Texts("iGameClientVersionProperties")));
    }
}

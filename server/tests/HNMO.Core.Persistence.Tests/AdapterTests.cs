// <copyright file="AdapterTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Tests;

using System.Collections.Specialized;

/// <summary>Tests the adapters of collections with the vectors ADP-01 to ADP-06.</summary>
[TestFixture]
public class AdapterTests
{
    private readonly StoredThing _first = new() { Id = Guid.NewGuid(), Name = "first" };
    private readonly StoredThing _second = new() { Id = Guid.NewGuid(), Name = "second" };
    private readonly Thing _plain = new() { Name = "plain" };

    /// <summary>ADP-01: Each change is told, and clearing tells about removed items.</summary>
    [Test]
    public void CollectionTellsItsChanges()
    {
        var raw = new List<string>();
        var adapter = new CollectionAdapter<string, string>(raw);
        var changes = new List<string>();
        adapter.CollectionChanged += (sender, args) => changes.Add($"{Describe(sender == adapter, args)} ={raw.Count}");

        adapter.Add("alpha");
        adapter.Add("beta");
        Assert.That(adapter, Is.EqualTo(new[] { "alpha", "beta" }));
        Assert.That(raw, Is.EqualTo(new[] { "alpha", "beta" }));
        adapter.Clear();
        Assert.That(adapter, Has.Count.Zero);
        adapter.Clear();
        adapter.Add("gamma");
        Assert.That(adapter.Remove("delta"), Is.False);
        Assert.That(adapter.Remove("gamma"), Is.True);
        Assert.That(changes, Is.EqualTo(new[] { "True Add +alpha - =1", "True Add +beta - =2", "True Remove + -alpha,beta =0", "True Add +gamma - =1", "True Remove + -gamma =0" }), "A change is told after it was made.");
    }

    /// <summary>ADP-02: Other objects than the stored ones are never in the collection and can't be added.</summary>
    [Test]
    public void CollectionTakesOnlyStoredObjects()
    {
        var raw = new List<StoredThing> { this._first };
        var adapter = new CollectionAdapter<Thing, StoredThing>(raw);
        Assert.That(adapter.Contains(this._first), Is.True);
        Assert.That(adapter.Contains(this._plain), Is.False);
        Assert.That(adapter.Remove(this._plain), Is.False);
        Assert.That(() => adapter.Add(this._plain), Throws.ArgumentException);
        Assert.That(raw, Is.EqualTo(new[] { this._first }));
        Assert.That(adapter.IsReadOnly, Is.False);

        var copy = new Thing[3];
        adapter.CopyTo(copy, 1);
        Assert.That(copy, Is.EqualTo(new Thing?[] { null, this._first, null }));
    }

    /// <summary>ADP-03: Changes by index aren't told.</summary>
    [Test]
    public void ListDoesNotTellChangesByIndex()
    {
        var adapter = new ListAdapter<Thing, StoredThing>(new List<StoredThing>());
        var changes = 0;
        adapter.CollectionChanged += (_, _) => changes++;
        adapter.Insert(0, this._first);
        Assert.That(adapter, Has.Count.EqualTo(1));
        adapter[0] = this._second;
        Assert.That(adapter[0], Is.SameAs(this._second));
        Assert.That(adapter.IndexOf(this._second), Is.Zero);
        Assert.That(adapter.IndexOf(this._first), Is.EqualTo(-1));
        Assert.That(adapter.IndexOf(this._plain), Is.EqualTo(-1));
        adapter.RemoveAt(0);
        Assert.That(adapter, Has.Count.Zero);
        Assert.That(changes, Is.Zero);

        adapter.Add(this._first);
        Assert.That(changes, Is.EqualTo(1), "Adding without an index is told.");
        Assert.That(() => adapter.Insert(0, this._plain), Throws.ArgumentException);
        Assert.That(() => adapter[0] = this._plain, Throws.ArgumentException);
    }

    /// <summary>ADP-04: Setting an existing key fails instead of replacing the value.</summary>
    [Test]
    public void DictionaryDoesNotReplaceValues()
    {
        var raw = new Dictionary<string, StoredThing>();
        var adapter = new DictionaryAdapter<string, Thing, StoredThing>(raw);
        adapter.Add("k1", this._first);
        Assert.That(adapter, Has.Count.EqualTo(1));
        Assert.That(adapter["k1"], Is.SameAs(this._first));
        Assert.That(() => adapter["missing"], Throws.TypeOf<KeyNotFoundException>());
        Assert.That(() => adapter["k1"] = this._second, Throws.ArgumentException);
        Assert.That(adapter["k1"], Is.SameAs(this._first));
        Assert.That(() => adapter.Add("k2", this._plain), Throws.ArgumentException);
        adapter["k3"] = this._second;
        Assert.That(adapter.Keys, Is.EquivalentTo(new[] { "k1", "k3" }));
        Assert.That(adapter.Values, Is.EquivalentTo(new[] { this._first, this._second }));
        Assert.That(adapter.Select(x => (x.Key, x.Value)), Is.EquivalentTo(new[] { ("k1", (Thing)this._first), ("k3", this._second) }));
        Assert.That(adapter.TryGetValue("k3", out var value), Is.True);
        Assert.That(value, Is.SameAs(this._second));
        Assert.That(adapter.TryGetValue("k2", out value), Is.False);
        Assert.That(value, Is.Null);
        Assert.That(adapter.Remove("k1"), Is.True);
        Assert.That(adapter.Remove("k1"), Is.False);
        Assert.That(adapter.Remove("k3"), Is.True);
        Assert.That(adapter, Has.Count.Zero);
        Assert.That(raw, Is.Empty);
    }

    /// <summary>ADP-05: Setting an existing key adds another entry, and the first one counts.</summary>
    [Test]
    public void DictionaryOfEntriesKeepsBothEntries()
    {
        var raw = new List<StoredEntry>();
        var adapter = new CollectionToDictionaryAdapter<int, Thing, StoredThing, StoredEntry>(raw);
        adapter.Add(1, this._first);
        Assert.That(raw, Has.Count.EqualTo(1));
        Assert.That((raw[0].Key, raw[0].ValueId, raw[0].Value), Is.EqualTo((1, this._first.Id, this._first)));
        Assert.That(adapter.ContainsKey(1), Is.True);
        Assert.That(adapter.TryGetValue(1, out var value), Is.True);
        Assert.That(value, Is.SameAs(this._first));
        adapter[1] = this._second;
        Assert.That(raw, Has.Count.EqualTo(2));
        Assert.That(adapter, Has.Count.EqualTo(2));
        Assert.That(adapter[1], Is.SameAs(this._first));
        Assert.That(adapter.Remove(1), Is.True);
        Assert.That(raw, Has.Count.EqualTo(1));
        Assert.That(adapter[1], Is.SameAs(this._second));
        Assert.That(adapter.Remove(2), Is.False);
        Assert.That(adapter.ContainsKey(2), Is.False);
        Assert.That(adapter.TryGetValue(2, out _), Is.False);
        Assert.That(() => adapter[2], Throws.TypeOf<KeyNotFoundException>());
        Assert.That(() => adapter.Add(3, this._plain), Throws.ArgumentException);
        Assert.That(adapter.Keys, Is.EqualTo(new[] { 1 }));
        Assert.That(adapter.Values, Is.EqualTo(new[] { this._second }));
        adapter.Clear();
        Assert.That(raw, Is.Empty);
    }

    /// <summary>Both dictionaries handle whole pairs, too.</summary>
    /// <param name="ofEntries">If set to <c>true</c>, the dictionary of entries is tested.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void DictionariesHandlePairs(bool ofEntries)
    {
        IDictionary<int, Thing> adapter = ofEntries
            ? new CollectionToDictionaryAdapter<int, Thing, StoredThing, StoredEntry>(new List<StoredEntry>())
            : new DictionaryAdapter<int, Thing, StoredThing>(new Dictionary<int, StoredThing>());
        var pair = new KeyValuePair<int, Thing>(1, this._first);
        adapter.Add(pair);
        Assert.That(adapter.IsReadOnly, Is.False);
        Assert.That(adapter.Contains(pair), Is.True);
        Assert.That(adapter.Contains(new(1, this._second)), Is.False);
        Assert.That(adapter.Contains(new(2, this._first)), Is.False);
        var copy = new KeyValuePair<int, Thing>[2];
        adapter.CopyTo(copy, 1);
        Assert.That(copy, Is.EqualTo(new[] { default, pair }));
        Assert.That(adapter.Remove(new KeyValuePair<int, Thing>(1, this._second)), Is.False);
        Assert.That(adapter.Remove(new KeyValuePair<int, Thing>(1, this._plain)), Is.False);
        Assert.That(adapter.Remove(pair), Is.True);
        Assert.That(adapter, Has.Count.Zero);
        adapter.Add(pair);
        adapter.Clear();
        Assert.That(adapter, Has.Count.Zero);
    }

    /// <summary>ADP-06: The text always holds the current values.</summary>
    [Test]
    public void TextHoldsTheValues()
    {
        string? text = null;
        var adapter = new CollectionToStringAdapter<int>(null, value => text = value);
        Assert.That(adapter, Is.Empty);
        Assert.That(text, Is.Null, "Reading doesn't write.");
        adapter.Add(0);
        adapter.Add(1);
        adapter.Add(8);
        Assert.That(text, Is.EqualTo("0;1;8"));

        Assert.That(new CollectionToStringAdapter<int>(string.Empty, _ => { }), Is.Empty);

        adapter = new CollectionToStringAdapter<int>("9;10;11", value => text = value);
        Assert.That(adapter, Is.EqualTo(new[] { 9, 10, 11 }));
        Assert.That(adapter.Contains(10), Is.True);
        Assert.That(adapter.Remove(10), Is.True);
        Assert.That(text, Is.EqualTo("9;11"));
        text = "unchanged";
        Assert.That(adapter.Remove(10), Is.False);
        Assert.That(text, Is.EqualTo("unchanged"));

        adapter = new CollectionToStringAdapter<int>("7", value => text = value);
        adapter.Clear();
        Assert.That(text, Is.Empty);
        Assert.That(adapter, Has.Count.Zero);
        text = "unchanged";
        adapter.Clear();
        Assert.That(text, Is.Empty, "Clearing always writes, also without values.");
    }

    /// <summary>Empty parts are skipped, the separator can be another one, and the culture doesn't matter.</summary>
    [Test]
    [SetCulture("vi-VN")]
    public void TextDoesNotDependOnTheCulture()
    {
        var text = string.Empty;
        var adapter = new CollectionToStringAdapter<double>("|1.5||2|", value => text = value, "|");
        Assert.That(adapter, Is.EqualTo(new[] { 1.5, 2 }));
        adapter.Add(0.25);
        Assert.That(text, Is.EqualTo("1.5|2|0.25"));
    }

    private static string Describe(bool isSender, NotifyCollectionChangedEventArgs args)
        => $"{isSender} {args.Action} +{Join(args.NewItems)} -{Join(args.OldItems)}";

    private static string Join(System.Collections.IList? items) => string.Join(",", items?.Cast<string>() ?? []);
}

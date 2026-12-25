// <copyright file="JsonModelTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Tests;

using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Composition;
using HNMO.Interfaces;
using HNMO.Persistence.BasicModel;
using HNMO.Persistence.Json;
using AttributeDefinition = HNMO.Persistence.BasicModel.AttributeDefinition;

/// <summary>Tests how the stored objects are written to JSON and read from it (section 3.7, JSN-01 and JSN-02).</summary>
[TestFixture]
[NonParallelizable]
internal class JsonModelTests
{
    private static readonly Guid SomeId = new("01950000-cccc-7000-8000-000000000001");

    private static IEnumerable<Type> StoredTypes { get; } = typeof(Account).Assembly.GetTypes()
        .Where(x => x.Namespace == typeof(Account).Namespace && x.IsPublic && x.IsAssignableTo(typeof(IIdentifiable)) && x.GetConstructor(Type.EmptyTypes) is not null)
        .OrderBy(x => x.Name, StringComparer.Ordinal)
        .ToList();

    private static IEnumerable<Type> SharedTypes { get; } =
    [
        typeof(ItemDefinition), typeof(DropItemGroup), typeof(Skill), typeof(CharacterClass), typeof(ItemLevelBonusTable), typeof(ItemPriceDefinition), typeof(ItemSlotType), typeof(ItemOptionDefinition),
        typeof(ItemOptionType), typeof(ItemSetGroup), typeof(ItemOptionCombinationBonus), typeof(GameMapDefinition), typeof(MonsterDefinition), typeof(AttributeDefinition), typeof(MagicEffectDefinition),
    ];

    /// <summary>JSN-01: both characters get the class of the configuration.</summary>
    [Test]
    public void Jsn01ClassesComeFromTheConfiguration()
    {
        var account = new Account { Id = Guid.NewGuid(), LoginName = "test" };
        account.Characters.Add(new Character { Id = Guid.NewGuid(), Name = "a", CharacterClass = new CharacterClass { Id = SomeId, Name = "Dark Knight" } });
        account.Characters.Add(new Character { Id = Guid.NewGuid(), Name = "b", CharacterClass = account.Characters.First().CharacterClass });
        var json = Write(account);
        Assert.That(json, Does.Not.Contain("Dark Knight"));

        var configured = new CharacterClass { Id = SomeId, Name = "Dark Knight" };
        var handler = new IdReferenceHandler();
        handler.Current.AddReference(SomeId.ToString(), configured);
        var read = Read<Account>(json, handler)!;
        Assert.That((read.Id, read.LoginName), Is.EqualTo((account.Id, "test")));
        Assert.That(read.Characters.Select(x => x.Name), Is.EqualTo(new[] { "a", "b" }));
        Assert.That(read.Characters.Select(x => x.CharacterClass), Is.All.SameAs(configured));
        Assert.That(configured.Name.ToString(), Is.EqualTo("Dark Knight"));
    }

    /// <summary>JSN-02: only the outer objects are written whole.</summary>
    /// <param name="depth">The depth of the writer.</param>
    /// <param name="isWhole">If set to <c>true</c>, the object is expected.</param>
    [TestCase(0, true)]
    [TestCase(2, true)]
    [TestCase(3, true)]
    [TestCase(4, false)]
    [TestCase(9, false)]
    public void Jsn02DepthCounts(int depth, bool isWhole)
    {
        var converter = new OnlyWriteBelowRootConverter<Skill>();
        var options = new JsonSerializerOptions { ReferenceHandler = new IdReferenceHandler(), Converters = { new LocalizedStringJsonConverter(), converter } };
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            for (var i = 0; i < depth; i++)
            {
                writer.WriteStartArray();
            }

            converter.Write(writer, new Skill { Id = SomeId, Name = "Fire" }, options);
            for (var i = 0; i < depth; i++)
            {
                writer.WriteEndArray();
            }
        }

        var json = Encoding.UTF8.GetString(stream.ToArray()).Trim('[', ']');
        Assert.That(json, Does.StartWith($"{{\"$id\":\"{SomeId}\""));
        Assert.That(json, isWhole ? Does.Contain("\"Name\":\"Fire\"") : Is.EqualTo($"{{\"$id\":\"{SomeId}\"}}"));
        Assert.That(() => converter.Read(ref System.Runtime.CompilerServices.Unsafe.NullRef<Utf8JsonReader>(), typeof(Skill), options), Throws.TypeOf<NotImplementedException>());
    }

    /// <summary>Objects of 15 types are written whole only at the outside, also inside of an object of the same type.</summary>
    [Test]
    public void ObjectsInsideAreOnlyReferences()
    {
        var configuration = new GameConfiguration { Id = Guid.NewGuid() };
        var first = new GameMapDefinition { Id = Guid.NewGuid(), Name = "First" };
        var second = new GameMapDefinition { Id = Guid.NewGuid(), Name = "Second", SafezoneMap = first };
        first.SafezoneMap = second;
        configuration.Maps.Add(first);
        configuration.Maps.Add(second);

        var json = Write(configuration);
        using var document = JsonDocument.Parse(json);
        var maps = document.RootElement.GetProperty("maps").GetProperty("$values");
        Assert.That(maps.EnumerateArray().Select(x => x.GetProperty("Name").GetString()), Is.EqualTo(new[] { "First", "Second" }));
        Assert.That(JsonSerializer.Serialize(maps[0].GetProperty("safezoneMap")), Is.EqualTo($$"""{"$id":"{{second.Id}}"}"""));

        var read = Read<GameConfiguration>(json)!;
        Assert.That(read.Maps.First().SafezoneMap, Is.SameAs(read.Maps.Last()));
        Assert.That(read.Maps.Last().SafezoneMap, Is.SameAs(read.Maps.First()));
    }

    /// <summary>Each of the 15 types is only a reference inside of others, and the others are written whole.</summary>
    /// <param name="type">The type.</param>
    [TestCaseSource(nameof(StoredTypes))]
    public void FifteenTypesAreShared(Type type)
    {
        var value = (IIdentifiable)Activator.CreateInstance(type)!;
        value.Id = SomeId;
        var json = Write(new object[] { new object[] { new object[] { new object[] { value } } } });
        Assert.That(json.Contains("\"Id\"", StringComparison.Ordinal), Is.EqualTo(!SharedTypes.Contains(type)));
    }

    /// <summary>The same object outside again is a reference to the first one.</summary>
    [Test]
    public void ObjectIsWrittenOnce()
    {
        var skill = new Skill { Id = SomeId, Name = "Fire" };
        using var document = JsonDocument.Parse(Write(new List<Skill> { skill, skill }));
        Assert.That(JsonSerializer.Serialize(document.RootElement.GetProperty("$values")[1]), Is.EqualTo($$"""{"$ref":"{{SomeId}}"}"""));
    }

    /// <summary>What is written, read and written again is the same, for objects with random content of all types.</summary>
    /// <param name="type">The type.</param>
    [TestCaseSource(nameof(StoredTypes))]
    public void WrittenObjectsAreReadAgain(Type type)
    {
        for (var seed = 1; seed <= 5; seed++)
        {
            var value = new RandomModel(seed).Create(type, 4);
            var json = (string)this.Call(nameof(Write), type, value);
            var read = this.Call(nameof(ReadNew), type, json);
            Assert.That(read, Is.TypeOf(type));
            Assert.That(this.Call(nameof(Write), type, read), Is.EqualTo(json), $"Seed {seed}");
        }
    }

    /// <summary>At the outside, a shared object has all of its values, like every other object.</summary>
    /// <param name="type">The type.</param>
    [TestCaseSource(nameof(SharedTypes))]
    public void SharedObjectsAreWrittenWhole(Type type)
    {
        var value = new RandomModel(6).Create(type, 0);
        var options = new JsonSerializerOptions { WriteIndented = true, ReferenceHandler = new IdReferenceHandler(), Converters = { new LocalizedStringJsonConverter() } };
        Assert.That(this.Call(nameof(Write), type, value), Is.EqualTo(JsonSerializer.Serialize(value, type, options)));
    }

    /// <summary>Two different objects with the same identifier are written as one.</summary>
    /// <remarks>Unconfirmed.</remarks>
    [Test]
    public void SameIdentifierIsTheSameObject()
    {
        var account = new Account { Id = SomeId, Vault = new ItemStorage { Id = SomeId, Money = 77 } };
        Assert.That(ReadNew<Account>(Write(account))!.Vault, Is.Not.Null.And.Property("Money").Zero);
    }

    /// <summary>The generated converters know the same properties as the ones which look at the class while the server runs.</summary>
    /// <param name="type">The type.</param>
    [TestCaseSource(nameof(StoredTypes))]
    public void GeneratedConvertersAreTheSame(Type type)
    {
        var generated = ReferenceResolvingConverterRegistry.TryCreate(type, []);
        Assert.That(generated?.GetType().IsGenericType, Is.False);
        Assert.That(new ReferenceResolvingConverterFactory([]).CreateConverter(type, new()), Is.TypeOf(generated!.GetType()));
        var other = Activator.CreateInstance(typeof(ReferenceResolvingConverter<>).MakeGenericType(type), [Type.EmptyTypes]);
        Assert.That(PropertiesOf(other!), Is.EquivalentTo(PropertiesOf(generated)));

        static IEnumerable<ReferenceResolvingProperty> PropertiesOf(object converter) => ((IReadOnlyList<ReferenceResolvingProperty>)converter.GetType().GetProperty("Properties")!.GetValue(converter)!).ToList();
    }

    /// <summary>The factory makes converters for stored classes only.</summary>
    [Test]
    public void FactoryConvertsStoredClasses()
    {
        var factory = new ReferenceResolvingConverterFactory([]);
        Assert.That(StoredTypes.All(factory.CanConvert), Is.True);
        Assert.That(factory.CanConvert(typeof(Sample)), Is.True);
        Assert.That(factory.CreateConverter(typeof(Sample), new()), Is.TypeOf<ReferenceResolvingConverter<Sample>>());
        Assert.That(ReferenceResolvingConverterRegistry.TryCreate(typeof(Sample), []), Is.Null);
        var options = new JsonSerializerOptions { Converters = { new ReferenceResolvingConverterFactory(typeof(string)) } };
        var account = JsonSerializer.Deserialize<Account>($$"""{"$id":"{{SomeId}}","LoginName":"test","IsBot":true}""", options)!;
        Assert.That((account.LoginName, account.IsBot), Is.EqualTo((new Account().LoginName, true)), "A type is left out in generated converters, too.");
        Assert.That(new[] { typeof(IIdentifiable), typeof(string), typeof(DataModel.Entities.Account), typeof(SampleBase), typeof(SampleWithoutConstructor) }.Any(factory.CanConvert), Is.False);
    }

    /// <summary><c>$id</c> and <c>$ref</c> are the same, and an unknown object is made with its identifier.</summary>
    /// <param name="name">The name of the property.</param>
    [TestCase("$id")]
    [TestCase("$ref")]
    public void UnknownObjectsAreMade(string name)
    {
        var handler = new IdReferenceHandler();
        var read = Read<Sample>($$"""{"{{name}}":"{{SomeId}}","NUMBER":5,"unknown":{"a":[1,{"b":2}]},"text":"t"}""", handler)!;
        Assert.That((read.Id, read.Number, read.Text), Is.EqualTo((SomeId, 5, "t")));
        Assert.That(handler.Current.ResolveReference(SomeId.ToString()), Is.SameAs(read));
        Assert.That(Read<Sample>($$"""{"{{name}}":"{{SomeId}}","Number":6}""", handler), Is.SameAs(read));
        Assert.That((read.Number, read.Text), Is.EqualTo((6, "t")), "A second description adds to the object.");
    }

    /// <summary>An object with the identifier of an object of another type is an own object.</summary>
    [Test]
    public void OtherTypeWithTheSameIdentifierIsNotUsed()
    {
        var handler = new IdReferenceHandler();
        handler.Current.AddReference(SomeId.ToString(), new Skill { Id = SomeId });
        Assert.That(Read<Sample>($$"""{"$id":"{{SomeId}}"}""", handler), Is.TypeOf<Sample>().With.Property("Id").EqualTo(SomeId));
    }

    /// <summary>The identifier must come first.</summary>
    /// <param name="json">The JSON.</param>
    [TestCase("""{"Number":5}""")]
    [TestCase("""{"Number":5,"$id":"01950000-cccc-7000-8000-000000000001"}""")]
    [TestCase("{}")]
    public void IdentifierMustComeFirst(string json)
    {
        Assert.That(() => Read<Sample>(json), Throws.InvalidOperationException);
    }

    /// <summary>Something else than an object isn't accepted.</summary>
    /// <param name="json">The JSON.</param>
    [TestCase("5")]
    [TestCase("[]")]
    [TestCase("""{"$id":"5"}""")]
    [TestCase("""{"$id":5}""")]
    public void WrongJsonIsRefused(string json)
    {
        Assert.That(() => Read<Sample>(json), Throws.InstanceOf<JsonException>());
    }

    /// <summary>Lists are read with and without their description, and null changes only what can't be null.</summary>
    /// <param name="start">The start of a list.</param>
    /// <param name="end">The end of a list.</param>
    [TestCase("[", "]")]
    [TestCase("""{"$id":"9","$values":[""", "]}")]
    public void ListsAreRead(string start, string end)
    {
        var child = Guid.NewGuid();
        var read = Read<Sample>($$"""
            {"$id":"{{SomeId}}","Number":null,"Text":null,"Optional":null,
            "rawChildren":{{start}}{"$id":"{{child}}"},null,{"$ref":null},{"$ref":null,"Tags":[1],"Number":2},{"$ref":"{{child}}"}{{end}},
            "Tags":{{start}}7,7,9{{end}},"Fixed":{{start}}1,2{{end}},"Links":{{start}}{"$id":"{{child}}"}{{end}}}
            """)!;
        Assert.That((read.Number, read.Text, read.Optional), Is.EqualTo((0, "default", (int?)3)));
        Assert.That(read.Children.Single().Id, Is.EqualTo(child));
        Assert.That(read.Tags, Is.EqualTo(new[] { 7, 7, 9 }));
        Assert.That(read.Fixed, Is.EqualTo(new[] { 1, 2 }));
        Assert.That(read.Links, Is.EqualTo(new[] { read.Children.Single() }));
    }

    /// <summary>A list which is null stays as it was.</summary>
    [Test]
    public void NullIsNoList()
    {
        var read = Read<Sample>($$"""{"$id":"{{SomeId}}","rawChildren":null,"Tags":null,"Fixed":null}""")!;
        Assert.That((read.Children.Count, read.Tags.Count, read.Fixed), Is.EqualTo((0, 0, (object?)null)));
    }

    /// <summary>Constant elements are calculated and therefore not read.</summary>
    [Test]
    public void ConstantElementsAreLeftOut()
    {
        Assert.That(Read<Sample>($$"""{"$id":"{{SomeId}}","Element":{"Value":5},"Number":1}""")!, Has.Property("Element").Null.And.Property("Number").EqualTo(1));
    }

    /// <summary>Simple elements are read.</summary>
    [Test]
    public void SimpleElementsAreRead()
    {
        var value = new PowerUpDefinitionValue { Id = SomeId, ConstantValue = { Value = 5, AggregateType = AggregateType.Multiplicate } };
        var read = Read<PowerUpDefinitionValue>(Write(value))!;
        Assert.That((read.ConstantValue.Value, read.ConstantValue.AggregateType), Is.EqualTo((5f, AggregateType.Multiplicate)));
    }

    /// <summary>The size of the parts in which a stream gives its content doesn't matter.</summary>
    /// <param name="size">The size of a part.</param>
    [TestCase(1)]
    [TestCase(7)]
    [TestCase(16_384)]
    public void ContentComesInParts(int size)
    {
        var filler = string.Join(',', Enumerable.Range(0, 10_000).Select(x => $$"""{"x":[{{x}}]}"""));
        var json = $$"""{"$id":"{{SomeId}}","unknown":[{{filler}}],"Element":{"a":[{{filler}}]},"rawChildren":[{"$id":"{{Guid.NewGuid()}}","unknown":[{{filler}}]}],"Number":5}""";
        using var stream = new SlowStream(Encoding.UTF8.GetBytes(json), size);
        var read = new JsonObjectDeserializer().Deserialize<Sample>(stream, new IdReferenceHandler())!;
        Assert.That((read.Number, read.Children.Count), Is.EqualTo((5, 1)));
    }

    /// <summary>Each call has its own references, also at the same time.</summary>
    [Test]
    public void CallsDoNotShareTheirReferences()
    {
        var json = Write(new RandomModel(3).Create(typeof(Account), 4));
        var handler = new IdReferenceHandler();
        var first = Read<Account>(json, handler);
        Assert.That(Read<Account>(json, handler), Is.SameAs(first));
        Assert.That(Read<Account>(json), Is.Not.SameAs(first));
        var read = Enumerable.Range(0, 64).AsParallel().Select(_ => (Account)Read<Account>(json)!).ToList();
        Assert.That(read.Distinct(ReferenceEqualityComparer.Instance).Count(), Is.EqualTo(64));
        Assert.That(read.SelectMany(x => x.Characters).Distinct(ReferenceEqualityComparer.Instance).Count(), Is.EqualTo(64 * first!.Characters.Count));
    }

    /// <summary>The references of a call stay with it, also when it goes on in another thread.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AsyncCallsKeepTheirReferencesAsync()
    {
        var skills = Enumerable.Range(0, 300).Select(x => new Skill { Id = Guid.NewGuid(), Number = (short)x, Name = $"Skill {x}" }).ToList();
        var expected = Write(skills);
        var written = await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            using var stream = new SlowStream([], 1);
            await new JsonObjectSerializer().SerializeAsync(skills, stream, new IdReferenceHandler()).ConfigureAwait(false);
            Assert.That(stream.Writes, Is.GreaterThan(1));
            return Encoding.UTF8.GetString(stream.Written.ToArray());
        })).ConfigureAwait(false);
        Assert.That(written, Is.All.EqualTo(expected));
    }

    /// <summary>Writing can be cancelled.</summary>
    [Test]
    public void WritingCanBeCancelled()
    {
        using var stream = new SlowStream([], 1);
        Assert.That(async () => await new JsonObjectSerializer().SerializeAsync(new Account(), stream, new IdReferenceHandler(), new(true)).ConfigureAwait(false), Throws.InstanceOf<OperationCanceledException>());
    }

    /// <summary>A call inside of another one has its own references, and the outer one goes on with its own.</summary>
    [Test]
    public void CallsCanBeInsideOfOthers()
    {
        var child = Guid.NewGuid();
        var inner = new NestedConverter(() => Read<Sample>($$"""{"$id":"{{SomeId}}","Number":1}""")!.Number);
        var read = WithConverter(inner, () => Read<Sample>($$"""{"$id":"{{SomeId}}","Moment":"now","Number":5,"rawChildren":[{"$id":"{{child}}"}],"Links":[{"$ref":"{{child}}"}]}"""))!;
        Assert.That((read.Moment.Year, read.Number), Is.EqualTo((1, 5)));
        Assert.That(read.Links.Single(), Is.SameAs(read.Children.Single()));
    }

    /// <summary>A derived class can have its own converters, which the others don't get.</summary>
    [Test]
    public void DerivedClassHasItsOwnOptions()
    {
        var json = $$"""{"$id":"{{SomeId}}","Moment":"later"}""";
        for (var i = 0; i < 2; i++)
        {
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
            Assert.That(new LaterDeserializer().Deserialize<Sample>(stream, new IdReferenceHandler())!.Moment, Is.EqualTo(DateTime.MaxValue));
            Assert.That(() => Read<Sample>(json), Throws.InstanceOf<JsonException>());
        }
    }

    /// <summary>The objects behind a connection are read as the stored class, each of them once (section 5.6 of the generators).</summary>
    [Test]
    public void ConnectedObjectsAreRead()
    {
        var part = Guid.NewGuid();
        var read = Read<Whole>($$$"""{"$id":"{{{SomeId}}}","JoinedParts":[{"Part":{"$id":"{{{Guid.NewGuid()}}}"}}],"Parts":[{"$id":"{{{part}}}"},{"$ref":"{{{part}}}"}],"Tags":[4,4]}""")!;
        Assert.That(read.Parts.Single(), Is.TypeOf<StoredPart>().And.Property("Id").EqualTo(part));
        Assert.That(read.JoinedParts, Is.Empty);
        Assert.That(new ReferenceResolvingConverter<Whole>().Properties.Select(x => (x.JsonName, x.ValueType, x.IsCollection)), Is.EquivalentTo(new[]
        {
            ("Id", typeof(Guid), false), ("Parts", typeof(StoredPart), true), ("More", typeof(StoredPart), true), ("RawTags", typeof(int), true),
        }));
    }

    /// <summary>All stored classes are registered.</summary>
    [Test]
    public void StoredClassesAreRegistered()
    {
        var registry = (IPersistentTypeRegistry)Activator.CreateInstance(typeof(Account).Assembly.GetCustomAttribute<PersistentTypeRegistryAttribute>()!.RegistryType)!;
        Assert.That(StoredTypes, Is.SubsetOf(registry.Types.Select(x => x.Type)));
    }

    /// <summary>Converters which are registered later are used, too.</summary>
    [Test]
    public void RegisteredConvertersAreUsed()
    {
        var json = $$"""{"$id":"{{SomeId}}","Moment":"later"}""";
        Assert.That(() => Read<Sample>(json), Throws.InstanceOf<JsonException>());
        Assert.That(WithConverter(new LaterConverter(), () => Read<Sample>(json))!.Moment, Is.EqualTo(DateTime.MaxValue));
        json = json.Replace("Moment", "CreateDate", StringComparison.Ordinal);
        Assert.That(WithConverter(new LaterConverter(), () => Read<Character>(json))!.CreateDate, Is.EqualTo(DateTime.MaxValue), "Generated converters use them, too.");
        json = json.Replace("CreateDate", "Moment", StringComparison.Ordinal);
        Assert.That(() => Read<Sample>(json), Throws.InstanceOf<JsonException>());
    }

    /// <summary>The short forms do the same.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ShortFormsAreTheSameAsync()
    {
        var account = new RandomModel(4).Create(typeof(Account), 3);
        using var stream = new MemoryStream();
        await ((DataModel.Entities.Account)account).ToJsonAsync(stream).ConfigureAwait(false);
        Assert.That(Encoding.UTF8.GetString(stream.ToArray()), Is.EqualTo(Write((Account)account)));
        stream.Position = 0;
        Assert.That(Write(stream.FromJson<Account>()!), Is.EqualTo(Write((Account)account)));
    }

    private static string Write<T>(T value)
    {
        using var stream = new MemoryStream();
        new JsonObjectSerializer().Serialize(value, stream, new IdReferenceHandler());
        Assert.That(stream.ToArray(), Does.Contain((byte)'\n').Or.Length.LessThan(3));
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static T? Read<T>(string json, IdReferenceHandler? handler = null)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        return new JsonObjectDeserializer().Deserialize<T>(stream, handler ?? new IdReferenceHandler());
    }

    private static T? ReadNew<T>(string json) => Read<T>(json);

    private static T WithConverter<T>(JsonConverter converter, Func<T> read)
    {
        var before = JsonConverterRegistry.Converters.ToList();
        try
        {
            JsonConverterRegistry.RegisterConverter(converter);
            return read();
        }
        finally
        {
            JsonConverterRegistry.ClearConverters();
            before.ForEach(JsonConverterRegistry.RegisterConverter);
        }
    }

    private object Call(string name, Type type, object value)
        => this.GetType().GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(type).Invoke(null, [value])!;

    /// <summary>A stored class which has all kinds of properties.</summary>
    internal class Sample : IIdentifiable
    {
        public Guid Id { get; set; }

        public int Number { get; set; } = 99;

        public int? Optional { get; set; } = 3;

        public string? Text { get; set; } = "default";

        public DateTime Moment { get; set; }

        [JsonPropertyName("rawChildren")]
        public ICollection<Sample> RawChildren { get; } = new List<Sample>();

        [JsonIgnore]
        public ICollection<Sample> Children => this.RawChildren;

        public ICollection<int> Tags { get; } = new List<int>();

        public ICollection<int>? Fixed { get; protected set; }

        public ICollection<Sample> Links { get; } = new List<Sample>();

        public ConstantElement? Element { get; set; }
    }

    /// <summary>A part which a stored class connects to a whole.</summary>
    internal class Part : IIdentifiable
    {
        public Guid Id { get; set; }
    }

    /// <summary>The stored class of a part.</summary>
    internal sealed class StoredPart : Part;

    /// <summary>The connection of a whole and a part.</summary>
    internal sealed class PartLink
    {
        public StoredPart? Part { get; set; }
    }

    /// <summary>A stored class with connections and with a list which has a raw form.</summary>
    internal sealed class Whole : IIdentifiable
    {
        public Guid Id { get; set; }

        public ICollection<PartLink> JoinedParts { get; } = new List<PartLink>();

        public ICollection<Part> Parts { get; } = new List<Part>();

        public ICollection<PartLink> JoinedMore { get; } = new List<PartLink>();

        public ICollection<Part> More { get; set; } = new List<Part>();

        public ICollection<int> RawTags { get; } = new List<int>();

        public ICollection<int> Tags => this.RawTags;
    }

    private abstract class SampleBase : Sample;

    private sealed class SampleWithoutConstructor(int number) : Sample
    {
        public int Given { get; } = number;
    }

    private sealed class LaterConverter : JsonConverter<DateTime>
    {
        public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => DateTime.MaxValue;

        public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options) => throw new NotSupportedException();
    }

    private sealed class LaterDeserializer : JsonObjectDeserializer
    {
        protected override void Configure(JsonSerializerOptions options) => options.Converters.Add(new LaterConverter());
    }

    private sealed class NestedConverter(Func<int> getYear) : JsonConverter<DateTime>
    {
        public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => new(getYear(), 1, 1);

        public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options) => throw new NotSupportedException();
    }

    private sealed class SlowStream(byte[] content, int size) : MemoryStream(content)
    {
        public List<byte> Written { get; } = [];

        public int Writes { get; private set; }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(5, cancellationToken).ConfigureAwait(false);
            this.Writes++;
            this.Written.AddRange(buffer.ToArray());
        }

        public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, Math.Min(count, size));

        public override int Read(Span<byte> buffer) => base.Read(buffer[..Math.Min(buffer.Length, size)]);
    }

    private sealed class RandomModel(int seed)
    {
        private readonly Random _random = new(seed);
        private readonly List<object> _objects = [];

        public object Create(Type type, int depth)
        {
            if (this._random.Next(3) == 0 && this._objects.Where(x => x.GetType() == type).ToList() is { Count: > 0 } known)
            {
                return known[this._random.Next(known.Count)];
            }

            var value = (IIdentifiable)Activator.CreateInstance(type)!;
            value.Id = this.CreateId();
            this._objects.Add(value);
            foreach (var property in type.GetProperties().Where(x => x.Name != "Id" && x.GetIndexParameters().Length == 0 && x.GetCustomAttribute<JsonIgnoreAttribute>() is null && !Attribute.IsDefined(x, typeof(TransientAttribute), true)))
            {
                this.Fill(value, property, depth);
            }

            return value;
        }

        private void Fill(object value, PropertyInfo property, int depth)
        {
            if (property.GetValue(value) is System.Collections.IEnumerable list and not string and not byte[])
            {
                var element = property.PropertyType.GetGenericArguments().Single();
                for (var i = this._random.Next(3); i > 0 && (depth > 0 || element.IsValueType); i--)
                {
                    var item = this.CreateValue(element, depth);
                    if (item is null || !list.Cast<object>().Contains(item))
                    {
                        typeof(ICollection<>).MakeGenericType(element).GetMethod("Add")!.Invoke(list, [item]);
                    }
                }
            }
            else if (property.GetSetMethod() is not null && this.CreateValue(property.PropertyType, depth) is { } content)
            {
                property.SetValue(value, content);
            }
        }

        private object? CreateValue(Type type, int depth)
        {
            type = Nullable.GetUnderlyingType(type) ?? type;
            return type switch
            {
                _ when type.IsEnum => Enum.ToObject(type, this._random.Next(1, 4)),
                _ when type == typeof(Guid) => this.CreateId(),
                _ when type == typeof(string) => $"text \"{this._random.Next()}\" ộ",
                _ when type == typeof(LocalizedString) => new LocalizedString($"text {this._random.Next()}"),
                _ when type == typeof(DateTime) => new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(this._random.Next()),
                _ when type == typeof(DateOnly) => new DateOnly(2026, 1, 1).AddDays(this._random.Next(1000)),
                _ when type == typeof(TimeOnly) => new TimeOnly(this._random.Next(24), this._random.Next(60)),
                _ when type == typeof(TimeSpan) => TimeSpan.FromSeconds(this._random.Next()),
                _ when type == typeof(bool) => true,
                _ when type == typeof(byte[]) => this._random.GetItems<byte>([1, 2, 200], 5),
                _ when type == typeof(SimpleElement) => null,
                _ when type.IsPrimitive || type == typeof(decimal) => Convert.ChangeType(this._random.Next(1, 100), type, null),
                _ when type.IsAssignableTo(typeof(IIdentifiable)) => depth > 0 ? this.Create(type, depth - 1) : null,
                _ => throw new NotSupportedException(type.ToString()),
            };
        }

        private Guid CreateId()
        {
            var bytes = new byte[16];
            this._random.NextBytes(bytes);
            return new(bytes);
        }
    }
}

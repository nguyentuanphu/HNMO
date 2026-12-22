// <copyright file="DataSourceReferenceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.InMemory.Tests;

using System.Text.Json;
using System.Text.Json.Serialization;
using HNMO.Interfaces;
using HNMO.Persistence.BasicModel;
using HNMO.Persistence.Json;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>Tests references to objects of the configuration (section 3.7).</summary>
[TestFixture]
internal class DataSourceReferenceTests
{
    private readonly Skill _skill = new() { Id = Guid.NewGuid(), Name = "Fire" };
    private GameConfigurationDataSource _source = null!;
    private JsonSerializerOptions _options = null!;

    /// <summary>Loads a configuration with a skill.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using (var context = provider.CreateNewContext())
        {
            var configuration = context.CreateNew<DataModel.Configuration.GameConfiguration>();
            configuration.Skills.Add(this._skill);

            // It has a value without an identifier.
            configuration.MagicEffects.Add(new MagicEffectDefinition { Id = Guid.NewGuid(), Duration = new PowerUpDefinitionValue { Id = Guid.NewGuid(), ConstantValue = { Value = 5 } } });
        }

        this._source = new GameConfigurationDataSource(NullLogger<GameConfigurationDataSource>.Instance, provider);
        await this._source.GetOwnerAsync().ConfigureAwait(false);
        this._options = new JsonSerializerOptions { ReferenceHandler = new ByDataSourceReferenceHandler(this._source), Converters = { new LocalizedStringJsonConverter() } };
    }

    /// <summary>Removes the source.</summary>
    [TearDown]
    public void TearDown() => this._source.Dispose();

    /// <summary>A setting has only the reference to the skill, and finds it again.</summary>
    [Test]
    public void SettingsReferToTheConfiguration()
    {
        var json = JsonSerializer.Serialize(new Settings { First = this._skill, Second = this._skill }, this._options);
        Assert.That(json, Is.EqualTo($$$"""{"$id":"1","First":{"$ref":"{{{this._skill.Id}}}"},"Second":{"$ref":"{{{this._skill.Id}}}"}}"""));
        var read = JsonSerializer.Deserialize<Settings>(json, this._options)!;
        Assert.That(new[] { read.First, read.Second }, Is.All.SameAs(this._skill));
    }

    /// <summary>An object which isn't in the configuration is written whole.</summary>
    [Test]
    public void OtherObjectsAreWritten()
    {
        var json = JsonSerializer.Serialize(new Settings { First = new Skill { Id = Guid.NewGuid(), Name = "Ice" }, Second = new Skill { Name = "Wind" } }, this._options);
        Assert.That(json, Does.Contain("Ice").And.Contain("Wind").And.Contain("\"$id\":\"3\""));
    }

    /// <summary>An unknown object is an error.</summary>
    /// <param name="reference">The reference.</param>
    [TestCase("01950000-cccc-7000-8000-000000000001")]
    [TestCase("1")]
    [TestCase("00000000-0000-0000-0000-000000000000")]
    public void UnknownObjectsAreErrors(string reference)
    {
        var resolver = new ByDataSourceReferenceHandler(this._source).CreateResolver();
        resolver.AddReference(reference, this._skill);
        Assert.That(() => resolver.ResolveReference(reference), Throws.TypeOf<KeyNotFoundException>());
        Assert.That(resolver.ResolveReference(this._skill.Id.ToString()), Is.SameAs(this._skill));
    }

    /// <summary>As a fallback, the source finds the objects of the configuration, but every other one is an error, too.</summary>
    /// <remarks>Unconfirmed: that is what the two rules of section 3.7 say together. So an account can't be read this way.</remarks>
    [Test]
    public void FallbackKnowsOnlyTheConfiguration()
    {
        var resolver = new MultipleSourceReferenceResolver(new IdReferenceResolver(), new ByDataSourceReferenceResolver(this._source));
        Assert.That(resolver.ResolveReference(this._skill.Id.ToString()), Is.SameAs(this._skill));
        Assert.That(() => resolver.ResolveReference(Guid.NewGuid().ToString()), Throws.TypeOf<KeyNotFoundException>());
    }

    private sealed class Settings
    {
        public Skill? First { get; set; }

        public Skill? Second { get; set; }
    }
}

// <copyright file="LocalizedStringResourcesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces.Tests;

using System.Globalization;
using System.Resources;
using System.Threading;

/// <summary>
/// Tests for the registry of resources and for texts which come from resources.
/// The registry lives as long as the process, so every test uses names and types of its own.
/// </summary>
[TestFixture]
internal class LocalizedStringResourcesTests
{
    /// <summary>DM-065 for the names of sources.</summary>
    /// <param name="name">The invalid name.</param>
    [TestCase(null)]
    [TestCase("")]
    [TestCase(" \t")]
    [TestCase("Map/Names")]
    [TestCase("Map|Names")]
    public void InvalidNamesAreRejected(string? name)
    {
        var resources = new TestResourceManager();
        Assert.That(() => LocalizedStringResources.Register(name!, resources), Throws.TypeOf<ArgumentException>());
        Assert.That(LocalizedStringResources.TryGetName(resources, out var found), Is.False);
        Assert.That(found, Is.Null);
    }

    [Test]
    public void NameBelongsToOneSource()
    {
        var name = NewName();
        var resources = new TestResourceManager();
        Assert.That(() => LocalizedStringResources.Register(name, null!), Throws.TypeOf<ArgumentNullException>());
        Assert.That(LocalizedStringResources.TryResolve($"{name}/a", out _, out _), Is.False);

        LocalizedStringResources.Register(name, resources);
        Assert.That(() => LocalizedStringResources.Register(name, resources), Throws.Nothing);
        Assert.That(() => LocalizedStringResources.Register(name, new TestResourceManager()), Throws.TypeOf<InvalidOperationException>());
        Assert.That(LocalizedStringResources.TryGetName(resources, out var found));
        Assert.That(found, Is.EqualTo(name));
        Assert.That(LocalizedStringResources.TryResolve($"{name}/a", out var source, out _));
        Assert.That(source, Is.SameAs(resources));
        Assert.That(LocalizedStringResources.TryResolve($"{name.ToUpperInvariant()}/a", out _, out _), Is.False);
    }

    /// <summary>DM-065 for the source keys.</summary>
    [Test]
    public void OnlyRegisteredSourcesAreResolved()
    {
        var name = NewName();
        var resources = new TestResourceManager();
        LocalizedStringResources.Register(name, resources);

        Assert.That(LocalizedStringResources.KeySeparator, Is.EqualTo('/'));
        Assert.That(LocalizedStringResources.CreateSourceKey(name, "a/b"), Is.EqualTo($"{name}/a/b"));
        Assert.That(LocalizedStringResources.TryResolve($"{name}/a/b", out var source, out var key));
        Assert.That((source, key), Is.EqualTo((resources, "a/b")));

        foreach (var invalid in new[] { null, string.Empty, "/", name, $"{name}/", $"/{name}", $"/{name}/a", "Unknown/Lorencia" })
        {
            Assert.That(LocalizedStringResources.TryResolve(invalid, out source, out key), Is.False, invalid);
            Assert.That(source, Is.Null);
            Assert.That(key, Is.Null);
        }
    }

    /// <summary>When several threads want the same name, one gets it. Nothing else is lost.</summary>
    [Test]
    public void ThreadsCanRegisterAtOnce()
    {
        const int threads = 8;
        const int count = 200;
        var shared = Enumerable.Range(0, count).Select(_ => NewName()).ToArray();
        var own = Enumerable.Range(0, threads).Select(_ => Enumerable.Range(0, count).Select(_ => (Name: NewName(), Source: new TestResourceManager())).ToArray()).ToArray();
        var winners = new int[count];
        using var start = new Barrier(threads);

        var tasks = own.Select(entries => Task.Factory.StartNew(
            () =>
            {
                start.SignalAndWait();
                for (var i = 0; i < count; i++)
                {
                    LocalizedStringResources.Register(entries[i].Name, entries[i].Source);
                    Assert.That(LocalizedStringResources.TryGetName(entries[i].Source, out var name) && name == entries[i].Name);
                    try
                    {
                        LocalizedStringResources.Register(shared[i], new TestResourceManager());
                        Interlocked.Increment(ref winners[i]);
                    }
                    catch (InvalidOperationException)
                    {
                        // Another thread was first.
                    }
                }
            },
            TaskCreationOptions.LongRunning)).ToArray();
        Task.WaitAll(tasks);

        Assert.That(winners, Is.All.EqualTo(1));
        foreach (var (name, expected) in own.SelectMany(x => x))
        {
            Assert.That(LocalizedStringResources.TryResolve($"{name}/a", out var source, out _));
            Assert.That(source, Is.SameAs(expected));
        }
    }

    [Test]
    public void TextHasAllTranslationsOfItsSource()
    {
        var resources = new TestResourceManager
        {
            [string.Empty, "a"] = "Sword",
            [string.Empty, "b"] = "Shield",
            [string.Empty, "empty"] = string.Empty,
            ["vi", "a"] = "Kiếm",
            ["fr-FR", "a"] = "Épée",
            ["fr-FR", "b"] = string.Empty,
            ["fr-FR", "c"] = "Seul",
        };

        Assert.That(resources.AvailableCultures.Select(x => x.Name), Is.EqualTo(new[] { "fr-FR", "vi" }));
        Assert.That(resources.GetLocalizedString("a").Value, Is.EqualTo("Sword||fr-FR=Épée||vi=Kiếm"));
        Assert.That(resources.GetLocalizedString("b").Value, Is.EqualTo("Shield"));
        Assert.That(resources.GetLocalizedString("empty").Value, Is.Empty);
        Assert.That(() => resources.GetLocalizedString("c"), Throws.TypeOf<ArgumentException>());
        Assert.That(() => resources.GetLocalizedString("d"), Throws.TypeOf<ArgumentException>());

        var name = NewName();
        LocalizedStringResources.Register(name, resources);
        var text = resources.GetLocalizedString("a");
        Assert.That(text.Value, Is.EqualTo($"Sword||fr-FR=Épée||vi=Kiếm||@src={name}/a||@stamp={text.ComputeContentHash()}"));
        Assert.That(text.IsUnchangedSinceSourceStamp);
    }

    [Test]
    public void ResourceFilesAreRead()
    {
        Assert.That(SampleTexts.ResourceManager.AvailableCultures.Select(x => x.Name), Is.EqualTo(new[] { "vi" }));

        var text = LocalizedString.FromResource(() => SampleTexts.Greeting);
        Assert.That(text.Value, Is.EqualTo($"Hello||vi=Xin chào||@src=SampleTexts/Greeting||@stamp={text.ComputeContentHash()}"));
        text = LocalizedString.FromResource(() => SampleTexts.OnlyEnglish);
        Assert.That(text.Value, Is.EqualTo($"Only here||@src=SampleTexts/OnlyEnglish||@stamp={text.ComputeContentHash()}"));
        Assert.That(LocalizedStringResources.TryGetName(SampleTexts.ResourceManager, out var name));
        Assert.That(name, Is.EqualTo("SampleTexts"));
    }

    [Test]
    public void RegisteredNameIsKept()
    {
        var name = NewName();
        LocalizedStringResources.Register(name, NamedTexts.ResourceManager);
        Assert.That(LocalizedString.FromResource(() => NamedTexts.Title).SourceKey, Is.EqualTo($"{name}/Title"));
        Assert.That(LocalizedStringResources.TryResolve("NamedTexts/Title", out _, out _), Is.False);
    }

    [Test]
    public void OtherExpressionsAreNoResources()
    {
        var local = "a";
        Assert.That(() => LocalizedString.FromResource(() => "a"), Throws.TypeOf<ArgumentException>());
        Assert.That(() => LocalizedString.FromResource(() => local), Throws.TypeOf<ArgumentException>());
        Assert.That(() => LocalizedString.FromResource(() => string.Concat("a", local)), Throws.TypeOf<ArgumentException>());
    }

    [Test]
    public void SourceGivesTheCurrentText()
    {
        var name = NewName();
        var resources = new TestResourceManager { [string.Empty, "a"] = "Sword" };
        LocalizedStringResources.Register(name, resources);
        var text = resources.GetLocalizedString("a").WithTranslation(new("vi"), "changed");
        resources[string.Empty, "a"] = "Blade";

        Assert.That(text.GetFromSource(), Is.EqualTo(resources.GetLocalizedString("a")));
        Assert.That(text.GetFromSource()?.ValueInNeutralLanguage, Is.EqualTo("Blade"));
        Assert.That(new LocalizedString("Sword").GetFromSource(), Is.Null);
        Assert.That(new LocalizedString($"Sword||@src={NewName()}/a").GetFromSource(), Is.Null);
        Assert.That(default(LocalizedString).GetFromSource(), Is.Null);
        Assert.That(() => new LocalizedString($"Sword||@src={name}/b").GetFromSource(), Throws.TypeOf<ArgumentException>());
    }

    private static string NewName() => $"source {Guid.NewGuid()}";

    private static class NamedTexts
    {
        public static ResourceManager ResourceManager { get; } = new TestResourceManager { [string.Empty, nameof(Title)] = "Title" };

        public static string Title => ResourceManager.GetString(nameof(Title))!;
    }
}

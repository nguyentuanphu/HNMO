// <copyright file="ReferenceResolverTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Tests;

using HNMO.Persistence.BasicModel;
using HNMO.Persistence.Json;

/// <summary>Tests how objects are found by their references (section 3.7).</summary>
[TestFixture]
internal class ReferenceResolverTests
{
    /// <summary>Stored objects are known by their identifier, and the others get numbers.</summary>
    [Test]
    public void ReferencesAreIdentifiersOrNumbers()
    {
        var resolver = new IdReferenceResolver();
        var skill = new Skill { Id = Guid.NewGuid() };
        var first = new object();
        Assert.That((resolver.GetReference(skill, out var isKnown), isKnown), Is.EqualTo((skill.Id.ToString(), false)));
        Assert.That((resolver.GetReference(skill, out isKnown), isKnown), Is.EqualTo((skill.Id.ToString(), true)));
        Assert.That((resolver.GetReference(first, out isKnown), isKnown), Is.EqualTo(("1", false)));
        Assert.That((resolver.GetReference(new object(), out isKnown), isKnown), Is.EqualTo(("2", false)));
        Assert.That((resolver.GetReference(first, out isKnown), isKnown), Is.EqualTo(("1", true)));
        Assert.That(resolver.ResolveReference(skill.Id.ToString()), Is.SameAs(skill));
        Assert.That(resolver.ResolveReference("1"), Is.SameAs(first));
        Assert.That(resolver.ResolveReference("3"), Is.Null);
        Assert.That(resolver.ResolveReference(Guid.NewGuid().ToString()), Is.Null);
    }

    /// <summary>Lists with the same content are different objects.</summary>
    [Test]
    public void OtherObjectsAreComparedByReference()
    {
        var resolver = new IdReferenceResolver();
        resolver.GetReference(new Pair(1), out _);
        Assert.That((resolver.GetReference(new Pair(1), out var isKnown), isKnown), Is.EqualTo(("2", false)));
    }

    /// <summary>Added objects are found, also with capital letters.</summary>
    [Test]
    public void AddedObjectsAreFound()
    {
        var resolver = new IdReferenceResolver();
        var skill = new Skill { Id = Guid.NewGuid() };
        resolver.AddReference(skill.Id.ToString(), skill);
        resolver.AddReference("7", this);
        Assert.That(resolver.ResolveReference(skill.Id.ToString().ToUpperInvariant()), Is.SameAs(skill));
        Assert.That(resolver.ResolveReference("7"), Is.SameAs(this));
    }

    /// <summary>If an identifier is added twice, the last object counts.</summary>
    /// <remarks>Unconfirmed.</remarks>
    [Test]
    public void LastObjectCounts()
    {
        var resolver = new IdReferenceResolver();
        var last = new Skill { Id = Guid.NewGuid(), Name = "Last" };
        resolver.AddReference(last.Id.ToString(), new Skill { Id = last.Id });
        resolver.AddReference(last.Id.ToString(), last);
        Assert.That(resolver.ResolveReference(last.Id.ToString()), Is.SameAs(last));
    }

    /// <summary>The empty identifier belongs to nobody.</summary>
    [Test]
    public void EmptyIdentifierIsNobody()
    {
        var resolver = new IdReferenceResolver();
        resolver.AddReference(Guid.Empty.ToString(), new Skill());
        Assert.That(resolver.ResolveReference(Guid.Empty.ToString()), Is.Null);
        resolver.GetReference(new Skill(), out _);
        Assert.That((resolver.GetReference(new Skill(), out var isKnown), isKnown), Is.EqualTo((Guid.Empty.ToString(), false)));
    }

    /// <summary>A handler has the same resolver all the time.</summary>
    [Test]
    public void HandlerKeepsItsResolver()
    {
        var handler = new IdReferenceHandler();
        Assert.That(handler.CreateResolver(), Is.SameAs(handler.CreateResolver()).And.SameAs(((IIdReferenceHandler)handler).Current).And.InstanceOf<IdReferenceResolver>());
    }

    /// <summary>The first resolver which knows an object counts, and only the main one gets new objects.</summary>
    [Test]
    public void SeveralResolversAreAskedInOrder()
    {
        var resolvers = new[] { new IdReferenceResolver(), new IdReferenceResolver(), new IdReferenceResolver() };
        var both = new[] { new Skill { Id = Guid.NewGuid() }, new Skill { Id = Guid.NewGuid() }, new Skill { Id = Guid.NewGuid() } };
        var resolver = new MultipleSourceReferenceResolver(resolvers[0], resolvers[1], resolvers[2]);
        resolvers[2].AddReference("a", both[2]);
        Assert.That(resolver.ResolveReference("a"), Is.SameAs(both[2]));
        resolvers[1].AddReference("a", both[1]);
        Assert.That(resolver.ResolveReference("a"), Is.SameAs(both[1]));
        resolver.AddReference("a", both[0]);
        Assert.That(resolver.ResolveReference("a"), Is.SameAs(both[0]));
        Assert.That(resolvers.Select(x => x.ResolveReference("a")), Is.EqualTo(both));
        Assert.That(resolver.ResolveReference("b"), Is.Null);

        Assert.That(resolver.GetReference(both[1], out var isKnown), Is.EqualTo(both[1].Id.ToString()));
        Assert.That(isKnown, Is.False);
        Assert.That(resolvers.Select(x => x.ResolveReference(both[1].Id.ToString())), Is.EqualTo(new[] { both[1], null, null }));
    }

    private sealed record Pair(int Value);
}

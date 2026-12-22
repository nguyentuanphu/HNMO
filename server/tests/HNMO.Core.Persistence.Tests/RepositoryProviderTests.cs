// <copyright file="RepositoryProviderTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Tests;

using System.Threading;

/// <summary>Tests the <see cref="BaseRepositoryProvider"/> with the vectors REP-01 to REP-03.</summary>
[TestFixture]
public class RepositoryProviderTests
{
    /// <summary>REP-01: The first requests at the same time initialize the provider only once.</summary>
    [Test]
    public void ProviderIsInitializedOnce()
    {
        for (var round = 0; round < 50; round++)
        {
            var provider = new Provider(typeof(Thing));
            var found = new IRepository?[8];
            Parallel.For(0, 8, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i => found[i] = provider.GetRepository(typeof(Thing)));
            Assert.That(provider.Initializations, Is.EqualTo(1));
            Assert.That(found.Distinct(), Is.EqualTo(new[] { provider.Repository }));
        }
    }

    /// <summary>REP-02: The repository of a stored type is found with the type of the model, too, and the other way around.</summary>
    /// <param name="registered">The registered type.</param>
    /// <param name="requested">The requested type.</param>
    /// <param name="isFound">If set to <c>true</c>, it is found.</param>
    [TestCase(typeof(Stored.Thing), typeof(Thing), true)]
    [TestCase(typeof(Stored.Thing), typeof(Stored.Thing), true)]
    [TestCase(typeof(Thing), typeof(Stored.Thing), true)]
    [TestCase(typeof(Thing), typeof(StoredThing), false, Description = "It has another name.")]
    [TestCase(typeof(StoredThing), typeof(Thing), false, Description = "It has another name.")]
    [TestCase(typeof(Thing), typeof(Uri), false, Description = "REP-03")]
    public void RepositoryIsFoundByName(Type registered, Type requested, bool isFound)
    {
        var provider = new Provider(registered);
        Assert.That(provider.GetRepository(requested), isFound ? Is.SameAs(provider.Repository) : Is.Null);
    }

    /// <summary>REP-02 with the real classes.</summary>
    [Test]
    public void RepositoryOfTheAccountsIsFound()
    {
        var provider = new Provider(typeof(BasicModel.Account));
        Assert.That(provider.GetRepository(typeof(DataModel.Entities.Account)), Is.SameAs(provider.Repository));
        Assert.That(provider.GetRepository<DataModel.Entities.Account>(), Is.TypeOf<RepositoryAdapter<DataModel.Entities.Account>>());
        Assert.That(provider.GetRepository(typeof(BasicModel.Character)), Is.Null);
    }

    /// <summary>A repository never answers for another stored type of the same name, and the registered type itself comes first.</summary>
    /// <param name="registered">The registered types.</param>
    /// <param name="requested">The requested type.</param>
    /// <param name="expected">The index of the expected repository, or -1.</param>
    [TestCase(new[] { typeof(Stored.Thing) }, typeof(Other.Thing), -1)]
    [TestCase(new[] { typeof(Thing), typeof(Stored.Thing) }, typeof(Thing), 0)]
    [TestCase(new[] { typeof(Stored.Thing), typeof(Thing) }, typeof(Thing), 1)]
    [TestCase(new[] { typeof(Thing), typeof(Stored.Thing) }, typeof(Stored.Thing), 1)]
    [TestCase(new[] { typeof(Stored.Thing), typeof(Third.Thing) }, typeof(Stored.Thing), 0)]
    [TestCase(new[] { typeof(Stored.Thing), typeof(Third.Thing) }, typeof(Third.Thing), 1)]
    [TestCase(new[] { typeof(Stored.Thing), typeof(Other.Thing) }, typeof(Thing), 0, Description = "The first one counts.")]
    [TestCase(new[] { typeof(Other.Thing), typeof(Stored.Thing) }, typeof(Thing), 0, Description = "The first one counts.")]
    [TestCase(new[] { typeof(Thing) }, typeof(Third.Thing), 0, Description = "Two steps down.")]
    [TestCase(new[] { typeof(Third.Thing) }, typeof(Thing), 0, Description = "Two steps up.")]
    public void EachStoredTypeHasItsOwnRepository(Type[] registered, Type requested, int expected)
    {
        var provider = new Provider(registered);
        Assert.That(provider.GetRepository(requested), expected < 0 ? Is.Null : Is.SameAs(provider.Repositories[expected]));
    }

    /// <summary>REP-02: The generic request gives an adapter, which hands everything on.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GenericRequestGivesAnAdapterAsync()
    {
        var provider = new Provider(typeof(Stored.Thing));
        var thing = new Stored.Thing { Id = Guid.NewGuid() };
        provider.Repository.Things.Add(thing);
        var repository = provider.GetRepository<Thing>()!;
        Assert.That(repository, Is.TypeOf<RepositoryAdapter<Thing>>());
        Assert.That(await repository.GetByIdAsync(thing.Id).ConfigureAwait(false), Is.SameAs(thing));
        Assert.That(await repository.GetByIdAsync(Guid.NewGuid()).ConfigureAwait(false), Is.Null);
        Assert.That(await repository.GetAllAsync().ConfigureAwait(false), Is.EqualTo(new[] { thing }));
        Assert.That(await ((IRepository)repository).GetByIdAsync(thing.Id).ConfigureAwait(false), Is.SameAs(thing));
        Assert.That(await ((IRepository)repository).GetAllAsync().ConfigureAwait(false), Is.EqualTo(new[] { thing }));
        Assert.That(await repository.DeleteAsync(thing).ConfigureAwait(false), Is.True);
        Assert.That(await repository.DeleteAsync(thing.Id).ConfigureAwait(false), Is.False);
        Assert.That(provider.GetRepository<Uri>(), Is.Null);
    }

    /// <summary>A special repository is given as it is.</summary>
    [Test]
    public void SpecialRepositoryIsGivenAsItIs()
    {
        var provider = new Provider(typeof(Stored.Thing));
        Assert.That(provider.GetRepository<Thing, ThingRepository>(), Is.SameAs(provider.Repository));
        Assert.That(provider.GetRepository<Uri, ThingRepository>(), Is.Null);
        Assert.That(
            () => provider.GetRepository<Thing, IDisposable>(),
            Throws.TypeOf<RepositoryNotFoundException>().With.Message.EqualTo("Repository for type HNMO.Persistence.Tests.Thing does not implement System.IDisposable."));
    }

    /// <summary>REP-03: The messages.</summary>
    [Test]
    public void MessagesOfTheExceptions()
    {
        Assert.That(new RepositoryNotFoundException(typeof(Uri)).Message, Is.EqualTo("Repository for type System.Uri not found."));
        Assert.That(new RepositoryNotFoundException(typeof(Uri), typeof(IDisposable)).Message, Is.EqualTo("Repository for type System.Uri does not implement System.IDisposable."));
        var inner = new InvalidOperationException();
        Assert.That(new RepositoryNotFoundException("text", inner), Has.Message.EqualTo("text").And.InnerException.SameAs(inner));
        Assert.That(new RepositoryNotFoundException("text"), Has.Message.EqualTo("text").And.InnerException.Null);
        Assert.That(new RepositoryNotFoundException().Message, Is.Not.Empty);
        Assert.That(typeof(RepositoryNotFoundException).IsDefined(typeof(SerializableAttribute), false), Is.True);
        Assert.That(typeof(RepositoryNotFoundException).GetConstructors(), Has.Length.EqualTo(5));
        Assert.That(typeof(RepositoryNotFoundException).BaseType, Is.EqualTo(typeof(Exception)));
    }

    private sealed class Provider(params Type[] registered) : BaseRepositoryProvider
    {
        private int _initializations;

        public ThingRepository[] Repositories { get; } = [.. registered.Select(_ => new ThingRepository())];

        public ThingRepository Repository => this.Repositories[0];

        public int Initializations => this._initializations;

        protected override void Initialize()
        {
            Interlocked.Increment(ref this._initializations);
            Thread.Sleep(1);
            for (var i = 0; i < registered.Length; i++)
            {
                this.RegisterRepository(registered[i], this.Repositories[i]);
            }
        }
    }

    private sealed class ThingRepository : IRepository
    {
        public List<object> Things { get; } = [];

        public ValueTask<object?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(this.Things.FirstOrDefault(x => x.GetId() == id));

        public ValueTask<bool> DeleteAsync(object obj) => ValueTask.FromResult(this.Things.Remove(obj));

        public ValueTask<bool> DeleteAsync(Guid id) => ValueTask.FromResult(this.Things.RemoveAll(x => x.GetId() == id) > 0);

        public ValueTask<System.Collections.IEnumerable> GetAllAsync(CancellationToken cancellationToken = default)
            => ValueTask.FromResult<System.Collections.IEnumerable>(this.Things);
    }
}

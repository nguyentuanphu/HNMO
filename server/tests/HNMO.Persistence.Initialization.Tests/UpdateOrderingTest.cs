// <copyright file="UpdateOrderingTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using HNMO.DataModel.Configuration;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization.Updates;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Tests the dependency ordering of configuration updates.
/// </summary>
[TestFixture]
internal class UpdateOrderingTest
{
    /// <summary>
    /// Tests that an update which depends on another update is applied after it,
    /// regardless of the input order.
    /// </summary>
    [Test]
    public void DependencyIsAppliedFirst()
    {
        var first = new StubUpdatePlugIn(new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc));
        var second = new StubUpdatePlugIn(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), dependsOn: new[] { first.Key });

        var ordered = DataUpdateService.OrderByDependencies(new IConfigurationUpdatePlugIn[] { second, first }, new Dictionary<Guid, int>());

        Assert.That(ordered.Select(up => up.Key), Is.EqualTo(new[] { first.Key, second.Key }));
    }

    /// <summary>
    /// Tests that independent updates are ordered by their creation date.
    /// </summary>
    [Test]
    public void IndependentUpdatesAreOrderedByCreationDate()
    {
        var newer = new StubUpdatePlugIn(new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc));
        var older = new StubUpdatePlugIn(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        var ordered = DataUpdateService.OrderByDependencies(new IConfigurationUpdatePlugIn[] { newer, older }, new Dictionary<Guid, int>());

        Assert.That(ordered.Select(up => up.Key), Is.EqualTo(new[] { older.Key, newer.Key }));
    }

    /// <summary>
    /// Tests that independent updates are ordered by their last update date,
    /// so that a version bump is applied after newer updates.
    /// </summary>
    [Test]
    public void IndependentUpdatesAreOrderedByUpdatedAt()
    {
        var createdLater = new StubUpdatePlugIn(new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc));
        var updatedLater = new StubUpdatePlugIn(
            new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc));

        var ordered = DataUpdateService.OrderByDependencies(new IConfigurationUpdatePlugIn[] { updatedLater, createdLater }, new Dictionary<Guid, int>());

        Assert.That(ordered.Select(up => up.Key), Is.EqualTo(new[] { createdLater.Key, updatedLater.Key }));
    }

    /// <summary>
    /// Tests that an already installed dependency doesn't need to be part of the batch.
    /// </summary>
    [Test]
    public void InstalledDependencyIsAccepted()
    {
        var installedKey = Guid.NewGuid();
        var update = new StubUpdatePlugIn(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), dependsOn: new[] { installedKey });

        var ordered = DataUpdateService.OrderByDependencies(new IConfigurationUpdatePlugIn[] { update }, new Dictionary<Guid, int> { [installedKey] = 1 });

        Assert.That(ordered.Select(up => up.Key), Is.EqualTo(new[] { update.Key }));
    }

    /// <summary>
    /// Tests that a dependency which is neither installed nor part of the batch is reported.
    /// </summary>
    [Test]
    public void MissingDependencyThrows()
    {
        var missingKey = Guid.NewGuid();
        var update = new StubUpdatePlugIn(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), dependsOn: new[] { missingKey });

        Assert.Throws<MissingUpdateDependencyException>(() => DataUpdateService.OrderByDependencies(new IConfigurationUpdatePlugIn[] { update }, new Dictionary<Guid, int>()));
    }

    /// <summary>
    /// Tests that a circular dependency between updates is reported.
    /// </summary>
    [Test]
    public void CircularDependencyThrows()
    {
        var first = new StubUpdatePlugIn(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var second = new StubUpdatePlugIn(new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc), dependsOn: new[] { first.Key });
        first.DependsOn = new UpdateDependency[] { second.Key };

        Assert.Throws<CircularUpdateDependencyException>(() => DataUpdateService.OrderByDependencies(new IConfigurationUpdatePlugIn[] { first, second }, new Dictionary<Guid, int>()));
    }

    /// <summary>
    /// Tests that a versioned dependency is accepted when the required version is installed.
    /// </summary>
    [Test]
    public void InstalledMinVersionIsAccepted()
    {
        var installedKey = Guid.NewGuid();
        var update = new StubUpdatePlugIn(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        update.DependsOn = new[] { new UpdateDependency(installedKey, 2) };

        var ordered = DataUpdateService.OrderByDependencies(
            new IConfigurationUpdatePlugIn[] { update },
            new Dictionary<Guid, int> { [installedKey] = 2 });

        Assert.That(ordered.Select(up => up.Key), Is.EqualTo(new[] { update.Key }));
    }

    /// <summary>
    /// Tests that a versioned dependency is accepted when its bump is part of the batch,
    /// and that the bump is applied first.
    /// </summary>
    [Test]
    public void PendingMinVersionBumpIsAppliedFirst()
    {
        var dependency = new StubUpdatePlugIn(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        dependency.Version = 2;
        var update = new StubUpdatePlugIn(new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc));
        update.DependsOn = new[] { new UpdateDependency(dependency.Key, 2) };

        var ordered = DataUpdateService.OrderByDependencies(
            new IConfigurationUpdatePlugIn[] { update, dependency },
            new Dictionary<Guid, int> { [dependency.Key] = 1 });

        Assert.That(ordered.Select(up => up.Key), Is.EqualTo(new[] { dependency.Key, update.Key }));
    }

    /// <summary>
    /// Tests that a versioned dependency is reported when the installed version is too old
    /// and no sufficient bump is part of the batch.
    /// </summary>
    [Test]
    public void OutdatedInstalledMinVersionThrows()
    {
        var installedKey = Guid.NewGuid();
        var update = new StubUpdatePlugIn(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        update.DependsOn = new[] { new UpdateDependency(installedKey, 2) };

        Assert.Throws<MissingUpdateDependencyException>(() => DataUpdateService.OrderByDependencies(
            new IConfigurationUpdatePlugIn[] { update },
            new Dictionary<Guid, int> { [installedKey] = 1 }));
    }

    /// <summary>
    /// Tests that a versioned dependency is reported when the batched bump is too old.
    /// </summary>
    [Test]
    public void InsufficientPendingMinVersionThrows()
    {
        var dependency = new StubUpdatePlugIn(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var update = new StubUpdatePlugIn(new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc));
        update.DependsOn = new[] { new UpdateDependency(dependency.Key, 2) };

        Assert.Throws<MissingUpdateDependencyException>(() => DataUpdateService.OrderByDependencies(
            new IConfigurationUpdatePlugIn[] { update, dependency },
            new Dictionary<Guid, int>()));
    }

    /// <summary>
    /// B109: when an update throws <see cref="ConfigurationUpdateBlockedException"/>, direct and transitive dependents
    /// are skipped without calling their apply logic, while independent updates still run.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BlockedUpdateSkipsDirectAndTransitiveDependentsAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using (var setup = provider.CreateNewContext())
        {
            setup.CreateNew<GameConfiguration>();
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var applied = new List<Guid>();
        var blocker = new StubUpdatePlugIn(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc))
        {
            OnApply = (_, _) => throw new ConfigurationUpdateBlockedException("BlockedTest", "cannot apply safely"),
        };
        var directDependent = new StubUpdatePlugIn(new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc), dependsOn: [blocker.Key]);
        directDependent.OnApply = (_, _) =>
        {
            applied.Add(directDependent.Key);
            return ValueTask.CompletedTask;
        };
        var transitiveDependent = new StubUpdatePlugIn(new DateTime(2026, 1, 3, 0, 0, 0, DateTimeKind.Utc), dependsOn: [directDependent.Key])
        {
            OnApply = (_, _) => throw new AssertionException("Transitive dependent must be skipped when ancestor is blocked."),
        };
        var independent = new StubUpdatePlugIn(new DateTime(2026, 1, 4, 0, 0, 0, DateTimeKind.Utc));
        independent.OnApply = (_, _) =>
        {
            applied.Add(independent.Key);
            return ValueTask.CompletedTask;
        };

        var service = new DataUpdateService(provider, new PlugInManager(null, new NullLoggerFactory(), null, null));
        var progress = new List<(Guid Key, bool Completed)>();
        await service.ApplyUpdatesAsync([transitiveDependent, independent, directDependent, blocker], new Progress<(Guid, bool)>(progress.Add)).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(applied, Is.EqualTo(new[] { independent.Key }));
            Assert.That(service.BlockedUpdates, Has.Count.EqualTo(1));
            Assert.That(service.BlockedUpdates[0].UpdateName, Is.EqualTo("BlockedTest"));
            Assert.That(progress.Any(p => p.Key == directDependent.Key || p.Key == transitiveDependent.Key), Is.False);
        });
    }

    /// <summary>
    /// B109: when a versioned dependency already has v1 installed and its v2 bump is blocked,
    /// an update requiring v2 is still skipped.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BlockedVersionBumpSkipsDependentRequiringMinVersionAsync()
    {
        var bump = new StubUpdatePlugIn(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc))
        {
            Version = 2,
            OnApply = (_, _) => throw new ConfigurationUpdateBlockedException("BumpV2", "blocked"),
        };
        var provider = new InMemoryPersistenceContextProvider();
        using (var setup = provider.CreateNewContext())
        {
            setup.CreateNew<GameConfiguration>();
            var oldMarker = setup.CreateNew<ConfigurationUpdate>();
            oldMarker.Key = bump.Key;
            oldMarker.Version = 1;
            oldMarker.InstalledAt = DateTime.UtcNow;
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var dependentRan = false;
        var dependent = new StubUpdatePlugIn(new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc))
        {
            DependsOn = new[] { new UpdateDependency(bump.Key, 2) },
            OnApply = (_, _) =>
            {
                dependentRan = true;
                return ValueTask.CompletedTask;
            },
        };

        var service = new DataUpdateService(provider, new PlugInManager(null, new NullLoggerFactory(), null, null));
        await service.ApplyUpdatesAsync([dependent, bump], new Progress<(Guid, bool)>()).ConfigureAwait(false);

        Assert.That(dependentRan, Is.False);
        Assert.That(service.BlockedUpdates, Has.Count.EqualTo(1));
    }

    /// <summary>
    /// A configurable update stub with a unique key.
    /// </summary>
    private sealed class StubUpdatePlugIn : IConfigurationUpdatePlugIn
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="StubUpdatePlugIn"/> class.
        /// </summary>
        /// <param name="createdAt">The creation date.</param>
        /// <param name="updatedAt">The date of the last change, if different from the creation date.</param>
        /// <param name="dependsOn">The keys of the updates this stub depends on.</param>
        public StubUpdatePlugIn(DateTime createdAt, DateTime? updatedAt = null, params Guid[] dependsOn)
        {
            this.CreatedAt = createdAt;
            this.UpdatedAt = updatedAt ?? createdAt;
            this.DependsOn = dependsOn.Select(key => (UpdateDependency)key).ToList();
        }

        /// <inheritdoc />
        public Guid Key { get; } = Guid.NewGuid();

        /// <inheritdoc />
        public string DataInitializationKey => "test";

        /// <inheritdoc />
        public string Name => this.Key.ToString();

        /// <inheritdoc />
        public string Description => string.Empty;

        /// <inheritdoc />
        public bool IsMandatory => false;

        /// <inheritdoc />
        public DateTime CreatedAt { get; }

        /// <inheritdoc />
        public DateTime UpdatedAt { get; }

        /// <inheritdoc />
        public int Version { get; set; } = 1;

        /// <inheritdoc />
        public IEnumerable<UpdateDependency> DependsOn { get; set; }

        /// <summary>Gets or sets the optional apply callback for test behavior.</summary>
        public Func<IContext, GameConfiguration, ValueTask>? OnApply { get; set; }

        /// <inheritdoc />
        public ValueTask ApplyUpdateAsync(IContext context, GameConfiguration gameConfiguration) =>
            this.OnApply?.Invoke(context, gameConfiguration) ?? ValueTask.CompletedTask;
    }
}

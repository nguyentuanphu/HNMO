// <copyright file="Chunk5PersistenceHelpersTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using System.Threading;
using HNMO.DataModel.Composition;
using Microsoft.EntityFrameworkCore;
using Npgsql;

/// <summary>Tests <see cref="AggregateParts"/> owned-type skipping and <see cref="PostgresBootstrap"/> transient retry helpers.</summary>
[TestFixture]
internal sealed class Chunk5PersistenceHelpersTests
{
    /// <summary>Retries transient XX000 errors with doubled backoff until succeeding.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ExecuteWithTransientRetryRetriesXx000AndSucceedsAsync()
    {
        var attempts = 0;
        var delays = new List<TimeSpan>();

        await PostgresBootstrap.ExecuteWithTransientRetryAsync(
            _ =>
            {
                attempts++;
                if (attempts < 3)
                {
                    throw CreatePgException("XX000", "tuple concurrently updated");
                }

                return Task.CompletedTask;
            },
            maxAttempts: 4,
            initialDelay: TimeSpan.FromMilliseconds(5),
            delay: (span, _) =>
            {
                delays.Add(span);
                return Task.CompletedTask;
            }).ConfigureAwait(false);

        Assert.That(attempts, Is.EqualTo(3));
        Assert.That(delays, Is.EqualTo(new[] { TimeSpan.FromMilliseconds(5), TimeSpan.FromMilliseconds(10) }));
    }

    /// <summary>Rethrows non-transient errors immediately without retrying.</summary>
    [Test]
    public void ExecuteWithTransientRetryRethrowsNonTransientImmediately()
    {
        var attempts = 0;
        var ex = Assert.ThrowsAsync<PostgresException>(async () =>
            await PostgresBootstrap.ExecuteWithTransientRetryAsync(
                _ =>
                {
                    attempts++;
                    throw CreatePgException("42501", "permission denied");
                },
                maxAttempts: 4,
                initialDelay: TimeSpan.FromMilliseconds(5),
                delay: (_, _) => Task.CompletedTask).ConfigureAwait(false));

        Assert.That(ex!.SqlState, Is.EqualTo("42501"));
        Assert.That(attempts, Is.EqualTo(1));
    }

    /// <summary>Rethrows transient XX000 once maxAttempts is reached.</summary>
    [Test]
    public void ExecuteWithTransientRetryStopsAtMaxAttempts()
    {
        var attempts = 0;
        Assert.ThrowsAsync<PostgresException>(async () =>
            await PostgresBootstrap.ExecuteWithTransientRetryAsync(
                _ =>
                {
                    attempts++;
                    throw CreatePgException("XX000", "internal error");
                },
                maxAttempts: 3,
                initialDelay: TimeSpan.FromMilliseconds(1),
                delay: (_, _) => Task.CompletedTask).ConfigureAwait(false));

        Assert.That(attempts, Is.EqualTo(3));
    }

    /// <summary>AggregateParts skips owned types and non-entity navigation targets instead of throwing.</summary>
    [Test]
    public void AggregatePartsSkipsOwnedAndNonEntityTypes()
    {
        using var context = new OwnedModelContext();
        var root = new SampleRoot
        {
            Id = Guid.NewGuid(),
            Owned = new SampleOwned { Value = "owned" },
            Child = new SampleChild { Id = Guid.NewGuid(), Label = "child" },
        };

        var entries = AggregateParts.GetEntries(context, root);
        Assert.That(entries.Select(e => e.Entity), Is.EqualTo(new object[] { root.Child, root }));
    }

    private static PostgresException CreatePgException(string sqlState, string message)
        => new(message, "ERROR", "ERROR", sqlState);

    private sealed class OwnedModelContext : DbContext
    {
        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
            => optionsBuilder.UseNpgsql("Host=localhost;Database=unused_offline_model");

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<SampleRoot>(b =>
            {
                b.HasKey(x => x.Id);
                b.OwnsOne(x => x.Owned);
                b.HasOne(x => x.Child).WithMany().HasForeignKey("ChildId");
            });
            modelBuilder.Entity<SampleChild>().HasKey(x => x.Id);
        }
    }

    private sealed class SampleRoot
    {
        public Guid Id { get; set; }

        [MemberOfAggregate]
        public SampleOwned? Owned { get; set; }

        [MemberOfAggregate]
        public SampleChild? Child { get; set; }
    }

    private sealed class SampleOwned
    {
        public string Value { get; set; } = string.Empty;
    }

    private sealed class SampleChild
    {
        public Guid Id { get; set; }

        public string Label { get; set; } = string.Empty;
    }
}

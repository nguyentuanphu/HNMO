// <copyright file="SaveErrorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using System.Collections.Generic;
using System.IO;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

/// <summary>Tests what the errors of a save mean, and the stack of the contexts.</summary>
[TestFixture]
public class SaveErrorTests
{
    /// <summary>CTX-14 (updated for Batch #54 Item 11): only database conflicts and deadlocks are retried; code faults never are.</summary>
    [Test]
    public void SomeErrorsAreTriedAgain()
    {
        Exception[] transient =
        [
            new DbUpdateConcurrencyException(),
            new PersistenceConflictException("text", new DbUpdateConcurrencyException()),
            CreateError(PostgresErrorCodes.SerializationFailure),
            CreateError(PostgresErrorCodes.DeadlockDetected),
            new DbUpdateException("text", CreateError(PostgresErrorCodes.SerializationFailure)),
            new PersistenceConflictException("text", new DbUpdateException("text", CreateError(PostgresErrorCodes.DeadlockDetected))),
        ];
        Exception[] others =
        [
            new ObjectDisposedException("name"),
            CreateError("23505"),
            new PersistenceConflictException("text", CreateError("23505")),
            new PersistenceConflictException("text"),
            new DbUpdateException("text", CreateError("23505")),
            new ArgumentException("text"),
            new ArgumentNullException("name"),
            new NullReferenceException(),
            new IndexOutOfRangeException(),
            new KeyNotFoundException(),
            new InvalidOperationException(),
            new OperationCanceledException(),
            new NpgsqlException("text"),
            new InvalidOperationException("text", new NpgsqlException("text")),
            new InvalidOperationException("text", new TimeoutException("text")),
            new InvalidOperationException("text", CreateError(PostgresErrorCodes.SerializationFailure)),
            new PersistenceConflictException("text", new InvalidOperationException("text", new NpgsqlException("text"))),
            new PersistenceConflictException("text", new InvalidOperationException("text", new TimeoutException("text"))),
        ];
        Assert.That(transient.Where(x => !SaveErrors.IsTransient(x)), Is.Empty);
        Assert.That(others.Where(SaveErrors.IsTransient), Is.Empty);
    }

    /// <summary>CTX-15.</summary>
    [Test]
    public void DatabaseRejectsSomeSaves()
    {
        Exception[] rejected = [new DbUpdateConcurrencyException(), CreateError("23505"), CreateError("23503"), CreateError("40001"), CreateError("40P01")];
        Exception[] unknown = [CreateError("55P03"), CreateError("53300"), new NpgsqlException("text", new IOException()), new InvalidOperationException()];
        Assert.That(rejected.Where(x => !SaveErrors.IsRejected(x) || !SaveErrors.IsRejected(new DbUpdateException("text", new InvalidOperationException("text", x)))), Is.Empty);
        Assert.That(unknown.Where(x => SaveErrors.IsRejected(x) || SaveErrors.IsRejected(new DbUpdateException("text", x))), Is.Empty);
    }

    /// <summary>CTX-06.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FlowsHaveTheirOwnContextsAsync()
    {
        var stack = new ContextStack();
        using var first = CreateContext();
        using var second = CreateContext();
        using var third = CreateContext();
        Assert.That(stack.GetCurrentContext(), Is.Null);
        var outer = stack.UseContext(first);
        var inner = stack.UseContext(second);
        Assert.That(outer.Dispose, Throws.InvalidOperationException);
        Assert.That(stack.GetCurrentContext(), Is.SameAs(second));
        await Task.Run(() =>
        {
            Assert.That(stack.GetCurrentContext(), Is.SameAs(second));
            using var usage = stack.UseContext(third);
            Assert.That(stack.GetCurrentContext(), Is.SameAs(third));
        }).ConfigureAwait(false);
        Assert.That(stack.GetCurrentContext(), Is.SameAs(second));
        inner.Dispose();
        inner.Dispose();
        Assert.That(stack.GetCurrentContext(), Is.SameAs(first));
        outer.Dispose();
        Assert.That(stack.GetCurrentContext(), Is.Null);
    }

    private static EntityFrameworkContext CreateContext() => new(new DbContext(new DbContextOptionsBuilder().Options), new TestRepositories(), NullLogger<EntityFrameworkContext>.Instance);

    private static PostgresException CreateError(string state) => new("text", "ERROR", "ERROR", state);
}

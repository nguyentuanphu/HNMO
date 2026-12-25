// <copyright file="TestRepositories.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using System.Collections;
using System.Collections.Generic;
using System.Threading;

/// <summary>Gives the same object for each request of its type, and writes down which context asked.</summary>
internal sealed class TestRepositories : IContextAwareRepositoryProvider
{
    /// <summary>Gets the objects.</summary>
    public Dictionary<Type, object> Objects { get; } = [];

    /// <summary>Gets the contexts which asked.</summary>
    public List<IContext?> Contexts { get; } = [];

    /// <inheritdoc />
    public IContextStack ContextStack { get; } = new ContextStack();

    /// <inheritdoc />
    public IRepository? GetRepository(Type objectType) => this.Objects.TryGetValue(objectType, out var item) ? new Repository(this, item) : null;

    /// <inheritdoc />
    public IRepository<T>? GetRepository<T>()
        where T : class
        => throw new NotSupportedException();

    /// <inheritdoc />
    public TRepository? GetRepository<T, TRepository>()
        where T : class
        where TRepository : class
        => throw new NotSupportedException();

    private sealed class Repository(TestRepositories owner, object item) : IRepository
    {
        public ValueTask<object?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
        {
            owner.Contexts.Add(owner.ContextStack.GetCurrentContext());
            return ValueTask.FromResult(item.GetId() == id ? item : null);
        }

        public ValueTask<IEnumerable> GetAllAsync(CancellationToken cancellationToken = default)
        {
            owner.Contexts.Add(owner.ContextStack.GetCurrentContext());
            return ValueTask.FromResult<IEnumerable>(new[] { item });
        }

        public ValueTask<bool> DeleteAsync(object obj) => throw new NotSupportedException();

        public ValueTask<bool> DeleteAsync(Guid id) => throw new NotSupportedException();
    }
}

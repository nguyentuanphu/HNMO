// <copyright file="DataSourceBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Collections;
using System.Threading;
using Microsoft.Extensions.Logging;

/// <summary>Holds an object with all objects which belong to it, and the context which loaded them.</summary>
/// <typeparam name="TOwner">The type of the owner.</typeparam>
/// <param name="logger">The logger.</param>
/// <param name="contextProvider">The provider of the contexts.</param>
/// <remarks>
/// A disposed source is the same as one without an owner (section 4.2). So a load which is running meanwhile, or comes later, brings an owner again.
/// Unconfirmed: the signatures of the protected members.
/// </remarks>
public abstract class DataSourceBase<TOwner>(ILogger logger, IPersistenceContextProvider contextProvider) : IDataSource<TOwner>
    where TOwner : class
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private volatile State? _state;
    private bool _isInvalid;

    /// <summary>Gets the logger.</summary>
    protected ILogger Logger { get; } = logger;

    /// <summary>Gets the provider of the contexts.</summary>
    protected IPersistenceContextProvider ContextProvider { get; } = contextProvider;

    /// <summary>Gets the types which belong to an owner, with their objects.</summary>
    protected abstract IReadOnlyDictionary<Type, Func<TOwner, IEnumerable>> TypeToEnumerables { get; }

    /// <inheritdoc />
    public async ValueTask<TOwner> GetOwnerAsync(Guid ownerId = default, CancellationToken cancellationToken = default)
        => (await this.LoadAsync(ownerId, cancellationToken).ConfigureAwait(false)).Owner;

    /// <inheritdoc />
    async ValueTask<object> IDataSource.GetOwnerAsync(Guid ownerId, CancellationToken cancellationToken)
        => await this.GetOwnerAsync(ownerId, cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask<IContext> GetContextAsync(CancellationToken cancellationToken = default)
        => (this._state ?? await this.LoadAsync(Guid.Empty, cancellationToken).ConfigureAwait(false)).Context;

    /// <inheritdoc />
    public bool IsSupporting(Type type) => this._state?.Context.IsSupporting(type) is true;

    /// <inheritdoc />
    public IEnumerable GetAll(Type type)
    {
        if (this._state is not { } state)
        {
            return Array.Empty<object>();
        }

        for (var current = type; current is not null; current = current.BaseType)
        {
            if (this.TypeToEnumerables.TryGetValue(current, out var getObjects))
            {
                return getObjects(state.Owner);
            }
        }

        return Array.Empty<object>();
    }

    /// <inheritdoc />
    public IEnumerable<T> GetAll<T>() => this.GetAll(typeof(T)).OfType<T>();

    /// <inheritdoc />
    public object? Get(Guid id)
    {
        this._lock.Wait();
        try
        {
            return this._state is { } state
                ? this.TypeToEnumerables.Values.SelectMany(x => x(state.Owner).Cast<object>()).FirstOrDefault(x => x.GetId() == id)
                : null;
        }
        finally
        {
            this._lock.Release();
        }
    }

    /// <inheritdoc />
    public ValueTask DiscardChangesAsync(CancellationToken cancellationToken = default)
        => this.ResetAsync(state => state.Context.HasChanges, false, cancellationToken);

    /// <inheritdoc />
    public ValueTask ForceDiscardChangesAsync(CancellationToken cancellationToken = default)
        => this.ResetAsync(_ => true, false, cancellationToken);

    /// <inheritdoc />
    public ValueTask InvalidateAsync(CancellationToken cancellationToken = default)
        => this.ResetAsync(state => !state.Context.HasChanges, true, cancellationToken);

    /// <inheritdoc />
    public void Dispose()
    {
        this.Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Creates the context which loads an owner. It must not use this source, because the source is locked meanwhile.</summary>
    /// <returns>The context.</returns>
    protected abstract IContext CreateNewContext();

    /// <summary>Checks a loaded owner. If it throws, the owner isn't kept. It must not use this source, because the source is locked meanwhile.</summary>
    /// <param name="owner">The owner.</param>
    protected virtual void ValidateOwner(TOwner owner)
    {
    }

    /// <summary>Forgets the owner and its context.</summary>
    /// <param name="disposing">If set to <c>true</c>, the source is disposed by its owner.</param>
    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
        {
            this.Reset();
        }
    }

    private async ValueTask<State> LoadAsync(Guid ownerId, CancellationToken cancellationToken)
    {
        await this._lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (this._state is { } state && !(this._isInvalid && !state.Context.HasChanges) && (ownerId == Guid.Empty || state.Owner.GetId() == ownerId))
            {
                return state;
            }

            this.Reset();
            return this._state = await this.LoadNewAsync(ownerId, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            this._lock.Release();
        }
    }

    private async ValueTask<State> LoadNewAsync(Guid ownerId, CancellationToken cancellationToken)
    {
        var context = this.CreateNewContext();
        try
        {
            var owner = ownerId == Guid.Empty
                ? (await context.GetAsync<TOwner>(cancellationToken).ConfigureAwait(false)).FirstOrDefault()
                : await context.GetByIdAsync<TOwner>(ownerId, cancellationToken).ConfigureAwait(false);
            this.ValidateOwner(owner ?? throw new OwnerNotFoundException(typeof(TOwner), ownerId));
            return new(owner, context);
        }
        catch
        {
            context.Dispose();
            throw;
        }
    }

    private async ValueTask ResetAsync(Func<State, bool> condition, bool invalidate, CancellationToken cancellationToken)
    {
        await this._lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (this._state is not { } state)
            {
                return;
            }

            this._isInvalid |= invalidate;
            if (condition(state))
            {
                this.Reset();
            }
        }
        finally
        {
            this._lock.Release();
        }
    }

    private void Reset()
    {
        this._isInvalid = false;
        Interlocked.Exchange(ref this._state, null)?.Context.Dispose();
    }

    private sealed record State(TOwner Owner, IContext Context);
}

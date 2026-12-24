// <copyright file="SiegeStorage.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.CastleSiege;

using System.Collections.Concurrent;
using System.Reflection;
using HNMO.Persistence;

/// <summary>Gives everything on to the real storage. It tells what is opened and saved, and saves can wait or fail.</summary>
internal class SiegeStorage : DispatchProxy
{
    /// <summary>What the data of players is called here. Other data has the name of its type.</summary>
    public const string PlayerData = "player";

    private object _inner = null!;
    private SiegeStorage _root = null!;
    private string _kind = string.Empty;

    /// <summary>Gets the kinds of data which were opened.</summary>
    public ConcurrentQueue<string> Opened { get; } = [];

    /// <summary>Gets or sets what says whether a kind of data can be saved.</summary>
    public Func<string, bool> CanSave { get; set; } = _ => true;

    /// <summary>Gets or sets what a save has to wait for.</summary>
    public Func<string, Task> Saving { get; set; } = _ => Task.CompletedTask;

    /// <summary>Gets or sets what happens after a save.</summary>
    public Action<string>? Saved { get; set; }

    /// <summary>Gets or sets a value indicating whether nothing can be opened, except for the data of players.</summary>
    public bool IsClosed { get; set; }

    /// <summary>Puts one before a storage.</summary>
    /// <param name="inner">The real storage.</param>
    /// <returns>The storage for the game, and what controls it.</returns>
    public static (IPersistenceContextProvider Provider, SiegeStorage Control) Create(IPersistenceContextProvider inner)
    {
        var provider = Create<IPersistenceContextProvider, SiegeStorage>();
        var control = (SiegeStorage)(object)provider;
        (control._inner, control._root) = (inner, control);
        return (provider, control);
    }

    /// <inheritdoc />
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => targetMethod!.Name switch
    {
        nameof(IContext.SaveChangesAsync) => this.SaveAsync(targetMethod, args),
        nameof(IPersistenceContextProvider.CreateNewTypedContext) => this.Open<IContext>(((Type)args![0]!).Name, targetMethod, args),
        nameof(IPersistenceContextProvider.CreateNewPlayerContext) => this.Open<IPlayerContext>(PlayerData, targetMethod, args),
        _ => targetMethod.Invoke(this._inner, args),
    };

    private T Open<T>(string kind, MethodInfo method, object?[]? args)
        where T : class
    {
        this.Opened.Enqueue(kind);
        if (this.IsClosed && kind != PlayerData)
        {
            throw new InvalidOperationException("The storage is closed.");
        }

        var result = Create<T, SiegeStorage>();
        var proxy = (SiegeStorage)(object)result;
        (proxy._inner, proxy._root, proxy._kind) = (method.Invoke(this._inner, args)!, this, kind);
        return result;
    }

    private async ValueTask<bool> SaveAsync(MethodInfo method, object?[]? args)
    {
        await this._root.Saving(this._kind).ConfigureAwait(false);
        if (!this._root.CanSave(this._kind))
        {
            return false;
        }

        var result = await ((ValueTask<bool>)method.Invoke(this._inner, args)!).ConfigureAwait(false);
        this._root.Saved?.Invoke(this._kind);
        return result;
    }
}

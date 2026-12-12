// <copyright file="FaultyPersistence.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading;
using HNMO.GameLogic;
using HNMO.Persistence;

/// <summary>
/// Fault injection for the contexts a game context creates (<see cref="IPersistenceContextProvider.CreateNewPlayerContext"/>):
/// an asset commit whose answer is lost after it went through, one that fails before, and receipt reads that fail.
/// </summary>
public sealed class FaultyPersistence
{
    private FaultyPersistence(IPersistenceContextProvider inner)
    {
        this.Inner = inner;
    }

    /// <summary>Gets the real provider.</summary>
    public IPersistenceContextProvider Inner { get; }

    /// <summary>Gets or sets a value indicating whether an asset commit goes through and then throws (a lost answer).</summary>
    public bool CommitThenThrow { get; set; }

    /// <summary>Gets or sets a value indicating whether an asset commit throws without writing.</summary>
    public bool ThrowBeforeCommit { get; set; }

    /// <summary>Gets or sets a value indicating whether reading a receipt throws (the database can't tell).</summary>
    public bool ReceiptReadThrows { get; set; }

    /// <summary>Gets the number of asset commits which went through.</summary>
    public int Commits { get; private set; }

    /// <summary>Puts a faulty provider into the game context.</summary>
    /// <param name="context">The game context (a <see cref="GameContext"/>).</param>
    /// <returns>The switches.</returns>
    public static FaultyPersistence Install(IGameContext context)
    {
        var faults = new FaultyPersistence(context.PersistenceContextProvider);
        var proxy = DispatchProxy.Create<IPersistenceContextProvider, ProviderProxy>();
        ((ProviderProxy)(object)proxy).Faults = faults;
        typeof(GameContext).GetField($"<{nameof(GameContext.PersistenceContextProvider)}>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(context, proxy);
        return faults;
    }

    private static object? Forward(object inner, MethodInfo method, object?[]? args)
    {
        try
        {
            return method.Invoke(inner, args);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is { } error)
        {
            ExceptionDispatchInfo.Throw(error);
            throw;
        }
    }

    /// <summary>The provider proxy.</summary>
    public class ProviderProxy : DispatchProxy
    {
        /// <summary>Gets or sets the switches.</summary>
        internal FaultyPersistence Faults { get; set; } = null!;

        /// <inheritdoc />
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            var result = Forward(this.Faults.Inner, targetMethod!, args);
            if (targetMethod!.Name == nameof(IPersistenceContextProvider.CreateNewPlayerContext) && result is IPlayerContext context)
            {
                var proxy = Create<IPlayerContext, PlayerContextProxy>();
                ((PlayerContextProxy)(object)proxy).Inner = context;
                ((PlayerContextProxy)(object)proxy).Faults = this.Faults;
                return proxy;
            }

            return result;
        }
    }

    /// <summary>The player context proxy.</summary>
    public class PlayerContextProxy : DispatchProxy
    {
        /// <summary>Gets or sets the real context.</summary>
        internal IPlayerContext Inner { get; set; } = null!;

        /// <summary>Gets or sets the switches.</summary>
        internal FaultyPersistence Faults { get; set; } = null!;

        /// <inheritdoc />
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            switch (targetMethod!.Name)
            {
                case nameof(IPlayerContext.SaveChangesWithAssetOperationAsync) when this.Faults.ThrowBeforeCommit:
                    throw new InvalidOperationException("The commit failed.");
                case nameof(IPlayerContext.SaveChangesWithAssetOperationAsync):
                    return this.CommitAsync((AssetOperationRequest)args![0]!, args.Length > 1 && args[1] is CancellationToken token ? token : default);
                case nameof(IPlayerContext.GetAssetOperationAsync) when this.Faults.ReceiptReadThrows:
                    throw new InvalidOperationException("The database can't be reached.");
                default:
                    return Forward(this.Inner, targetMethod, args);
            }
        }

        private async ValueTask<AssetCommitStatus> CommitAsync(AssetOperationRequest request, CancellationToken cancellationToken)
        {
            var status = await this.Inner.SaveChangesWithAssetOperationAsync(request, cancellationToken).ConfigureAwait(false);
            if (status == AssetCommitStatus.Committed)
            {
                this.Faults.Commits++;
            }

            if (this.Faults.CommitThenThrow)
            {
                throw new InvalidOperationException("The answer of the commit was lost.");
            }

            return status;
        }
    }
}

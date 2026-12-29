// <copyright file="FailingProvider.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions;

using System.Reflection;
using HNMO.Persistence;

/// <summary>Gives everything on to the real provider and its contexts, but can let saves fail.</summary>
internal class FailingProvider : DispatchProxy
{
    public object? Inner { get; set; }

    public FailingProvider? Root { get; set; }

    public bool IsFailing { get; set; }

    public bool IsRefusingLetters { get; set; }

    /// <summary>Gets or sets a value indicating whether the contexts for only one type count, too.</summary>
    public bool HasTypedContexts { get; set; }

    public Action? Saving { get; set; }

    public List<string> Log { get; } = [];

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        this.Root!.Log.Add(targetMethod!.Name);
        if (targetMethod.Name is nameof(IContext.SaveChangesAsync) or nameof(IContext.SavePairAtomicallyAsync))
        {
            this.Root.Saving?.Invoke();
            if (this.Root.IsFailing)
            {
                return new ValueTask<bool>(false);
            }
        }

        if (this.Root.IsRefusingLetters && targetMethod.Name == nameof(IPlayerContext.CanSaveLetterAsync))
        {
            return new ValueTask<bool>(false);
        }

        var result = targetMethod.Invoke(this.Inner, args);
        object? context = result switch
        {
            IGuildServerContext => this.Root.HasTypedContexts ? DispatchProxy.Create<IGuildServerContext, FailingProvider>() : null,
            IPlayerContext => DispatchProxy.Create<IPlayerContext, FailingProvider>(),
            IContext when this.Root.HasTypedContexts => DispatchProxy.Create<IContext, FailingProvider>(),
            _ => null,
        };
        if (context is null)
        {
            return result;
        }

        var proxy = (FailingProvider)context;
        (proxy.Root, proxy.Inner) = (this.Root, result);
        return context;
    }
}

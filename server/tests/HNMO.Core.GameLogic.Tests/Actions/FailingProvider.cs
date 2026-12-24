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

    public Action? Saving { get; set; }

    public Action? AssetSaving { get; set; }

    public AssetCommitStatus? AssetResult { get; set; }

    public List<string> Log { get; } = [];

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        this.Root!.Log.Add(targetMethod!.Name);
        if (targetMethod.Name == nameof(IContext.SaveChangesAsync))
        {
            this.Root.Saving?.Invoke();
            if (this.Root.IsFailing)
            {
                return new ValueTask<bool>(false);
            }
        }

        if (targetMethod.Name == nameof(IPlayerContext.SaveChangesWithAssetOperationAsync))
        {
            this.Root.AssetSaving?.Invoke();
            if (this.Root.AssetResult is { } status)
            {
                return new ValueTask<AssetCommitStatus>(status);
            }
        }

        if (this.Root.IsRefusingLetters && targetMethod.Name == nameof(IPlayerContext.CanSaveLetterAsync))
        {
            return new ValueTask<bool>(false);
        }

        var result = targetMethod.Invoke(this.Inner, args);
        if (result is not IPlayerContext)
        {
            return result;
        }

        var context = DispatchProxy.Create<IPlayerContext, FailingProvider>();
        var proxy = (FailingProvider)(object)context;
        (proxy.Root, proxy.Inner) = (this.Root, result);
        return context;
    }
}

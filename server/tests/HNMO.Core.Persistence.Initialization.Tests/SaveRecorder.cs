// <copyright file="SaveRecorder.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Reflection;

/// <summary>Stands in front of a storage and its contexts, and notes when something is saved.</summary>
public class SaveRecorder : DispatchProxy
{
    private object _inner = null!;
    private List<string> _log = null!;
    private bool _canSave;

    /// <summary>Creates a recorder.</summary>
    /// <typeparam name="T">The interface.</typeparam>
    /// <param name="inner">The real object.</param>
    /// <param name="log">Gets the notes.</param>
    /// <param name="canSave">If set to <c>false</c>, nothing is saved.</param>
    /// <returns>The recorder.</returns>
    public static T Create<T>(T inner, List<string> log, bool canSave = true)
        where T : class
    {
        var result = Create<T, SaveRecorder>();
        ((SaveRecorder)(object)result)._inner = inner;
        ((SaveRecorder)(object)result)._log = log;
        ((SaveRecorder)(object)result)._canSave = canSave;
        return result;
    }

    /// <inheritdoc />
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod!.Name == nameof(IContext.SaveChangesAsync))
        {
            this._log.Add("save");
            if (!this._canSave)
            {
                return ValueTask.FromResult(false);
            }
        }

        var result = targetMethod.Invoke(this._inner, args);
        return result is IContext context && targetMethod.ReturnType == typeof(IContext) ? Create(context, this._log, this._canSave) : result;
    }
}

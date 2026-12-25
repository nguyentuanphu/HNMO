// <copyright file="ContextStack.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Collections.Immutable;
using System.Threading;

/// <summary>The contexts of each flow. A new flow begins with those of its parent, and doesn't change them there.</summary>
public class ContextStack : IContextStack
{
    private readonly AsyncLocal<ImmutableStack<IContext>?> _contexts = new();

    private ImmutableStack<IContext> Current => this._contexts.Value ?? [];

    /// <inheritdoc />
    public IContext? GetCurrentContext() => this.Current is { IsEmpty: false } contexts ? contexts.Peek() : null;

    /// <inheritdoc />
    /// <remarks>The end throws an <see cref="InvalidOperationException"/>, if a context which was added later is still used.</remarks>
    public IDisposable UseContext(IContext context)
    {
        var contexts = this.Current.Push(context);
        this._contexts.Value = contexts;
        return new Usage(this, contexts);
    }

    private sealed class Usage(ContextStack owner, ImmutableStack<IContext> contexts) : IDisposable
    {
        private bool _isDisposed;

        public void Dispose()
        {
            if (this._isDisposed)
            {
                return;
            }

            if (owner.Current != contexts)
            {
                throw new InvalidOperationException("The contexts have to be released in the opposite order of their use.");
            }

            this._isDisposed = true;
            owner._contexts.Value = contexts.Pop();
        }
    }
}

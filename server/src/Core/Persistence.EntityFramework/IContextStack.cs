// <copyright file="IContextStack.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

/// <summary>Knows the context which the current flow uses, so that the repositories load into it.</summary>
public interface IContextStack
{
    /// <summary>Uses a context until the result is disposed.</summary>
    /// <param name="context">The context.</param>
    /// <returns>The object which ends the use.</returns>
    IDisposable UseContext(IContext context);

    /// <summary>Gets the context which is used.</summary>
    /// <returns>The context, if there is one.</returns>
    IContext? GetCurrentContext();
}

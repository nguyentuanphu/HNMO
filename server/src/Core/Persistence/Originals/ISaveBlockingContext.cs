// <copyright file="ISaveBlockingContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>A context which can be told not to save anymore.</summary>
/// <remarks>The project has its own version of this file, which replaces this one when the parts are joined.</remarks>
public interface ISaveBlockingContext
{
    /// <summary>Gets a value indicating whether the context doesn't save anymore.</summary>
    bool SavesBlocked { get; }

    /// <summary>Lets each later save fail. This can't be taken back.</summary>
    void BlockSaves();
}

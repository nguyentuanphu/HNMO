// <copyright file="IAppearanceSerializer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.Views;

/// <summary>Writes how a character looks in the way in which the client reads it.</summary>
public interface IAppearanceSerializer : IViewPlugIn
{
    /// <summary>Gets the number of bytes which it needs.</summary>
    int NeededSpace { get; }

    /// <summary>Writes how a character looks.</summary>
    /// <param name="target">Where it's written.</param>
    /// <param name="appearance">How the character looks.</param>
    /// <param name="useCache">If set to <c>true</c>, the bytes are kept until <see cref="IAppearanceData.AppearanceChanged"/> comes, and used again.</param>
    void WriteAppearanceData(Span<byte> target, IAppearanceData appearance, bool useCache);

    /// <summary>Forgets the kept bytes of a character.</summary>
    /// <param name="appearance">How the character looks.</param>
    void InvalidateCache(IAppearanceData appearance);
}

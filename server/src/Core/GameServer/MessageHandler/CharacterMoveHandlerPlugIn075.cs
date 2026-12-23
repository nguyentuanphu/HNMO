// <copyright file="CharacterMoveHandlerPlugIn075.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;

/// <summary>Puts a character of an old client to another place without a walk. It's off by default.</summary>
[PlugIn]
[Guid("C1F633E1-3A15-45C6-9235-7B78520D3CC5")]
[MinimumClient(0, 75, ClientLanguage.Invariant)]
[MaximumClient(0, 89, ClientLanguage.Invariant)]
public class CharacterMoveHandlerPlugIn075 : CharacterMoveBaseHandlerPlugIn, IPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => 0x11;
}

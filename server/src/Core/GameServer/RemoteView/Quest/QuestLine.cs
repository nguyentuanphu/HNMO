// <copyright file="QuestLine.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Quest;

/// <summary>
/// A condition or a reward, as the client gets it.
/// </summary>
/// <param name="Type">The kind.</param>
/// <param name="Id">Which monster or item it is.</param>
/// <param name="Count">How many.</param>
/// <param name="CurrentCount">How many there are already.</param>
/// <param name="ItemData">The item, if it is one.</param>
internal readonly record struct QuestLine(int Type, ushort Id, uint Count, uint CurrentCount, byte[] ItemData);

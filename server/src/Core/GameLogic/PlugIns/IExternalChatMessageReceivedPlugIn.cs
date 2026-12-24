// <copyright file="IExternalChatMessageReceivedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.Interfaces;

/// <summary>A plug-in which wants to know about chat messages which come from another service.</summary>
[Guid("CC5DC7AF-9896-40DB-8BBA-1FAA935521AB")]
[PlugInPoint("External chat message received", "Is called when a chat message comes from another service.")]
public interface IExternalChatMessageReceivedPlugIn
{
    /// <summary>Is called when a message has come.</summary>
    /// <param name="senderName">The name of the sender.</param>
    /// <param name="message">The message.</param>
    /// <param name="channel">Who should see it.</param>
    /// <param name="cancelEventArgs">Can keep the message out of the game.</param>
    /// <remarks>The bridge to the other service is a part of HNMO, so nothing here calls it.</remarks>
    void ExternalChatMessageReceived(string senderName, string message, GameChatChannel channel, CancelEventArgs cancelEventArgs);
}

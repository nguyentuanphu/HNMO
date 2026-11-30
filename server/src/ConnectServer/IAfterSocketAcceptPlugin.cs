// <copyright file="IAfterSocketAcceptPlugin.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ConnectServer;

using HNMO.Network;

/// <summary>
/// Plugin which is executed when a client socket got accepted by the listener.
/// </summary>
internal interface IAfterSocketAcceptPlugin
{
    /// <summary>
    /// Called after the client socket got accepted by the listener.
    /// </summary>
    /// <param name="admission">The admission of the accepted socket. A plug-in which takes something for the
    /// client (e.g. a counted slot) gives it back with <see cref="ClientAcceptingEventArgs.RegisterCleanup"/>.</param>
    /// <returns>Flag that indicates if the socket is allowed to connect.</returns>
    bool OnAfterSocketAccept(ClientAcceptingEventArgs admission);
}
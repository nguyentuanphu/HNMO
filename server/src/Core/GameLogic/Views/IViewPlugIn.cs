// <copyright file="IViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views;

/// <summary>
/// The base of everything which shows a part of the game to a player. The game logic only calls these interfaces and
/// doesn't know how a client is told.
/// </summary>
/// <remarks>The container of the plug-ins finds views by the inherited interface, which has the attribute for it.</remarks>
public interface IViewPlugIn : HNMO.Core.PlugIns.IViewPlugIn;

// <copyright file="DatabasePoolProfile.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>The sizes of the pools of one program.</summary>
/// <param name="Main">For the owner of the database.</param>
/// <param name="Account">For the accounts and trades.</param>
/// <param name="Small">For the configuration, the guilds and the friends, each.</param>
/// <param name="Shared">For what all realms share.</param>
/// <param name="AdminCross">For the administration in the database of another realm.</param>
public readonly record struct DatabasePoolProfile(int Main, int Account, int Small, int Shared, int AdminCross);

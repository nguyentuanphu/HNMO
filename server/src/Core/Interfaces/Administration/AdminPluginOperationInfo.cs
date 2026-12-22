// <copyright file="AdminPluginOperationInfo.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.Text.Json.Nodes;

/// <summary>An operation which a plug-in offers to administrators.</summary>
/// <param name="PlugInId">The identifier of the plug-in.</param>
/// <param name="Name">The name.</param>
/// <param name="Description">The description.</param>
/// <param name="MinimumRole">The least role which may use it.</param>
/// <param name="ReadOnly">If set to <c>true</c>, it changes nothing.</param>
/// <param name="Destructive">If set to <c>true</c>, it can destroy something.</param>
/// <param name="Idempotent">If set to <c>true</c>, repeating it changes nothing more.</param>
/// <param name="InputSchema">The JSON schema of the arguments.</param>
public sealed record AdminPluginOperationInfo(Guid PlugInId, string Name, string Description, string MinimumRole, bool ReadOnly, bool Destructive, bool Idempotent, JsonObject InputSchema);

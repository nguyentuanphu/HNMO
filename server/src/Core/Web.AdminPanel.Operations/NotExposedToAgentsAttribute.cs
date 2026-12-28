// <copyright file="NotExposedToAgentsAttribute.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

/// <summary>Marks an admin operation method as intentionally excluded from MCP agent exposure.</summary>
/// <param name="reason">The exclusion reason.</param>
[AttributeUsage(AttributeTargets.Method)]
public sealed class NotExposedToAgentsAttribute(string reason) : Attribute
{
    /// <summary>Gets the exclusion reason.</summary>
    public string Reason { get; } = reason;
}

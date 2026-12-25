// <copyright file="PanelPlugInState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Reflection;
using HNMO.PlugIns;

/// <summary>The stored state of a plug-in.</summary>
/// <param name="IsActive">Whether it is switched on.</param>
/// <param name="Settings">Its stored settings; <c>null</c> when it has none of its own yet.</param>
public sealed record PanelPlugInState(bool IsActive, string? Settings)
{
    /// <summary>Tells whether the value of a setting is secret, so it is never shown and never replaced by a default.</summary>
    /// <param name="property">The setting.</param>
    /// <returns>Whether it is.</returns>
    public static bool IsSecret(PropertyInfo property) =>
        property.IsDefined(typeof(SecretAttribute))
        || (property.PropertyType == typeof(string) && (AdminAuditSanitizer.IsSecretPropertyName(property.Name) || property.Name.Contains("Webhook", StringComparison.OrdinalIgnoreCase)));

    /// <summary>Doesn't write the settings, which can hold secrets, into a log.</summary>
    /// <returns>The text.</returns>
    public override string ToString() => $"{nameof(PanelPlugInState)} {{ {nameof(this.IsActive)} = {this.IsActive} }}";
}

// <copyright file="SettingsCopyPreview.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

/// <summary>What taking over copied settings would change.</summary>
/// <param name="Changes">The changes; empty when the settings are the same already.</param>
/// <param name="Missing">What this season doesn't have, so it is left out.</param>
public sealed record SettingsCopyPreview(IReadOnlyList<PanelPlugInChange> Changes, IReadOnlyList<SettingsCopyThing> Missing);

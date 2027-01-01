// <copyright file="PartyVoiceConfigResponse.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Parties;

/// <summary>Sanitized configuration lookup response for party voice (only enabled switch and deduplicated STUN URLs).</summary>
/// <param name="Enabled">Whether party voice signaling is enabled on this realm.</param>
/// <param name="StunUrls">Deduplicated <c>stun:</c> URLs (empty means LAN only; TURN entries are stripped).</param>
public sealed record PartyVoiceConfigResponse(bool Enabled, IReadOnlyList<string> StunUrls);

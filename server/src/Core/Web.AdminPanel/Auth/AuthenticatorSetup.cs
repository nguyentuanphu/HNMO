// <copyright file="AuthenticatorSetup.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

/// <summary>TOTP enrollment payload (§2.6).</summary>
/// <param name="SharedKey">The Base32 shared secret.</param>
/// <param name="AuthenticatorUri">The <c>otpauth://totp/...</c> provisioning URI.</param>
/// <param name="QrCodeSvg">The rendered SVG QR code markup.</param>
public sealed record AuthenticatorSetup(string SharedKey, string AuthenticatorUri, string QrCodeSvg);

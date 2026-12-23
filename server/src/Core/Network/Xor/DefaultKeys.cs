// <copyright file="DefaultKeys.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.Xor;

/// <summary>
/// Exposes runtime-loaded default <c>Xor3</c> and <c>Xor32</c> wire-compatibility keys (spec Q6).
/// Key bytes are supplied at runtime via <see cref="ProtocolKeyStore"/> and never hardcoded in Core.
/// </summary>
public static class DefaultKeys
{
    /// <summary>Gets a copy of the 3-byte <c>Xor3</c> key.</summary>
    public static byte[] Xor3Keys => (byte[])ProtocolKeyStore.GetRequired().Xor3Keys.Clone();

    /// <summary>Gets a copy of the 32-byte standard <c>Xor32</c> key.</summary>
    public static byte[] Xor32Key => (byte[])ProtocolKeyStore.GetRequired().Xor32Key.Clone();
}

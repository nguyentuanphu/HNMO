// <copyright file="PasswordVerificationDefaults.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>
/// Shared defaults for constant-work-factor BCrypt password verification.
/// </summary>
public static class PasswordVerificationDefaults
{
    /// <summary>
    /// Precomputed static BCrypt hash using the same default work factor (11) as real account hashes,
    /// evaluated on missing-account password login attempts so attackers cannot enumerate accounts by timing.
    /// </summary>
    public const string DummyBCryptHash = "$2a$11$jieAkVr0pt3rTDoGd11BHeYDyOv6z5GUMqr0Il0FD0sAwWMsTQWna";
}

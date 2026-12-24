// <copyright file="SecurityKeys.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Security.Core;

using System.IO;

/// <summary>
/// The public keys built into this library. The rules use only these, never one from a file or from the caller. A build made
/// with a throwaway key for tests (<c>HnmoTestIntegrityPublicKeyPath</c>) carries that one instead of the release key; an official
/// release can't be built that way.
/// </summary>
public static class SecurityKeys
{
    private static readonly byte[] ReleaseKey = Load("integrity-pub.pem");
    private static readonly byte[] LicenceKey = Load("licence-pub.pem");
    private static readonly byte[] EarlierKey = Load("legacy-build-pub.pem");

    /// <summary>Gets the key of the signed list of program files.</summary>
    public static byte[] Package => ReleaseKey;

    /// <summary>Gets the keys a licence may be signed with, in the order they are tried.</summary>
    public static IReadOnlyList<byte[]> Licences { get; } = [ReleaseKey, LicenceKey, EarlierKey];

    /// <summary>Gets the keys of the hub's other signed documents. The key from before 1.0.4 signs nothing new.</summary>
#if HNMO_TEST_KEY
    public static IReadOnlyList<byte[]> Documents { get; } = [LicenceKey, ReleaseKey];
#else
    public static IReadOnlyList<byte[]> Documents { get; } = [LicenceKey];
#endif

    private static byte[] Load(string name)
    {
        using var stream = typeof(SecurityKeys).Assembly.GetManifestResourceStream("HNMO.Security.Core." + name)
            ?? throw new InvalidOperationException($"The key {name} isn't built into this library.");
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }
}

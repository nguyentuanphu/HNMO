// <copyright file="TestSupport.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Network.Tests;

using System.Buffers;
using System.IO;
using System.Text.Json;
using HNMO.Network;

internal static class VectorLoader
{
    public static JsonDocument Load(string fileName)
    {
        var path = Path.Combine(TestContext.CurrentContext.TestDirectory, "Vectors", fileName);
        var bytes = File.ReadAllBytes(path);
        return JsonDocument.Parse(bytes);
    }

    public static byte[] Hex(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return Array.Empty<byte>();
        }

        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var result = new byte[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            result[i] = Convert.ToByte(parts[i], 16);
        }

        return result;
    }

    public static uint[] ReadUInt32Array(JsonElement element)
    {
        var list = new uint[element.GetArrayLength()];
        var i = 0;
        foreach (var item in element.EnumerateArray())
        {
            list[i++] = item.GetUInt32();
        }

        return list;
    }
}

internal sealed class SyntheticKeyProvider : IProtocolKeyProvider
{
    // Purely synthetic test keys matching the spec vector toy keys and distinct PreS6 bytes (zero real protocol keys).
    public static readonly byte[] StandardXor3 = [0x11, 0x22, 0x33];

    public static readonly byte[] StandardXor32 =
    [
        0x03, 0x0A, 0x11, 0x18, 0x1F, 0x26, 0x2D, 0x34,
        0x3B, 0x42, 0x49, 0x50, 0x57, 0x5E, 0x65, 0x6C,
        0x73, 0x7A, 0x81, 0x88, 0x8F, 0x96, 0x9D, 0xA4,
        0xAB, 0xB2, 0xB9, 0xC0, 0xC7, 0xCE, 0xD5, 0xDC,
    ];

    public static readonly byte[] PreS6Xor32 =
    [
        0x55, 0x5C, 0x63, 0x6A, 0x71, 0x78, 0x7F, 0x86,
        0x8D, 0x94, 0x9B, 0xA2, 0xA9, 0xB0, 0xB7, 0xBE,
        0xC5, 0xCC, 0xD3, 0xDA, 0xE1, 0xE8, 0xEF, 0xF6,
        0xFD, 0x04, 0x0B, 0x12, 0x19, 0x20, 0x27, 0x2E,
    ];

    public static readonly uint[] ToyModulus = [65537u, 65539u, 65543u, 65551u];
    public static readonly uint[] ToyEncrypt = [17u, 19u, 23u, 29u];
    public static readonly uint[] ToyDecrypt = [30841u, 24146u, 28497u, 47468u];
    public static readonly uint[] ToyXor = [4660u, 9029u, 13398u, 17767u];

    public static readonly uint[] ToyMask =
    [
        0x10203040u, 0x20304050u, 0x30405060u, 0x40506070u,
        0x50607080u, 0x60708090u, 0x708090A0u, 0x8090A0B0u,
        0x11223344u, 0x22334455u, 0x33445566u, 0x44556677u,
        0x55667788u, 0x66778899u, 0x778899AAu, 0x8899AABBu,
    ];

    public byte[] Xor3Keys => StandardXor3;

    public byte[] Xor32Key => StandardXor32;

    public byte[] PreSeason6Xor32Key => PreS6Xor32;

    public uint[] SimpleModulusServerDecryptKey => [.. ToyModulus, .. ToyDecrypt, .. ToyXor];

    public uint[] SimpleModulusClientDecryptKey => [.. ToyModulus, .. ToyDecrypt, .. ToyXor];

    public uint[] SimpleModulusServerEncryptKey => [.. ToyModulus, .. ToyEncrypt, .. ToyXor];

    public uint[] SimpleModulusClientEncryptKey => [.. ToyModulus, .. ToyEncrypt, .. ToyXor];

    public uint[] FileKeyMask => ToyMask;
}

internal sealed class ManualTimeProvider(DateTimeOffset startUtc) : TimeProvider
{
    private DateTimeOffset current = startUtc;

    public override DateTimeOffset GetUtcNow() => this.current;

    public void Advance(TimeSpan delta) => this.current += delta;

    public void SetUtcNow(DateTimeOffset timestamp) => this.current = timestamp;
}

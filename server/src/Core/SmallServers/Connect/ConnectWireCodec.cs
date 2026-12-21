// <copyright file="ConnectWireCodec.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ConnectServer;

using System.Buffers.Binary;
using System.Text;
using HNMO.Interfaces;

/// <summary>
/// Stateless binary packet builders and protocol formulas for <see cref="ConnectServer"/>.
/// </summary>
internal static class ConnectWireCodec
{
    public const int HelloFrameLength = 4;
    public const int PatchOkayFrameLength = 4;
    public const int ClientNeedsPatchFrameLength = 138;
    public const int ConnectionInfoFrameLength = 22;
    public const int PatchAddressPayloadOffset = 6;
    public const int DefaultWebConnectPort = 44406;

    private static readonly byte[] HelloTemplate = [0xC1, 0x04, 0x00, 0x01];
    private static readonly byte[] PatchOkayTemplate = [0xC1, 0x04, 0x02, 0x00];

    public static int WriteHello(Span<byte> destination)
    {
        HelloTemplate.CopyTo(destination);
        return HelloFrameLength;
    }

    public static int WritePatchVersionOkay(Span<byte> destination)
    {
        PatchOkayTemplate.CopyTo(destination);
        return PatchOkayFrameLength;
    }

    public static byte[] BuildClientNeedsPatchFrame(byte patchByte, string patchAddress, ReadOnlySpan<byte> xor3Mask)
    {
        var frame = new byte[ClientNeedsPatchFrameLength];
        frame[0] = 0xC1;
        frame[1] = ClientNeedsPatchFrameLength;
        frame[2] = 0x05;
        frame[3] = 0x01;
        frame[4] = patchByte;
        frame[5] = 0x00;

        if (!string.IsNullOrEmpty(patchAddress))
        {
            var addressSlice = frame.AsSpan(PatchAddressPayloadOffset, ClientNeedsPatchFrameLength - PatchAddressPayloadOffset);
            var rawBytes = Encoding.UTF8.GetBytes(patchAddress);
            var encodedLength = Math.Min(rawBytes.Length, addressSlice.Length);
            rawBytes.AsSpan(0, encodedLength).CopyTo(addressSlice);
            for (var i = 0; i < encodedLength; i++)
            {
                addressSlice[i] ^= xor3Mask[i % 3];
            }
        }

        return frame;
    }

    public static byte[] BuildConnectionInfoFrame(string ipv4AddressText, ushort port)
    {
        var frame = new byte[ConnectionInfoFrameLength];
        WriteConnectionInfoFrame(frame, ipv4AddressText, port);
        return frame;
    }

    public static int WriteConnectionInfoFrame(Span<byte> destination, string ipv4AddressText, ushort port)
    {
        var slice = destination.Slice(0, ConnectionInfoFrameLength);
        slice.Clear();
        slice[0] = 0xC1;
        slice[1] = ConnectionInfoFrameLength;
        slice[2] = 0xF4;
        slice[3] = 0x03;

        if (!string.IsNullOrEmpty(ipv4AddressText))
        {
            var ipBytes = Encoding.UTF8.GetBytes(ipv4AddressText);
            var copyCount = Math.Min(16, ipBytes.Length);
            ipBytes.AsSpan(0, copyCount).CopyTo(slice.Slice(4, 16));
        }

        BinaryPrimitives.WriteUInt16LittleEndian(slice.Slice(20, 2), port);
        return ConnectionInfoFrameLength;
    }

    public static int ComparePatchVersionTriplet(ReadOnlySpan<byte> expectedVersion, ReadOnlySpan<byte> clientVersion)
    {
        for (var idx = 0; idx < 3; idx++)
        {
            var expectedComponent = idx < expectedVersion.Length ? expectedVersion[idx] : (byte)0;
            var actualComponent = clientVersion[idx];
            if (expectedComponent != actualComponent)
            {
                return expectedComponent.CompareTo(actualComponent);
            }
        }

        return 0;
    }

    public static int ComputeEffectiveConnectionCap(int configuredMaxConnections, Func<int>? capProvider)
    {
        if (configuredMaxConnections <= 0)
        {
            return 0;
        }

        if (capProvider?.Invoke() is int externalCap and > 0)
        {
            return Math.Min(configuredMaxConnections, externalCap);
        }

        return configuredMaxConnections;
    }

    public static byte ComputeLoadPercentage(int currentConnections, int configuredMaxConnections, Func<int>? capProvider)
    {
        var denominator = ComputeEffectiveConnectionCap(configuredMaxConnections, capProvider);
        if (denominator <= 0)
        {
            return 0;
        }

        var ratio = (float)currentConnections * 100.0f / (float)denominator;
        var clamped = Math.Clamp(ratio, 0.0f, 100.0f);
        return (byte)MathF.Floor(clamped);
    }

    public static int ResolveWebListenerPort(int storedPort, int hostConnectServerPort, int seasonPortOffset)
    {
        if (hostConnectServerPort > 0
            && hostConnectServerPort != DefaultWebConnectPort
            && storedPort == DefaultWebConnectPort + seasonPortOffset)
        {
            return hostConnectServerPort + seasonPortOffset;
        }

        return storedPort;
    }

    public static int ResolveWebListenerPort(int storedPort, int hostConnectServerPort, string? seasonKey) =>
        ResolveWebListenerPort(storedPort, hostConnectServerPort, HnmoSeasonInstance.PortOffsetFor(seasonKey));
}

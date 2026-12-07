#pragma once

#include <cstddef>
#include <cstdint>
#include <string>

// The connect server's answers, read with the length the network delivered, never past it.
//
// ConnectionInfo (the game server a server pick or a rediscovery goes to): C1 16 F4 03, then the address as text in
// bytes 4-19 (zero-padded, at least one NUL), then the port little-endian in bytes 20-21. 22 bytes in all.
namespace Network::ConnectServerPackets
{
inline constexpr std::size_t ConnectionInfoSize = 22;
inline constexpr std::size_t ConnectionInfoAddressOffset = 4;
inline constexpr std::size_t ConnectionInfoAddressSize = 16;
inline constexpr std::size_t ConnectionInfoPortOffset = 20;

enum class ConnectionInfoError : std::uint8_t
{
    None,
    TooShort,       // fewer than 22 bytes delivered, or the header claims fewer
    WrongHeader,    // not C1 .. F4 03
    NoTerminator,   // no NUL within the 16 address bytes
    BadAddress,     // empty, or a character outside printable ASCII
    ZeroPort,
};

struct ConnectionInfo
{
    std::wstring host; // at most 15 characters
    std::uint16_t port = 0;
};

inline const char* DescribeConnectionInfoError(ConnectionInfoError error)
{
    switch (error)
    {
    case ConnectionInfoError::None: return "ok";
    case ConnectionInfoError::TooShort: return "too short";
    case ConnectionInfoError::WrongHeader: return "wrong header";
    case ConnectionInfoError::NoTerminator: return "address without terminator";
    case ConnectionInfoError::BadAddress: return "bad address";
    case ConnectionInfoError::ZeroPort: return "port 0";
    }
    return "unknown";
}

inline ConnectionInfoError DecodeConnectionInfo(const std::uint8_t* data, std::size_t size, ConnectionInfo& out)
{
    out = {};
    if (data == nullptr || size < ConnectionInfoSize)
    {
        return ConnectionInfoError::TooShort;
    }
    if (data[0] != 0xC1 || data[2] != 0xF4 || data[3] != 0x03)
    {
        return ConnectionInfoError::WrongHeader;
    }
    if (data[1] < ConnectionInfoSize)
    {
        return ConnectionInfoError::TooShort;
    }

    std::wstring host;
    bool terminated = false;
    for (std::size_t i = 0; i < ConnectionInfoAddressSize; ++i)
    {
        const std::uint8_t c = data[ConnectionInfoAddressOffset + i];
        if (c == 0)
        {
            terminated = true;
            break;
        }
        if (c < 0x21 || c > 0x7E)
        {
            return ConnectionInfoError::BadAddress;
        }
        host.push_back(static_cast<wchar_t>(c));
    }
    if (!terminated)
    {
        return ConnectionInfoError::NoTerminator;
    }
    if (host.empty())
    {
        return ConnectionInfoError::BadAddress;
    }

    const auto port = static_cast<std::uint16_t>(data[ConnectionInfoPortOffset] |
                                                 (data[ConnectionInfoPortOffset + 1] << 8));
    if (port == 0)
    {
        return ConnectionInfoError::ZeroPort;
    }

    out.host = std::move(host);
    out.port = port;
    return ConnectionInfoError::None;
}

// What a connect server connection received, for the reconnect's own connect server connection (rediscovery).
enum class ConnectServerReply : std::uint8_t
{
    Hello,          // C1 04 00 01: sent on connect, and again after each answer
    ConnectionInfo, // C1 .. F4 03
    ServerList,     // C2 .. .. F4 06: the asked server is not listed (any more)
    Busy,           // C1 .. F4 05
    Other,
};

inline ConnectServerReply ClassifyConnectServerReply(const std::uint8_t* data, std::size_t size)
{
    if (data == nullptr || size < 3)
    {
        return ConnectServerReply::Other;
    }
    if (data[0] == 0xC1 || data[0] == 0xC3)
    {
        if (size >= 4 && data[2] == 0x00 && data[3] == 0x01)
        {
            return ConnectServerReply::Hello;
        }
        if (size >= 4 && data[2] == 0xF4 && data[3] == 0x03)
        {
            return ConnectServerReply::ConnectionInfo;
        }
        if (size >= 4 && data[2] == 0xF4 && data[3] == 0x05)
        {
            return ConnectServerReply::Busy;
        }
        if (size >= 4 && data[2] == 0xF4 && data[3] == 0x06)
        {
            return ConnectServerReply::ServerList;
        }
        return ConnectServerReply::Other;
    }
    if ((data[0] == 0xC2 || data[0] == 0xC4) && size >= 5 && data[3] == 0xF4 && data[4] == 0x06)
    {
        return ConnectServerReply::ServerList;
    }
    return ConnectServerReply::Other;
}
} // namespace Network::ConnectServerPackets

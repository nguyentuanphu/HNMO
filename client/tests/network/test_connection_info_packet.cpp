// doctest unit tests for reading the connect server's ConnectionInfo (C1 16 F4 03) within the received length.
//
// Run: ctest --test-dir <build directory> --build-config Release -R "test_connection_info_packet"

#include "doctest.h"

#include <algorithm>
#include <array>
#include <cstring>
#include <vector>

#include "Network/Server/ConnectionInfoPacket.h"

using namespace Network::ConnectServerPackets;

namespace
{
std::vector<std::uint8_t> Packet(const char* address, std::uint16_t port)
{
    std::vector<std::uint8_t> p(22, 0);
    p[0] = 0xC1;
    p[1] = 0x16;
    p[2] = 0xF4;
    p[3] = 0x03;
    std::memcpy(p.data() + 4, address, std::min<std::size_t>(std::strlen(address), 16));
    p[20] = static_cast<std::uint8_t>(port & 0xFF);
    p[21] = static_cast<std::uint8_t>(port >> 8);
    return p;
}
} // namespace

TEST_CASE("ConnectionInfo gives the address and the little-endian port [network]")
{
    const auto p = Packet("127.0.0.2", 47902);
    ConnectionInfo info;
    REQUIRE(DecodeConnectionInfo(p.data(), p.size(), info) == ConnectionInfoError::None);
    CHECK(info.host == L"127.0.0.2");
    CHECK(info.port == 47902);

    const auto longest = Packet("255.255.255.255", 1);
    REQUIRE(DecodeConnectionInfo(longest.data(), longest.size(), info) == ConnectionInfoError::None);
    CHECK(info.host == L"255.255.255.255");
    CHECK(info.port == 1);
}

TEST_CASE("A short ConnectionInfo is refused without reading past what arrived [network]")
{
    auto p = Packet("127.0.0.2", 47902);
    ConnectionInfo info;
    for (std::size_t size = 0; size < 22; ++size)
    {
        // Copy into an exact-size buffer so a read past `size` would be a real overread under sanitizers.
        std::vector<std::uint8_t> cut(p.begin(), p.begin() + static_cast<std::ptrdiff_t>(size));
        CHECK(DecodeConnectionInfo(cut.empty() ? nullptr : cut.data(), cut.size(), info) ==
              ConnectionInfoError::TooShort);
        CHECK(info.host.empty());
    }

    p[1] = 0x10; // header claims fewer bytes than the layout needs
    CHECK(DecodeConnectionInfo(p.data(), p.size(), info) == ConnectionInfoError::TooShort);
}

TEST_CASE("A ConnectionInfo whose address has no NUL within 16 bytes is refused [network]")
{
    auto p = Packet("1234567890123456", 47902); // all 16 bytes used
    ConnectionInfo info;
    CHECK(DecodeConnectionInfo(p.data(), p.size(), info) == ConnectionInfoError::NoTerminator);
    CHECK(info.host.empty());
}

TEST_CASE("A ConnectionInfo with a wrong header, empty address, control bytes or port 0 is refused [network]")
{
    ConnectionInfo info;
    auto p = Packet("127.0.0.2", 47902);
    p[3] = 0x06;
    CHECK(DecodeConnectionInfo(p.data(), p.size(), info) == ConnectionInfoError::WrongHeader);

    p = Packet("", 47902);
    CHECK(DecodeConnectionInfo(p.data(), p.size(), info) == ConnectionInfoError::BadAddress);

    p = Packet("127.0.0.2", 47902);
    p[6] = 0x07;
    CHECK(DecodeConnectionInfo(p.data(), p.size(), info) == ConnectionInfoError::BadAddress);

    p = Packet("127.0.0.2", 0);
    CHECK(DecodeConnectionInfo(p.data(), p.size(), info) == ConnectionInfoError::ZeroPort);
}

TEST_CASE("Connect server replies are told apart for the reconnect's own connect server connection [network]")
{
    const std::array<std::uint8_t, 4> hello{0xC1, 0x04, 0x00, 0x01};
    CHECK(ClassifyConnectServerReply(hello.data(), hello.size()) == ConnectServerReply::Hello);

    const auto info = Packet("127.0.0.3", 1);
    CHECK(ClassifyConnectServerReply(info.data(), info.size()) == ConnectServerReply::ConnectionInfo);

    const std::array<std::uint8_t, 7> list{0xC2, 0x00, 0x07, 0xF4, 0x06, 0x00, 0x00};
    CHECK(ClassifyConnectServerReply(list.data(), list.size()) == ConnectServerReply::ServerList);

    const std::array<std::uint8_t, 4> busy{0xC1, 0x04, 0xF4, 0x05};
    CHECK(ClassifyConnectServerReply(busy.data(), busy.size()) == ConnectServerReply::Busy);

    const std::array<std::uint8_t, 2> tiny{0xC1, 0x02};
    CHECK(ClassifyConnectServerReply(tiny.data(), tiny.size()) == ConnectServerReply::Other);
    CHECK(ClassifyConnectServerReply(nullptr, 0) == ConnectServerReply::Other);
}

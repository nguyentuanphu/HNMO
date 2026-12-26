#pragma once

#include <algorithm>
#include <array>
#include <cstdint>
#include <cstdio>
#include <string>
#include <vector>

namespace mu::ui::hnmo::vietqr
{
struct BankPreset
{
    const char* bin;
    const char* name;
};

inline constexpr std::array<BankPreset, 37> kBankPresets = {{
    {"970436", "Vietcombank"},
    {"970407", "Techcombank"},
    {"970415", "VietinBank"},
    {"970418", "BIDV"},
    {"970405", "Agribank"},
    {"970422", "MB Bank"},
    {"970416", "ACB"},
    {"970432", "VPBank"},
    {"970423", "TPBank"},
    {"970403", "Sacombank"},
    {"970437", "HDBank"},
    {"970441", "VIB"},
    {"970443", "SHB"},
    {"970431", "Eximbank"},
    {"970426", "MSB"},
    {"970448", "OCB"},
    {"970440", "SeABank"},
    {"970449", "LPBank"},
    {"970454", "Ban Viet (BVBank)"},
    {"970429", "SCB"},
    {"970452", "KienlongBank"},
    {"970409", "Bac A Bank"},
    {"970425", "ABBANK"},
    {"970428", "Nam A Bank"},
    {"970433", "VietBank"},
    {"970427", "VietABank"},
    {"970412", "PVcomBank"},
    {"970419", "NCB"},
    {"970430", "PGBank"},
    {"970400", "Saigonbank"},
    {"970406", "Vikki Bank (DongA)"},
    {"970424", "Shinhan Bank"},
    {"970458", "UOB"},
    {"970457", "Woori Bank"},
    {"963388", "Timo"},
    {"546034", "CAKE by VPBank"},
    {"546035", "Ubank by VPBank"},
}};

namespace detail
{
inline std::string Trim(const std::string& text)
{
    const auto first = text.find_first_not_of(" \t\r\n");
    if (first == std::string::npos)
        return {};
    const auto last = text.find_last_not_of(" \t\r\n");
    return text.substr(first, last - first + 1);
}

inline std::uint32_t DecodeUtf8(const std::string& s, std::size_t& i)
{
    const auto b0 = static_cast<std::uint8_t>(s[i]);
    if (b0 < 0x80u)
    {
        ++i;
        return b0;
    }
    if ((b0 & 0xE0u) == 0xC0u && i + 1 < s.size())
    {
        const auto b1 = static_cast<std::uint8_t>(s[i + 1]);
        i += 2;
        return ((b0 & 0x1Fu) << 6) | (b1 & 0x3Fu);
    }
    if ((b0 & 0xF0u) == 0xE0u && i + 2 < s.size())
    {
        const auto b1 = static_cast<std::uint8_t>(s[i + 1]);
        const auto b2 = static_cast<std::uint8_t>(s[i + 2]);
        i += 3;
        return ((b0 & 0x0Fu) << 12) | ((b1 & 0x3Fu) << 6) | (b2 & 0x3Fu);
    }
    if ((b0 & 0xF8u) == 0xF0u && i + 3 < s.size())
    {
        i += 4;
        return ' ';
    }
    ++i;
    return ' ';
}

inline char FoldVietnameseCodepoint(std::uint32_t cp)
{
    if (cp >= 0x20u && cp <= 0x7Eu)
        return static_cast<char>(cp);
    if (cp >= 0x0300u && cp <= 0x036Fu)
        return '\0';
    if (cp == 0x0111u)
        return 'd';
    if (cp == 0x0110u)
        return 'D';
    switch (cp)
    {
    case 0x00E0u: case 0x00E1u: case 0x1EA3u: case 0x00E3u: case 0x1EA1u:
    case 0x0103u: case 0x1EB1u: case 0x1EAFu: case 0x1EB3u: case 0x1EB5u: case 0x1EB7u:
    case 0x00E2u: case 0x1EA7u: case 0x1EA5u: case 0x1EA9u: case 0x1EABu: case 0x1EADu:
        return 'a';
    case 0x00C0u: case 0x00C1u: case 0x1EA2u: case 0x00C3u: case 0x1EA0u:
    case 0x0102u: case 0x1EB0u: case 0x1EAEu: case 0x1EB2u: case 0x1EB4u: case 0x1EB6u:
    case 0x00C2u: case 0x1EA6u: case 0x1EA4u: case 0x1EA8u: case 0x1EAAu: case 0x1EACu:
        return 'A';
    case 0x00E8u: case 0x00E9u: case 0x1EBBu: case 0x1EBDu: case 0x1EB9u:
    case 0x00EAu: case 0x1EC1u: case 0x1EBFu: case 0x1EC3u: case 0x1EC5u: case 0x1EC7u:
        return 'e';
    case 0x00C8u: case 0x00C9u: case 0x1EBAu: case 0x1EBCu: case 0x1EB8u:
    case 0x00CAu: case 0x1EC0u: case 0x1EBEu: case 0x1EC2u: case 0x1EC4u: case 0x1EC6u:
        return 'E';
    case 0x00ECu: case 0x00EDu: case 0x1EC9u: case 0x0129u: case 0x1ECBu:
        return 'i';
    case 0x00CCu: case 0x00CDu: case 0x1EC8u: case 0x0128u: case 0x1ECAu:
        return 'I';
    case 0x00F2u: case 0x00F3u: case 0x1ECFu: case 0x00F5u: case 0x1ECDu:
    case 0x00F4u: case 0x1ED3u: case 0x1ED1u: case 0x1ED5u: case 0x1ED7u: case 0x1ED9u:
    case 0x01A1u: case 0x1EDDu: case 0x1EDBu: case 0x1EDFu: case 0x1EE1u: case 0x1EE3u:
        return 'o';
    case 0x00D2u: case 0x00D3u: case 0x1ECEu: case 0x00D5u: case 0x1ECCu:
    case 0x00D4u: case 0x1ED2u: case 0x1ED0u: case 0x1ED4u: case 0x1ED6u: case 0x1ED8u:
    case 0x01A0u: case 0x1EDCu: case 0x1EDAu: case 0x1EDEu: case 0x1EE0u: case 0x1EE2u:
        return 'O';
    case 0x00F9u: case 0x00FAu: case 0x1EE7u: case 0x0169u: case 0x1EE5u:
    case 0x01B0u: case 0x1EEBu: case 0x1EE9u: case 0x1EEDu: case 0x1EEFu: case 0x1EF1u:
        return 'u';
    case 0x00D9u: case 0x00DAu: case 0x1EE6u: case 0x0168u: case 0x1EE4u:
    case 0x01AFu: case 0x1EEAu: case 0x1EE8u: case 0x1EECu: case 0x1EEEu: case 0x1EF0u:
        return 'U';
    case 0x1EF3u: case 0x00FDu: case 0x1EF7u: case 0x1EF9u: case 0x1EF5u:
        return 'y';
    case 0x1EF2u: case 0x00DDu: case 0x1EF6u: case 0x1EF8u: case 0x1EF4u:
        return 'Y';
    default:
        return ' ';
    }
}

inline std::string SanitizeAscii(const std::string& text)
{
    std::string raw;
    std::size_t i = 0;
    while (i < text.size())
    {
        const char ch = FoldVietnameseCodepoint(DecodeUtf8(text, i));
        if (ch != '\0')
            raw.push_back(ch);
    }
    std::string collapsed;
    bool prevSpace = false;
    for (const char ch : raw)
    {
        if (ch == ' ' || ch == '\t' || ch == '\r' || ch == '\n')
        {
            if (!collapsed.empty() && !prevSpace)
            {
                collapsed.push_back(' ');
                prevSpace = true;
            }
        }
        else
        {
            collapsed.push_back(ch);
            prevSpace = false;
        }
    }
    while (!collapsed.empty() && collapsed.back() == ' ')
        collapsed.pop_back();
    return collapsed;
}

inline std::string Tlv(const char* tag, const std::string& value)
{
    char lenBuf[4];
    std::snprintf(lenBuf, sizeof(lenBuf), "%02zu", value.size());
    return std::string(tag) + lenBuf + value;
}

struct QrVersionSpec
{
    int version;
    int size;
    int dataCodewords;
    int eccPerBlock;
    int blocks;
    std::array<int, 3> alignment;
    int alignmentCount;
};

inline constexpr std::array<QrVersionSpec, 10> kQrVersions = {{
    {1, 21, 16, 10, 1, {0, 0, 0}, 0},
    {2, 25, 28, 16, 1, {6, 18, 0}, 2},
    {3, 29, 44, 26, 1, {6, 22, 0}, 2},
    {4, 33, 64, 18, 2, {6, 26, 0}, 2},
    {5, 37, 86, 24, 2, {6, 30, 0}, 2},
    {6, 41, 108, 16, 4, {6, 34, 0}, 2},
    {7, 45, 124, 18, 4, {6, 22, 38}, 3},
    {8, 49, 154, 22, 4, {6, 24, 42}, 3},
    {9, 53, 182, 22, 5, {6, 26, 46}, 3},
    {10, 57, 216, 26, 5, {6, 28, 50}, 3},
}};

inline const auto& GfExp()
{
    static const auto tables = [] {
        struct Tables
        {
            std::array<std::uint8_t, 512> exp{};
            std::array<std::uint8_t, 256> log{};
        } t;
        int x = 1;
        for (int i = 0; i < 255; ++i)
        {
            t.exp[i] = static_cast<std::uint8_t>(x);
            t.log[x] = static_cast<std::uint8_t>(i);
            x <<= 1;
            if ((x & 0x100) != 0)
                x ^= 0x11D;
        }
        for (int i = 255; i < 512; ++i)
            t.exp[i] = t.exp[i - 255];
        return t;
    }();
    return tables;
}

inline std::uint8_t GfMul(std::uint8_t a, std::uint8_t b)
{
    if (a == 0 || b == 0)
        return 0;
    const auto& gf = GfExp();
    return gf.exp[gf.log[a] + gf.log[b]];
}

inline std::vector<std::uint8_t> RsRemainder(const std::uint8_t* data, std::size_t dataLen, int eccLen)
{
    const auto& gf = GfExp();
    std::vector<std::uint8_t> gen{1};
    for (int i = 0; i < eccLen; ++i)
    {
        std::vector<std::uint8_t> next(gen.size() + 1, 0);
        const std::uint8_t root = gf.exp[i];
        for (std::size_t j = 0; j < gen.size(); ++j)
        {
            next[j] ^= gen[j];
            next[j + 1] ^= GfMul(gen[j], root);
        }
        gen = std::move(next);
    }

    std::vector<std::uint8_t> res(static_cast<std::size_t>(eccLen), 0);
    for (std::size_t i = 0; i < dataLen; ++i)
    {
        const std::uint8_t factor = data[i] ^ res[0];
        for (int j = 0; j + 1 < eccLen; ++j)
            res[j] = res[j + 1];
        res[static_cast<std::size_t>(eccLen - 1)] = 0;
        for (int j = 0; j < eccLen; ++j)
            res[static_cast<std::size_t>(j)] ^= GfMul(gen[static_cast<std::size_t>(j + 1)], factor);
    }
    return res;
}

inline void AppendBits(std::vector<std::uint8_t>& bits, std::uint32_t value, int len)
{
    for (int i = len - 1; i >= 0; --i)
        bits.push_back(static_cast<std::uint8_t>((value >> i) & 1u));
}

inline const QrVersionSpec& PickVersion(std::size_t byteLen)
{
    for (const auto& spec : kQrVersions)
    {
        const int charCountBits = spec.version <= 9 ? 8 : 16;
        const std::size_t totalBits = static_cast<std::size_t>(4 + charCountBits) + byteLen * 8u;
        if (totalBits <= static_cast<std::size_t>(spec.dataCodewords) * 8u)
            return spec;
    }
    return kQrVersions.back();
}

inline std::vector<std::uint8_t> BuildCodewords(const std::string& bytes, const QrVersionSpec& spec)
{
    std::vector<std::uint8_t> bits;
    const int charCountBits = spec.version <= 9 ? 8 : 16;
    const std::size_t headerBytes = static_cast<std::size_t>((4 + charCountBits + 7) / 8);
    const std::size_t maxBytes = std::min<std::size_t>(bytes.size(), static_cast<std::size_t>(spec.dataCodewords) - headerBytes);
    AppendBits(bits, 0b0100, 4);
    AppendBits(bits, static_cast<std::uint32_t>(maxBytes), charCountBits);
    for (std::size_t i = 0; i < maxBytes; ++i)
        AppendBits(bits, static_cast<std::uint8_t>(bytes[i]), 8);

    const std::size_t maxBits = static_cast<std::size_t>(spec.dataCodewords) * 8u;
    AppendBits(bits, 0, static_cast<int>(std::min<std::size_t>(4, maxBits - bits.size())));
    while ((bits.size() % 8u) != 0)
        bits.push_back(0);
    constexpr std::array<std::uint8_t, 2> kPadBytes{0xEC, 0x11};
    std::size_t padIdx = 0;
    while (bits.size() < maxBits)
    {
        AppendBits(bits, kPadBytes[padIdx % 2u], 8);
        ++padIdx;
    }

    std::vector<std::uint8_t> data(static_cast<std::size_t>(spec.dataCodewords), 0);
    for (std::size_t i = 0; i < data.size(); ++i)
    {
        std::uint8_t b = 0;
        for (int j = 0; j < 8; ++j)
            b = static_cast<std::uint8_t>((b << 1) | bits[i * 8u + static_cast<std::size_t>(j)]);
        data[i] = b;
    }

    const int shortLen = spec.dataCodewords / spec.blocks;
    const int extraBlocks = spec.dataCodewords % spec.blocks;
    const int longStart = spec.blocks - extraBlocks;
    std::vector<std::vector<std::uint8_t>> blocks;
    std::vector<std::vector<std::uint8_t>> eccBlocks;
    std::size_t offset = 0;
    for (int b = 0; b < spec.blocks; ++b)
    {
        const int len = b >= longStart ? shortLen + 1 : shortLen;
        std::vector<std::uint8_t> slice(data.begin() + static_cast<std::ptrdiff_t>(offset),
                                        data.begin() + static_cast<std::ptrdiff_t>(offset + static_cast<std::size_t>(len)));
        eccBlocks.push_back(RsRemainder(slice.data(), slice.size(), spec.eccPerBlock));
        blocks.push_back(std::move(slice));
        offset += static_cast<std::size_t>(len);
    }

    std::vector<std::uint8_t> out;
    const int maxDataLen = shortLen + (extraBlocks > 0 ? 1 : 0);
    for (int i = 0; i < maxDataLen; ++i)
        for (const auto& blk : blocks)
            if (static_cast<std::size_t>(i) < blk.size())
                out.push_back(blk[static_cast<std::size_t>(i)]);
    for (int i = 0; i < spec.eccPerBlock; ++i)
        for (const auto& ecc : eccBlocks)
            out.push_back(ecc[static_cast<std::size_t>(i)]);
    return out;
}

inline void DrawFinder(std::vector<std::vector<std::uint8_t>>& modules, std::vector<std::vector<bool>>& reserved, int row, int col)
{
    const int size = static_cast<int>(modules.size());
    for (int r = -1; r <= 7; ++r)
    {
        for (int c = -1; c <= 7; ++c)
        {
            const int rr = row + r;
            const int cc = col + c;
            if (rr < 0 || rr >= size || cc < 0 || cc >= size)
                continue;
            reserved[rr][cc] = true;
            const bool inBox = r >= 0 && r <= 6 && c >= 0 && c <= 6;
            const bool border = r == 0 || r == 6 || c == 0 || c == 6;
            const bool center = r >= 2 && r <= 4 && c >= 2 && c <= 4;
            modules[rr][cc] = (inBox && (border || center)) ? 1 : 0;
        }
    }
}

inline void DrawAlignment(std::vector<std::vector<std::uint8_t>>& modules, std::vector<std::vector<bool>>& reserved, int cr, int cc)
{
    for (int r = -2; r <= 2; ++r)
    {
        for (int c = -2; c <= 2; ++c)
        {
            const int rr = cr + r;
            const int cc2 = cc + c;
            reserved[rr][cc2] = true;
            modules[rr][cc2] = (std::abs(r) == 2 || std::abs(c) == 2 || (r == 0 && c == 0)) ? 1 : 0;
        }
    }
}

inline int FormatBits(int mask)
{
    const int data = (0b00 << 3) | mask;
    int rem = data << 10;
    for (int i = 14; i >= 10; --i)
        if (((rem >> i) & 1) != 0)
            rem ^= 0x537 << (i - 10);
    return ((data << 10) | rem) ^ 0x5412;
}

inline void WriteFormat(std::vector<std::vector<std::uint8_t>>& modules, int mask)
{
    const int size = static_cast<int>(modules.size());
    const int bits = FormatBits(mask);
    for (int i = 0; i < 15; ++i)
    {
        // ISO/IEC 18004 Figure 25: MSB (bit 14) at (8,0)/(size-1,8) -> LSB (bit 0) at (0,8)/(8,size-1).
        const std::uint8_t bit = static_cast<std::uint8_t>((bits >> (14 - i)) & 1);
        if (i < 6)
            modules[8][i] = bit;
        else if (i < 8)
            modules[8][i + 1] = bit;
        else if (i == 8)
            modules[7][8] = bit;
        else
            modules[14 - i][8] = bit;

        if (i < 7)
            modules[size - 1 - i][8] = bit;
        else
            modules[8][size - 15 + i] = bit;
    }
    modules[size - 8][8] = 1;
}

inline int VersionBits(int version)
{
    int rem = version;
    for (int i = 0; i < 12; ++i)
        rem = (rem << 1) ^ ((rem >> 11) != 0 ? 0x1F25 : 0);
    return (version << 12) | rem;
}

inline void WriteVersion(std::vector<std::vector<std::uint8_t>>& modules, int version)
{
    if (version < 7)
        return;
    const int size = static_cast<int>(modules.size());
    const int bits = VersionBits(version);
    for (int i = 0; i < 18; ++i)
    {
        const std::uint8_t bit = static_cast<std::uint8_t>((bits >> i) & 1);
        const int a = size - 11 + (i % 3);
        const int b = i / 3;
        modules[b][a] = bit;
        modules[a][b] = bit;
    }
}

inline bool MaskBit(int mask, int r, int c)
{
    switch (mask)
    {
    case 0: return ((r + c) % 2) == 0;
    case 1: return (r % 2) == 0;
    case 2: return (c % 3) == 0;
    case 3: return ((r + c) % 3) == 0;
    case 4: return (((r / 2) + (c / 3)) % 2) == 0;
    case 5: return (((r * c) % 2) + ((r * c) % 3)) == 0;
    case 6: return ((((r * c) % 2) + ((r * c) % 3)) % 2) == 0;
    default: return ((((r + c) % 2) + ((r * c) % 3)) % 2) == 0;
    }
}

inline int PenaltyScore(const std::vector<std::vector<std::uint8_t>>& modules)
{
    const int n = static_cast<int>(modules.size());
    int score = 0;
    for (int r = 0; r < n; ++r)
    {
        int run = 1;
        for (int c = 1; c < n; ++c)
        {
            if (modules[r][c] == modules[r][c - 1])
            {
                ++run;
                if (run == 5)
                    score += 3;
                else if (run > 5)
                    score += 1;
            }
            else
            {
                run = 1;
            }
        }
    }
    for (int c = 0; c < n; ++c)
    {
        int run = 1;
        for (int r = 1; r < n; ++r)
        {
            if (modules[r][c] == modules[r - 1][c])
            {
                ++run;
                if (run == 5)
                    score += 3;
                else if (run > 5)
                    score += 1;
            }
            else
            {
                run = 1;
            }
        }
    }
    for (int r = 0; r < n - 1; ++r)
        for (int c = 0; c < n - 1; ++c)
        {
            const std::uint8_t v = modules[r][c];
            if (v == modules[r][c + 1] && v == modules[r + 1][c] && v == modules[r + 1][c + 1])
                score += 3;
        }
    return score;
}

inline void AppendBe32(std::string& out, std::uint32_t v)
{
    out.push_back(static_cast<char>((v >> 24) & 0xFFu));
    out.push_back(static_cast<char>((v >> 16) & 0xFFu));
    out.push_back(static_cast<char>((v >> 8) & 0xFFu));
    out.push_back(static_cast<char>(v & 0xFFu));
}

inline std::uint32_t Crc32(const std::uint8_t* data, std::size_t len)
{
    std::uint32_t crc = 0xFFFFFFFFu;
    for (std::size_t i = 0; i < len; ++i)
    {
        crc ^= data[i];
        for (int b = 0; b < 8; ++b)
            crc = (crc & 1u) != 0 ? ((crc >> 1) ^ 0xEDB88320u) : (crc >> 1);
    }
    return crc ^ 0xFFFFFFFFu;
}

inline void AppendPngChunk(std::string& out, const char* type, const std::string& data)
{
    AppendBe32(out, static_cast<std::uint32_t>(data.size()));
    std::string body;
    body.reserve(4 + data.size());
    body.append(type, 4);
    body.append(data);
    out.append(body);
    AppendBe32(out, Crc32(reinterpret_cast<const std::uint8_t*>(body.data()), body.size()));
}
} // namespace detail

inline std::string PresetBankName(const std::string& bin)
{
    const std::string clean = detail::Trim(bin);
    for (const auto& preset : kBankPresets)
        if (clean == preset.bin)
            return preset.name;
    return {};
}

inline std::string Crc16CcittFalse(const std::string& text)
{
    std::uint16_t crc = 0xFFFFu;
    for (const unsigned char ch : text)
    {
        crc ^= static_cast<std::uint16_t>(ch) << 8;
        for (int bit = 0; bit < 8; ++bit)
            crc = (crc & 0x8000u) != 0 ? static_cast<std::uint16_t>((crc << 1) ^ 0x1021u)
                                        : static_cast<std::uint16_t>(crc << 1);
    }
    char buf[5];
    std::snprintf(buf, sizeof(buf), "%04X", crc);
    return buf;
}

inline std::string BuildVietQrPayload(const std::string& bin,
                                      const std::string& account,
                                      const std::string& accountName,
                                      std::int64_t amount,
                                      const std::string& message)
{
    const std::string cleanBin = detail::Trim(bin);
    const std::string cleanAcct = detail::Trim(account);
    if (cleanBin.empty() || cleanAcct.empty())
        return {};
    const std::string beneficiary = detail::Tlv("00", cleanBin) + detail::Tlv("01", cleanAcct);
    const std::string merchantInfo = detail::Tlv("00", "A000000727") + detail::Tlv("01", beneficiary) + detail::Tlv("02", "QRIBFTTA");
    const std::int64_t cleanAmount = std::max<std::int64_t>(0, amount);
    const std::string initiation = cleanAmount > 0 ? "12" : "11";

    std::string payload = detail::Tlv("00", "01") + detail::Tlv("01", initiation) + detail::Tlv("38", merchantInfo)
                        + detail::Tlv("53", "704");
    if (cleanAmount > 0)
        payload += detail::Tlv("54", std::to_string(cleanAmount));
    payload += detail::Tlv("58", "VN");

    std::string name = detail::SanitizeAscii(accountName);
    if (name.size() > 25)
        name.resize(25);
    if (!name.empty())
        payload += detail::Tlv("59", name);

    std::string msg = detail::SanitizeAscii(message);
    if (msg.size() > 50)
        msg.resize(50);
    if (!msg.empty())
        payload += detail::Tlv("62", detail::Tlv("08", msg));

    const std::string unsignedPayload = payload + "6304";
    return unsignedPayload + Crc16CcittFalse(unsignedPayload);
}

inline std::vector<std::vector<std::uint8_t>> EncodeQrMatrix(const std::string& text)
{
    const auto& spec = detail::PickVersion(text.size());
    const int size = spec.size;
    const auto codewords = detail::BuildCodewords(text, spec);

    std::vector<std::vector<std::uint8_t>> base(size, std::vector<std::uint8_t>(size, 0));
    std::vector<std::vector<bool>> reserved(size, std::vector<bool>(size, false));

    detail::DrawFinder(base, reserved, 0, 0);
    detail::DrawFinder(base, reserved, 0, size - 7);
    detail::DrawFinder(base, reserved, size - 7, 0);

    for (int ir = 0; ir < spec.alignmentCount; ++ir)
        for (int ic = 0; ic < spec.alignmentCount; ++ic)
        {
            const int r = spec.alignment[ir];
            const int c = spec.alignment[ic];
            if (!reserved[r][c])
                detail::DrawAlignment(base, reserved, r, c);
        }

    for (int i = 8; i < size - 8; ++i)
    {
        reserved[6][i] = reserved[i][6] = true;
        base[6][i] = base[i][6] = (i % 2) == 0 ? 1 : 0;
    }

    for (int i = 0; i < 9; ++i)
        if (i < size)
        {
            reserved[8][i] = true;
            reserved[i][8] = true;
        }
    for (int i = 0; i < 8; ++i)
    {
        reserved[8][size - 1 - i] = true;
        reserved[size - 1 - i][8] = true;
    }
    reserved[size - 8][8] = true;
    if (spec.version >= 7)
    {
        for (int r = 0; r < 6; ++r)
            for (int c = 0; c < 3; ++c)
            {
                reserved[r][size - 11 + c] = true;
                reserved[size - 11 + c][r] = true;
            }
    }

    std::size_t bitIndex = 0;
    const std::size_t totalBits = codewords.size() * 8u;
    bool upward = true;
    for (int right = size - 1; right > 0; right -= 2)
    {
        if (right == 6)
            right = 5;
        for (int step = 0; step < size; ++step)
        {
            const int r = upward ? size - 1 - step : step;
            for (int dx = 0; dx < 2; ++dx)
            {
                const int c = right - dx;
                if (reserved[r][c])
                    continue;
                const std::uint8_t bit = bitIndex < totalBits
                    ? static_cast<std::uint8_t>((codewords[bitIndex >> 3] >> (7 - (bitIndex & 7u))) & 1u)
                    : 0;
                base[r][c] = bit;
                ++bitIndex;
            }
        }
        upward = !upward;
    }

    detail::WriteVersion(base, spec.version);

    int bestScore = 0x7FFFFFFF;
    auto bestGrid = base;
    for (int mask = 0; mask < 8; ++mask)
    {
        auto candidate = base;
        for (int r = 0; r < size; ++r)
            for (int c = 0; c < size; ++c)
                if (!reserved[r][c] && detail::MaskBit(mask, r, c))
                    candidate[r][c] ^= 1u;
        detail::WriteFormat(candidate, mask);
        const int score = detail::PenaltyScore(candidate);
        if (score < bestScore)
        {
            bestScore = score;
            bestGrid = std::move(candidate);
        }
    }
    return bestGrid;
}

inline std::string RenderVietQrPng(const std::string& payload, int modulePx = 3, int quietModules = 2)
{
    if (payload.empty() || modulePx <= 0 || quietModules < 0)
        return {};
    const auto grid = EncodeQrMatrix(payload);
    const int n = static_cast<int>(grid.size());
    const int totalModules = n + quietModules * 2;
    const int pxSize = totalModules * modulePx;

    // Raw RGBA32 scanlines: filter byte (0) + pxSize * 4 bytes per row.
    std::string raw;
    raw.reserve(static_cast<std::size_t>(pxSize) * static_cast<std::size_t>(1 + pxSize * 4));
    for (int y = 0; y < pxSize; ++y)
    {
        raw.push_back('\0');
        const int mr = y / modulePx - quietModules;
        for (int x = 0; x < pxSize; ++x)
        {
            const int mc = x / modulePx - quietModules;
            const bool dark = mr >= 0 && mr < n && mc >= 0 && mc < n && grid[mr][mc] == 1;
            const char v = dark ? '\0' : static_cast<char>(0xFF);
            raw.push_back(v);
            raw.push_back(v);
            raw.push_back(v);
            raw.push_back(static_cast<char>(0xFF));
        }
    }

    // Zlib stored-blocks stream (uncompressed, valid for any PNG decoder).
    std::string zlib;
    zlib.reserve(raw.size() + 64);
    zlib.push_back('\x78');
    zlib.push_back('\x01');
    std::size_t pos = 0;
    while (pos < raw.size())
    {
        const std::size_t chunk = std::min<std::size_t>(65535u, raw.size() - pos);
        const bool isLast = pos + chunk >= raw.size();
        const auto len = static_cast<std::uint16_t>(chunk);
        const auto nlen = static_cast<std::uint16_t>(~len);
        zlib.push_back(isLast ? '\x01' : '\x00');
        zlib.push_back(static_cast<char>(len & 0xFFu));
        zlib.push_back(static_cast<char>((len >> 8) & 0xFFu));
        zlib.push_back(static_cast<char>(nlen & 0xFFu));
        zlib.push_back(static_cast<char>((nlen >> 8) & 0xFFu));
        zlib.append(raw.data() + pos, chunk);
        pos += chunk;
    }

    std::uint32_t s1 = 1u;
    std::uint32_t s2 = 0u;
    for (const unsigned char b : raw)
    {
        s1 = (s1 + b) % 65521u;
        s2 = (s2 + s1) % 65521u;
    }
    detail::AppendBe32(zlib, (s2 << 16) | s1);

    std::string ihdr;
    detail::AppendBe32(ihdr, static_cast<std::uint32_t>(pxSize));
    detail::AppendBe32(ihdr, static_cast<std::uint32_t>(pxSize));
    ihdr.push_back('\x08'); // 8-bit
    ihdr.push_back('\x06'); // RGBA
    ihdr.push_back('\x00'); // deflate
    ihdr.push_back('\x00'); // filter
    ihdr.push_back('\x00'); // non-interlaced

    std::string png = "\x89PNG\r\n\x1A\n";
    detail::AppendPngChunk(png, "IHDR", ihdr);
    detail::AppendPngChunk(png, "IDAT", zlib);
    detail::AppendPngChunk(png, "IEND", {});
    return png;
}
} // namespace mu::ui::hnmo::vietqr

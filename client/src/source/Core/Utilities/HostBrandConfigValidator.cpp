#include "Core/Utilities/HostBrandConfigValidator.h"

#include <algorithm>
#include <cctype>
#include <fstream>
#include <vector>

namespace Core::Utilities
{
namespace
{
[[nodiscard]] bool EqualsIgnoreCase(std::string_view a, std::string_view b) noexcept
{
    if (a.size() != b.size())
    {
        return false;
    }
    for (std::size_t i = 0; i < a.size(); ++i)
    {
        if (std::tolower(static_cast<unsigned char>(a[i])) != std::tolower(static_cast<unsigned char>(b[i])))
        {
            return false;
        }
    }
    return true;
}

[[nodiscard]] bool HasTraversalOrRoot(std::string_view rel) noexcept
{
    if (rel.empty() || rel.find('\0') != std::string_view::npos)
    {
        return true;
    }
    if (rel.front() == '/' || rel.front() == '\\')
    {
        return true;
    }
    if (rel.size() >= 2 && std::isalpha(static_cast<unsigned char>(rel[0])) && rel[1] == ':')
    {
        return true;
    }
    std::size_t pos = 0;
    while (pos <= rel.size())
    {
        const std::size_t sep = rel.find_first_of("/\\", pos);
        const std::string_view seg = (sep == std::string_view::npos) ? rel.substr(pos) : rel.substr(pos, sep - pos);
        if (seg == "..")
        {
            return true;
        }
        if (sep == std::string_view::npos)
        {
            break;
        }
        pos = sep + 1;
    }
    return false;
}
} // namespace

std::string SanitizeHostWindowTitle(std::string_view rawTitle, std::string_view defaultTitle, std::size_t maxBytes)
{
    std::string out;
    if (maxBytes == 0)
    {
        return std::string(defaultTitle);
    }

    out.reserve(std::min(rawTitle.size(), maxBytes));
    std::size_t i = 0;
    while (i < rawTitle.size() && out.size() < maxBytes)
    {
        const auto byte = static_cast<std::uint8_t>(rawTitle[i]);
        if (byte < 0x20u || byte == 0x7Fu)
        {
            ++i;
            continue;
        }

        std::size_t seqLen = 1;
        if ((byte & 0x80u) == 0x00u)
        {
            seqLen = 1;
        }
        else if ((byte & 0xE0u) == 0xC0u)
        {
            seqLen = 2;
        }
        else if ((byte & 0xF0u) == 0xE0u)
        {
            seqLen = 3;
        }
        else if ((byte & 0xF8u) == 0xF0u)
        {
            seqLen = 4;
        }
        else
        {
            ++i;
            continue;
        }

        if (i + seqLen > rawTitle.size())
        {
            break;
        }
        bool ok = true;
        for (std::size_t k = 1; k < seqLen; ++k)
        {
            if ((static_cast<std::uint8_t>(rawTitle[i + k]) & 0xC0u) != 0x80u)
            {
                ok = false;
                break;
            }
        }
        if (!ok)
        {
            ++i;
            continue;
        }
        if (out.size() + seqLen > maxBytes)
        {
            break;
        }
        out.append(rawTitle.substr(i, seqLen));
        i += seqLen;
    }

    while (!out.empty() && out.back() == ' ')
    {
        out.pop_back();
    }
    while (!out.empty() && out.front() == ' ')
    {
        out.erase(out.begin());
    }

    if (out.empty())
    {
        return std::string(defaultTitle);
    }
    return out;
}

bool IsAllowedIconExtension(const std::filesystem::path& path) noexcept
{
    const std::string ext = path.extension().string();
    return EqualsIgnoreCase(ext, ".ico") || EqualsIgnoreCase(ext, ".png");
}

bool HasValidIconMagic(const std::filesystem::path& path, std::span<const std::uint8_t> bytes) noexcept
{
    const std::string ext = path.extension().string();
    if (EqualsIgnoreCase(ext, ".png"))
    {
        return bytes.size() >= 8 && bytes[0] == 0x89u && bytes[1] == 'P' && bytes[2] == 'N' && bytes[3] == 'G' &&
               bytes[4] == 0x0Du && bytes[5] == 0x0Au && bytes[6] == 0x1Au && bytes[7] == 0x0Au;
    }
    if (EqualsIgnoreCase(ext, ".ico"))
    {
        return bytes.size() >= 6 && bytes[0] == 0x00u && bytes[1] == 0x00u && bytes[2] == 0x01u && bytes[3] == 0x00u;
    }
    return false;
}

bool IsSafeContainedIconPath(const std::filesystem::path& brandRoot, std::string_view relativeIconPath,
                             std::filesystem::path& outResolvedPath)
{
    outResolvedPath.clear();
    if (brandRoot.empty() || HasTraversalOrRoot(relativeIconPath))
    {
        return false;
    }

    const std::filesystem::path rel(relativeIconPath);
    if (!IsAllowedIconExtension(rel))
    {
        return false;
    }

    std::error_code ec;
    const std::filesystem::path normRoot = brandRoot.lexically_normal();
    const std::filesystem::path candidate = (normRoot / rel).lexically_normal();

    auto rootIt = normRoot.begin();
    auto candIt = candidate.begin();
    for (; rootIt != normRoot.end(); ++rootIt, ++candIt)
    {
        if (candIt == candidate.end() || *rootIt != *candIt)
        {
            return false;
        }
    }

    if (std::filesystem::is_symlink(candidate, ec) || ec)
    {
        return false;
    }

    outResolvedPath = candidate;
    return true;
}

HostBrandConfigResult ValidateHostBrandConfig(const std::filesystem::path& brandRoot, std::string_view rawTitle,
                                              std::string_view relativeIconPath, std::size_t maxIconBytes)
{
    HostBrandConfigResult result;
    result.windowTitle = SanitizeHostWindowTitle(rawTitle);

    std::filesystem::path resolved;
    if (!IsSafeContainedIconPath(brandRoot, relativeIconPath, resolved))
    {
        return result;
    }

    std::error_code ec;
    if (!std::filesystem::is_regular_file(resolved, ec) || ec)
    {
        return result;
    }

    const std::uintmax_t fileSize = std::filesystem::file_size(resolved, ec);
    if (ec || fileSize == 0 || fileSize > maxIconBytes)
    {
        return result;
    }

    std::ifstream in(resolved, std::ios::binary);
    if (!in)
    {
        return result;
    }
    std::vector<std::uint8_t> header(8, 0);
    in.read(reinterpret_cast<char*>(header.data()), static_cast<std::streamsize>(header.size()));
    const auto readCount = static_cast<std::size_t>(in.gcount());
    if (!HasValidIconMagic(resolved, std::span<const std::uint8_t>(header.data(), readCount)))
    {
        return result;
    }

    result.useCustomIcon = true;
    result.resolvedIconPath = std::move(resolved);
    return result;
}
} // namespace Core::Utilities

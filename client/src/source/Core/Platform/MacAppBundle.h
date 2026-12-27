#pragma once

#ifdef __APPLE__

#include <cctype>
#include <cstdint>
#include <cstdlib>
#include <filesystem>
#include <string>
#include <string_view>

#include <mach-o/dyld.h>

namespace mu::platform
{
inline bool EqualsIgnoreCaseAscii(std::string_view a, std::string_view b)
{
    if (a.size() != b.size())
        return false;
    for (std::size_t i = 0; i < a.size(); ++i)
    {
        if (std::tolower(static_cast<unsigned char>(a[i])) != std::tolower(static_cast<unsigned char>(b[i])))
            return false;
    }
    return true;
}

inline bool EndsWithAppExtensionAscii(std::string_view name)
{
    constexpr std::string_view suffix = ".app";
    return name.size() > suffix.size() &&
           EqualsIgnoreCaseAscii(name.substr(name.size() - suffix.size()), suffix);
}

inline bool HasMacAppBundleComponent(const std::filesystem::path& path)
{
    bool prevWasApp = false;
    for (const auto& component : path.lexically_normal())
    {
        const std::string part = component.string();
        if (part.empty() || part == ".")
            continue;
        if (prevWasApp && EqualsIgnoreCaseAscii(part, "Contents"))
            return true;
        prevWasApp = EndsWithAppExtensionAscii(part);
    }
    return prevWasApp;
}

inline bool IsPathInsideMacAppBundle(const std::filesystem::path& path)
{
    if (path.empty())
        return false;
    if (HasMacAppBundleComponent(path))
        return true;
    std::error_code ec;
    const std::filesystem::path resolved = std::filesystem::weakly_canonical(path, ec);
    return !ec && HasMacAppBundleComponent(resolved);
}

inline std::filesystem::path CurrentExecutablePathMac()
{
    std::uint32_t size = 0;
    _NSGetExecutablePath(nullptr, &size);
    if (size == 0)
        return {};
    std::string buffer(size, '\0');
    if (_NSGetExecutablePath(buffer.data(), &size) != 0)
        return {};
    return std::filesystem::path(buffer.c_str());
}

struct MacScreenshotLocation
{
    // Full path passed to WriteJpeg (empty if no writable user folder exists outside a .app bundle).
    std::filesystem::path filePath;
    // Human-readable location for the in-game "Screenshot Saved" notice.
    std::string displayText;
};

// Resolves where a relative screenshot filename should be saved on macOS.
// Outside a .app bundle, leaves the relative filename unchanged.
// Inside a .app bundle, writes under $HOME/Pictures/HNMO (falling back to Application Support/HNMO/screenshots
// and then temp/HNMO/screenshots), creating the folder first and never returning a path inside a .app bundle.
inline MacScreenshotLocation ResolveMacScreenshotLocation(
    const std::filesystem::path& fileName,
    const std::filesystem::path& workingDirectory,
    const std::filesystem::path& executablePath = CurrentExecutablePathMac(),
    const std::filesystem::path& homeDirOverride = {})
{
    if (!IsPathInsideMacAppBundle(workingDirectory) && !IsPathInsideMacAppBundle(executablePath))
    {
        return {fileName, fileName.string()};
    }

    std::filesystem::path homeDir = homeDirOverride;
    if (homeDir.empty())
    {
        if (const char* envHome = std::getenv("HOME"); envHome != nullptr && envHome[0] != '\0')
        {
            homeDir = envHome;
        }
    }

    const auto tryCandidate = [&](const std::filesystem::path& dir, const std::string& displayPrefix)
        -> MacScreenshotLocation
    {
        if (dir.empty() || IsPathInsideMacAppBundle(dir))
            return {};
        std::error_code ec;
        std::filesystem::create_directories(dir, ec);
        if (ec || !std::filesystem::is_directory(dir, ec) || ec)
            return {};
        return {dir / fileName, displayPrefix + "/" + fileName.string()};
    };

    if (!homeDir.empty())
    {
        if (auto loc = tryCandidate(homeDir / "Pictures" / "HNMO", "~/Pictures/HNMO"); !loc.filePath.empty())
            return loc;
        if (auto loc = tryCandidate(homeDir / "Library" / "Application Support" / "HNMO" / "screenshots",
                                    "~/Library/Application Support/HNMO/screenshots");
            !loc.filePath.empty())
            return loc;
    }

    std::error_code tempEc;
    const std::filesystem::path tempDir = std::filesystem::temp_directory_path(tempEc);
    if (!tempEc)
    {
        const std::filesystem::path fallbackDir = tempDir / "HNMO" / "screenshots";
        if (auto loc = tryCandidate(fallbackDir, fallbackDir.string()); !loc.filePath.empty())
            return loc;
    }

    return {};
}
} // namespace mu::platform

#endif

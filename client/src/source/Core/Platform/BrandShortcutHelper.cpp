// <copyright file="BrandShortcutHelper.cpp" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#include "Core/Platform/BrandShortcutHelper.h"

#include <cctype>
#include <string>

#ifdef _WIN32
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#include <Windows.h>
#include <Objbase.h>
#include <ShlObj.h>
#include <ShObjIdl.h>
#endif

namespace Core::Platform
{
namespace
{
bool EndsWithInsensitive(std::string_view text, std::string_view suffix) noexcept
{
    if (text.size() < suffix.size())
    {
        return false;
    }
    const std::size_t offset = text.size() - suffix.size();
    for (std::size_t i = 0; i < suffix.size(); ++i)
    {
        const auto a = static_cast<unsigned char>(text[offset + i]);
        const auto b = static_cast<unsigned char>(suffix[i]);
        if (std::tolower(a) != std::tolower(b))
        {
            return false;
        }
    }
    return true;
}

std::string ParentDirectoryOf(std::string_view path)
{
    const std::size_t pos = path.find_last_of("\\/");
    if (pos == std::string_view::npos)
    {
        return {};
    }
    return std::string(path.substr(0, pos));
}

std::string JoinPath(std::string_view dir, std::string_view file)
{
    std::string out(dir);
    if (!out.empty() && out.back() != '\\' && out.back() != '/')
    {
        out.push_back('\\');
    }
    out.append(file);
    return out;
}

#ifdef _WIN32
std::wstring Utf8ToWide(std::string_view utf8)
{
    if (utf8.empty())
    {
        return {};
    }
    const int needed = MultiByteToWideChar(CP_UTF8, 0, utf8.data(), static_cast<int>(utf8.size()), nullptr, 0);
    if (needed <= 0)
    {
        return {};
    }
    std::wstring wide(static_cast<std::size_t>(needed), L'\0');
    MultiByteToWideChar(CP_UTF8, 0, utf8.data(), static_cast<int>(utf8.size()), wide.data(), needed);
    return wide;
}
#endif
} // namespace

bool ValidateIcoHeader(std::span<const std::uint8_t> icoBytes) noexcept
{
    if (icoBytes.size() < 6u)
    {
        return false;
    }

    const std::uint16_t reserved = static_cast<std::uint16_t>(icoBytes[0])
        | (static_cast<std::uint16_t>(icoBytes[1]) << 8);
    const std::uint16_t imageType = static_cast<std::uint16_t>(icoBytes[2])
        | (static_cast<std::uint16_t>(icoBytes[3]) << 8);
    const std::uint16_t imageCount = static_cast<std::uint16_t>(icoBytes[4])
        | (static_cast<std::uint16_t>(icoBytes[5]) << 8);

    if (reserved != 0u || imageType != 1u || imageCount == 0u)
    {
        return false;
    }

    const std::size_t requiredHeaderBytes = 6u + static_cast<std::size_t>(imageCount) * 16u;
    return icoBytes.size() >= requiredHeaderBytes;
}

std::string SanitizeShortcutFileName(std::string_view rawName)
{
    std::string clean;
    clean.reserve(rawName.size() + 4u);

    for (const char ch : rawName)
    {
        const auto uch = static_cast<unsigned char>(ch);
        if (uch < 0x20u || ch == '\\' || ch == '/' || ch == ':' || ch == '*'
            || ch == '?' || ch == '"' || ch == '<' || ch == '>' || ch == '|')
        {
            continue;
        }
        clean.push_back(ch);
    }

    while (!clean.empty() && (clean.back() == ' ' || clean.back() == '.'))
    {
        clean.pop_back();
    }
    while (!clean.empty() && clean.front() == ' ')
    {
        clean.erase(clean.begin());
    }

    if (clean.empty())
    {
        clean = "HNMO";
    }

    if (!EndsWithInsensitive(clean, ".lnk"))
    {
        clean.append(".lnk");
    }
    return clean;
}

std::optional<BrandShortcutPlan> BuildBrandShortcutPlan(
    const BrandShortcutSpec& spec,
    std::string_view desktopDirectory)
{
    if (spec.targetExePath.empty() || desktopDirectory.empty())
    {
        return std::nullopt;
    }

    BrandShortcutPlan plan;
    plan.lnkFilePath = JoinPath(desktopDirectory, SanitizeShortcutFileName(spec.shortcutName));
    plan.targetExePath = spec.targetExePath;
    plan.workingDirectory = spec.workingDirectory.empty()
        ? ParentDirectoryOf(spec.targetExePath)
        : spec.workingDirectory;
    plan.arguments = spec.arguments;

    if (!spec.brandIcoPath.empty() && EndsWithInsensitive(spec.brandIcoPath, ".ico"))
    {
        plan.iconPath = spec.brandIcoPath;
        plan.iconIndex = spec.iconIndex >= 0 ? spec.iconIndex : 0;
    }
    else
    {
        plan.iconPath = spec.targetExePath;
        plan.iconIndex = 0;
    }

    plan.description = spec.description;
    plan.modifiesTargetExecutable = false;
    return plan;
}

bool CreateOrUpdateDesktopShortcut(const BrandShortcutPlan& plan)
{
#ifdef _WIN32
    if (plan.lnkFilePath.empty() || plan.targetExePath.empty())
    {
        return false;
    }

    const HRESULT comInit = CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED);
    const bool shouldUninit = SUCCEEDED(comInit);
    if (FAILED(comInit) && comInit != RPC_E_CHANGED_MODE)
    {
        return false;
    }

    bool saved = false;
    IShellLinkW* shellLink = nullptr;
    if (SUCCEEDED(CoCreateInstance(CLSID_ShellLink, nullptr, CLSCTX_INPROC_SERVER, IID_IShellLinkW,
                                   reinterpret_cast<void**>(&shellLink)))
        && shellLink != nullptr)
    {
        shellLink->SetPath(Utf8ToWide(plan.targetExePath).c_str());
        if (!plan.workingDirectory.empty())
        {
            shellLink->SetWorkingDirectory(Utf8ToWide(plan.workingDirectory).c_str());
        }
        if (!plan.arguments.empty())
        {
            shellLink->SetArguments(Utf8ToWide(plan.arguments).c_str());
        }
        if (!plan.iconPath.empty())
        {
            shellLink->SetIconLocation(Utf8ToWide(plan.iconPath).c_str(), plan.iconIndex);
        }
        if (!plan.description.empty())
        {
            shellLink->SetDescription(Utf8ToWide(plan.description).c_str());
        }

        IPersistFile* persistFile = nullptr;
        if (SUCCEEDED(shellLink->QueryInterface(IID_IPersistFile, reinterpret_cast<void**>(&persistFile)))
            && persistFile != nullptr)
        {
            saved = SUCCEEDED(persistFile->Save(Utf8ToWide(plan.lnkFilePath).c_str(), TRUE));
            persistFile->Release();
        }
        shellLink->Release();
    }

    if (shouldUninit)
    {
        CoUninitialize();
    }
    return saved;
#else
    (void)plan;
    return false;
#endif
}
} // namespace Core::Platform

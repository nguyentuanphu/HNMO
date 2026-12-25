#include "stdafx.h"
#ifdef KJH_ADD_INGAMESHOP_UI_SYSTEM
#include "ListManager.h"
#include <filesystem>
#include <iterator>

void CListManager::SetListManagerInfo(const wchar_t* LocalPath, CListVersionInfo Version)
{
    m_strLocalPath = LocalPath;
    m_Version = Version;
}

WZResult CListManager::LoadScriptList()
{
    return LoadScript();
}

std::wstring CListManager::GetScriptPath() const
{
    wchar_t versionFolder[MAX_PATH] = {};
    StringCchPrintf(versionFolder, std::size(versionFolder), L"%03d.%04d.%03d", m_Version.Zone, m_Version.year,
                    m_Version.yearId);

    return (std::filesystem::path(m_strLocalPath) / versionFolder / L"").wstring();
}
#endif

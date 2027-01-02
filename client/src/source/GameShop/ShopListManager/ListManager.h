#pragma once
#include "Include.h"

// Loads the script of the shop or of its banners: the folder of one version, below a folder of the client's data
// (the data packs or loose files). Nothing is downloaded, and the files are never changed.
class CListManager
{
public:
    CListManager() = default;
    virtual ~CListManager() = default;

    void SetListManagerInfo(const wchar_t* LocalPath, CListVersionInfo Version);

    WZResult LoadScriptList();

protected:
    // The version's folder, with a separator at its end.
    std::wstring GetScriptPath() const;

    virtual WZResult LoadScript() = 0;

private:
    std::wstring m_strLocalPath;
    CListVersionInfo m_Version{};
};

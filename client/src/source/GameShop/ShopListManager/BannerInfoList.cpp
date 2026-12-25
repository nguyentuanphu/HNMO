//************************************************************************
//
// Decompiled by @myheart, @synth3r
// <https://forum.ragezone.com/members/2000236254.html>
//
//
// FILE: BannerInfoList.cpp
//
//

#include "stdafx.h"
#ifdef KJH_ADD_INGAMESHOP_UI_SYSTEM
#include "BannerInfoList.h"
#include "BannerInfo.h"
#include "ScriptRows.h"

CBannerInfoList::CBannerInfoList() // OK
{
    this->Clear();
}

CBannerInfoList::~CBannerInfoList() // OK
{
}

WZResult CBannerInfoList::LoadBanner(std::wstring strDirPath, std::wstring strScriptFileName)
{
    const auto rows = GameShop::ScriptFile::ReadRows(strDirPath + strScriptFileName);
    if (!rows)
        return WZResult::BuildResult(ERROR_BANNER_OPEN_FAIL, 0, L"banner file open fail");

    this->Clear();

    for (const std::wstring& row : *rows)
    {
        CBannerInfo info;
        if (info.SetBanner(row, strDirPath))
            this->Append(info);
    }

    return WZResult::BuildSuccessResult();
}

void CBannerInfoList::Clear() // OK
{
    this->m_BannerInfos.clear();
}

int CBannerInfoList::GetSize() // OK
{
    return this->m_BannerInfos.size();
}

void CBannerInfoList::Append(CBannerInfo banner) // OK
{
    this->m_BannerInfos.insert(std::make_pair(banner.BannerSeq, banner));
}

void CBannerInfoList::SetFirst() // OK
{
    this->m_BannerInfoIter = this->m_BannerInfos.begin();
}
bool CBannerInfoList::GetNext(CBannerInfo& banner) // OK
{
    if (this->m_BannerInfoIter == this->m_BannerInfos.end())
        return 0;

    banner = this->m_BannerInfoIter->second;

    this->m_BannerInfoIter++;
    return 1;
}
#endif

//************************************************************************
//
// Decompiled by @myheart, @synth3r
// <https://forum.ragezone.com/members/2000236254.html>
//
//
// FILE: BannerInfo.cpp
//
//

#include "stdafx.h"
#ifdef KJH_ADD_INGAMESHOP_UI_SYSTEM
#include "BannerInfo.h"
#include "StringToken.h"
#include "StringMethod.h"

#include <iterator>

CBannerInfo::CBannerInfo() // OK
{
    memset(this->BannerName, 0, sizeof(this->BannerName));
    memset(this->BannerImageURL, 0, sizeof(this->BannerImageURL));
    memset(this->BannerImagePath, 0, sizeof(this->BannerImagePath));
    memset(this->BannerLinkURL, 0, sizeof(this->BannerLinkURL));
}
CBannerInfo::~CBannerInfo() // OK
{
}

bool CBannerInfo::SetBanner(std::wstring strdata, std::wstring strDirPath) // OK
{
    if (strdata.empty())
        return 0;

    CStringToken Token(strdata, L"@");

    if (Token.hasMoreTokens() == 0)
        return 0;

    this->BannerSeq = _wtoi(Token.nextToken().c_str());

    StringCchCopy(this->BannerName, std::size(this->BannerName), Token.nextToken().c_str());

    StringCchCopy(this->BannerImageURL, std::size(this->BannerImageURL), Token.nextToken().c_str());

    this->BannerOrder = _wtoi(Token.nextToken().c_str());
    this->BannerDirection = _wtoi(Token.nextToken().c_str());

    CStringMethod::ConvertStringToDateTime(this->BannerStartDate, Token.nextToken());
    CStringMethod::ConvertStringToDateTime(this->BannerEndDate, Token.nextToken());

    StringCchCopy(this->BannerLinkURL, std::size(this->BannerLinkURL), Token.nextToken().c_str());

    // The image is the file of that name next to the script, whether the script names it alone or with an address.
    const std::wstring image = this->BannerImageURL;
    const std::wstring fileName = image.substr(image.rfind(L'/') + 1);
    if (!fileName.empty())
    {
        StringCchPrintf(this->BannerImagePath, std::size(this->BannerImagePath), L"%ls%ls", strDirPath.c_str(),
                        fileName.c_str());
    }

    return 1;
}
#endif

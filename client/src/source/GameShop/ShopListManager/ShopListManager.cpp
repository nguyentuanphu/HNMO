//************************************************************************
//
// FILE: ShopListManager.cpp
// Removed #ifdef _WIN32 guard (Story 7.6.6)
//

#include "stdafx.h"
#ifdef KJH_ADD_INGAMESHOP_UI_SYSTEM
#include "ShopListManager.h"

CShopListManager::CShopListManager()
{
    // cppcheck-suppress [noCopyConstructor, noOperatorEq]
    this->m_ShopList = new CShopList;
}

CShopListManager::~CShopListManager()
{
    SAFE_DELETE(m_ShopList);
}

WZResult CShopListManager::LoadScript()
{
    const std::wstring path = GetScriptPath();

    WZResult result = m_ShopList->LoadCategroy((path + SHOPLIST_SCRIPT_CATEGORY).c_str());
    if (result.IsSuccess())
        result = m_ShopList->LoadPackage((path + SHOPLIST_SCRIPT_PACKAGE).c_str());
    if (result.IsSuccess())
        result = m_ShopList->LoadProduct((path + SHOPLIST_SCRIPT_PRODUCT).c_str());

    return result;
}
#endif

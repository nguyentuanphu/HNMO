//************************************************************************
//
// Decompiled by @myheart, @synth3r
// <https://forum.ragezone.com/members/2000236254.html>
//
//
// FILE: ShopList.cpp
//
//

#include "stdafx.h"
#ifdef KJH_ADD_INGAMESHOP_UI_SYSTEM
#include "ShopList.h"
#include "ScriptRows.h"

CShopList::CShopList() // OK
{
    this->m_CategoryListPtr = new CShopCategoryList;
    this->m_PackageListPtr = new CShopPackageList;
    this->m_ProductListPtr = new CShopProductList;
}

CShopList::~CShopList() // OK
{
    SAFE_DELETE(m_CategoryListPtr);
    SAFE_DELETE(m_PackageListPtr);
    SAFE_DELETE(m_ProductListPtr);
}

WZResult CShopList::LoadCategroy(const wchar_t* szFilePath) // OK
{
    const auto rows = GameShop::ScriptFile::ReadRows(szFilePath);
    if (!rows)
        return WZResult::BuildResult(ERROR_CATEGORY_OPEN_FAIL, 0, L"category file open fail");

    this->GetCategoryListPtr()->Clear();

    int rowsParsed = 0;
    for (const std::wstring& row : *rows)
    {
        CShopCategory cat;
        if (cat.SetCategory(row))
        {
            this->GetCategoryListPtr()->Append(cat);
            ++rowsParsed;
        }
    }

    // Make a zero-row decode impossible to mistake for success.
    // If the decoder ever mangles the catalog again, rowsParsed=0 (with a
    // non-zero row count) will be obvious in muConsoleDebug instead of
    // silently producing an empty shop grid with no error dialog.
    g_ConsoleDebug->Write(MCD_NORMAL, L"[XShop] LoadCategroy: parsed %d category rows from %d lines <%ls>", rowsParsed,
                          static_cast<int>(rows->size()), szFilePath);

    return WZResult::BuildSuccessResult();
}

WZResult CShopList::LoadPackage(const wchar_t* szFilePath) // OK
{
    const auto rows = GameShop::ScriptFile::ReadRows(szFilePath);
    if (!rows)
        return WZResult::BuildResult(ERROR_PACKAGE_OPEN_FAIL, 0, L"package file open fail");

    this->GetPackageListPtr()->Clear();

    for (const std::wstring& row : *rows)
    {
        CShopPackage pack;
        if (pack.SetPackage(row))
        {
            this->GetPackageListPtr()->Append(pack);
            this->GetCategoryListPtr()->InsertPackage(pack.ProductDisplaySeq, pack.PackageProductSeq);
        }
    }

    return WZResult::BuildSuccessResult();
}

WZResult CShopList::LoadProduct(const wchar_t* szFilePath) // OK
{
    const auto rows = GameShop::ScriptFile::ReadRows(szFilePath);
    if (!rows)
        return WZResult::BuildResult(ERROR_PRODUCT_OPEN_FAIL, 0, L"product file open fail");

    this->GetProductListPtr()->Clear();

    for (const std::wstring& row : *rows)
    {
        CShopProduct product;
        if (product.SetProduct(row))
            this->GetProductListPtr()->Append(product);
    }

    return WZResult::BuildSuccessResult();
}

void CShopList::SetCategoryListPtr(CShopCategoryList* CategoryListPtr) // OK
{
    m_CategoryListPtr = CategoryListPtr;
}

void CShopList::SetPackageListPtr(CShopPackageList* PackagePtr) // OK
{
    m_PackageListPtr = PackagePtr;
}

void CShopList::SetProductListPtr(CShopProductList* ProductListPtr) // OK
{
    m_ProductListPtr = ProductListPtr;
}
#endif

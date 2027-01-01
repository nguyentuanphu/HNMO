//*****************************************************************************
// File: LoginMainWin.h
//*****************************************************************************

#if !defined(AFX_LOGINMAINWIN_H__96B05A69_6360_4C8E_BD9C_20FC72EBE1C6__INCLUDED_)
#define AFX_LOGINMAINWIN_H__96B05A69_6360_4C8E_BD9C_20FC72EBE1C6__INCLUDED_

#pragma once

#include "UI/Core/WindowObject.h"
#include "UI/RmlBridge/RmlMemoryImage.h"
#include "UI/RmlBridge/RmlThemedView.h"
#include "GameShop/HostBrandRequest.h"

namespace Rml { class ElementDocument; }

// The login menu/credit button bar. Its two buttons are pure image buttons with no I18N text or
// dynamic state, so click detection is wired directly via Rml::Element::AddEventListener rather
// than an RmlModelBinder. RmlUi renders all of this bar's visuals. Not modal -- UpdateMouseEvent()
// claims only within its own bounding rect.
class CLoginMainWin : public mu::ui::window::CObject
{
protected:
    // This window's own bounding box (no shared rect facility on the CObject side).
    POINT m_ptPos;
    SIZE m_Size;

public:
    struct BarLayout
    {
        int leftMargin = 0;
        int rightMargin = 0;
        int width = 0;
        int height = 0;
        int minTop = 0;
        int maxTop = 0;
        int top = 0;
        float panelLeftPx = 0.0f;
        float panelTopPx = 0.0f;
        float panelWidthPx = 0.0f;
        float panelHeightPx = 0.0f;
    };

    static bool HasCornerDecoLayout(Rml::ElementDocument* document);
    static BarLayout CalculateLayout(int windowWidth, int windowHeight, bool legacyTheme,
                                     float scenePixelRatio, float dpRatio);
    static void ApplyPanelLayout(Rml::Element& panel, const BarLayout& layout);

    CLoginMainWin();
    ~CLoginMainWin() override;

    void Create();
    void Release();
    void SetPosition(int nXCoord, int nYCoord);
    void RefreshLayout();
    void Show(bool bShow) override;
    int GetLeftMargin() const
    {
        return m_Layout.leftMargin;
    }
    int GetTop() const
    {
        return m_Layout.top;
    }
    int GetWidth() const
    {
        return m_Size.cx;
    }
    int GetHeight() const
    {
        return m_Size.cy;
    }

    // Bound to the RmlUi document's click listeners; acts immediately rather than deferring to a
    // polled flag, since the listener firing is itself proof the click happened.
    void RmlClickMenu() { OpenSysMenu(); }
    void RmlClickCredit() { OpenCredits(); }

    // mu::ui::window::IObject
    bool Render() override
    {
        return true;
    }
    bool Update() override;
    // Claims any click within its own bounding box. Not modal.
    bool UpdateMouseEvent() override;
    bool UpdateKeyEvent() override
    {
        return true;
    }
    float GetLayerDepth() override
    {
        return 15.0f;
    }

private:
    void OpenSysMenu();
    void OpenCredits();
    void OnRmlBuilt();
    void OnRmlReloaded();
    void RequestHostBrand();
    void PollHostBrand();
    void SyncHostBrandModel();

    struct LoginMainRmlModel
    {
        Rml::String hostBrandSrc, hostBrandName, hostBrandTagline;
    };
    void BindRmlModel(Rml::DataModelConstructor& c, LoginMainRmlModel& model);

    BarLayout m_Layout;
    GameShop::HostBrand m_HostBrand;
    GameShop::HostBrandRequest m_HostBrandRequest;
    UI::RmlBridge::MemoryImage m_HostBrandImage;
    UI::RmlBridge::ThemedView<LoginMainRmlModel> m_RmlView{"login_main",
        [this](Rml::DataModelConstructor& c, LoginMainRmlModel& model) { BindRmlModel(c, model); },
        {{"Data/Interface/RmlUi/login_main.rml"}},
        {.afterBuild = [this] { OnRmlBuilt(); }, .afterReload = [this] { OnRmlReloaded(); }}};
};

extern CLoginMainWin g_LoginMainWin;

#endif // !defined(AFX_LOGINMAINWIN_H__96B05A69_6360_4C8E_BD9C_20FC72EBE1C6__INCLUDED_)

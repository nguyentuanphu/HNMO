//*****************************************************************************
// File: LoginMainWin.cpp
//*****************************************************************************

#include "stdafx.h"
#include "UI/Windows/LoginMainWin.h"

#include "Core/Input/Input.h"
#include "UI/Core/SceneUICoordinator.h"
#include "UI/Windows/SysMenuWin.h"
#include "UI/Windows/CreditWin.h"
#include "Network/Reconnect/LoginSceneReconnect.h"

#include "Render/RmlUi/RmlUiRuntime.h"
#include "UI/RmlBridge/RmlNativeText.h"
#include "UI/RmlBridge/RmlTheme.h"
#include "UI/Scaling/UITransform.h"
#include <RmlUi/Core/ElementDocument.h>
#include <RmlUi/Core/Element.h>
#include <RmlUi/Core/Event.h>
#include <RmlUi/Core/EventListener.h>
#include <RmlUi/Core/Property.h>
#include <algorithm>
#include <cmath>
#include <functional>

extern unsigned int WindowWidth, WindowHeight;

namespace
{
    // Legacy theme units (1rem = SceneWindowScale px): 54x30rem buttons, plus .btn-credit-deco
    // (left: -105rem, top: -59rem, 189x103rem) extending 30rem right and 14rem below #panel
    // (44rem below #panel top). Corner target: deco right = W and deco bottom = H - 30rem,
    // mirrored by #btn_menu at left = 30rem.
    constexpr float kLegacySideMarginRem = 30.0f;
    constexpr float kLegacyBtnWidthRem = 54.0f;
    constexpr float kLegacyBtnHeightRem = 30.0f;
    constexpr float kLegacyDecoLeftRem = -105.0f;
    constexpr float kLegacyDecoWidthRem = 189.0f;
    constexpr float kLegacyDecoTopOverhangRem = 59.0f;
    constexpr float kLegacyDecoHeightRem = 103.0f;
    constexpr float kLegacyDecoBottomMarginRem = 30.0f;

    // Modern theme units (1dp = TypographyScale px): 54x30dp buttons with 1dp border (32dp box),
    // plus 72x12dp captions at left/right -9dp and top 34dp (9dp side overhang, 46dp bottom extent).
    // Uses the same 30dp corner anchoring (caption bottom = H - 30dp, buttons bottom = H - 44dp).
    constexpr float kModernCornerMarginDp = 30.0f;
    constexpr float kModernBtnBoxHeightDp = 32.0f;
    constexpr float kModernCaptionBottomExtentDp = 46.0f;

    // Self-owning click->callback listener; simpler than an RmlModelBinder for two click slots.
    class ClickCallbackListener : public Rml::EventListener
    {
    public:
        explicit ClickCallbackListener(std::function<void()> callback) : m_Callback(std::move(callback)) {}
        void ProcessEvent(Rml::Event&) override { m_Callback(); }
        void OnDetach(Rml::Element*) override { delete this; }
    private:
        std::function<void()> m_Callback;
    };
}

CLoginMainWin g_LoginMainWin;

CLoginMainWin::CLoginMainWin() {}

CLoginMainWin::~CLoginMainWin()
{
    Release();
}

void CLoginMainWin::Create()
{
    Release();

    // Reads WindowWidth, not CInput::Instance().GetScreenWidth() -- the latter can go stale and
    // misplace #btn_credit, which anchors off #panel's right edge using this exact value.
    RefreshLayout();
    m_ptPos.x = m_Layout.leftMargin;
    m_ptPos.y = m_Layout.top;

    // Builds once, and is only repositioned and resized afterward.
    m_RmlView.Ensure();

    CSceneUICoordinator::Instance().GetNewStyleMng().AddUIObj(mu::ui::window::INTERFACE_LOGIN_MAIN, this);
    Show(false);
}

CLoginMainWin::BarLayout CLoginMainWin::CalculateLayout(int windowWidth, int windowHeight, bool legacyTheme,
                                                 float scenePixelRatio, float dpRatio)
{
    BarLayout layout;
    const float winW = static_cast<float>(std::max(0, windowWidth));
    const float winH = static_cast<float>(std::max(0, windowHeight));

    if (legacyTheme)
    {
        const float scale = std::max(scenePixelRatio, 1.0f);
        const float marginPx = kLegacySideMarginRem * scale;
        const float overhangPx = (kLegacyDecoLeftRem * scale) + (kLegacyDecoWidthRem * scale) - (kLegacyBtnWidthRem * scale);
        // Keep exact 30rem right/left corner anchoring; on fractional scales subtract 0.01px so
        // RmlUi's float addition never pushes deco.right 1-2 ULPs past WindowWidth.
        const float ulpSnap = (std::floor(scale) == scale) ? 0.0f : 0.01f;
        const float panelRightPx = std::max(0.0f, winW - overhangPx - ulpSnap);
        const float leftPx = std::min(marginPx, panelRightPx);

        const float minTopPx = kLegacyDecoTopOverhangRem * scale;
        const float bottomExtentPx = (-kLegacyDecoTopOverhangRem * scale) + (kLegacyDecoHeightRem * scale);
        const float bottomMarginPx = kLegacyDecoBottomMarginRem * scale;
        const float maxTopPx = std::max(minTopPx, winH - bottomExtentPx - ulpSnap);
        const float topPx = std::clamp(winH - bottomMarginPx - bottomExtentPx, minTopPx, maxTopPx);

        layout.leftMargin = static_cast<int>(std::lround(leftPx));
        layout.rightMargin = static_cast<int>(std::lround(winW - panelRightPx));
        layout.width = std::max(0, windowWidth - layout.leftMargin - layout.rightMargin);
        layout.height = static_cast<int>(std::lround(kLegacyBtnHeightRem * scale));
        layout.minTop = static_cast<int>(std::lround(minTopPx));
        layout.maxTop = std::max(layout.minTop, windowHeight - static_cast<int>(std::lround(bottomExtentPx)));
        layout.top = std::clamp(static_cast<int>(std::lround(topPx)), layout.minTop, layout.maxTop);
        layout.panelLeftPx = leftPx;
        layout.panelTopPx = topPx;
        layout.panelWidthPx = std::max(0.0f, panelRightPx - leftPx);
        layout.panelHeightPx = kLegacyBtnHeightRem * scale;
        return layout;
    }

    const float scale = std::max(dpRatio, 1.0f);
    const float marginPx = kModernCornerMarginDp * scale;
    const float bottomExtentPx = kModernCaptionBottomExtentDp * scale;
    const float bottomMarginPx = kModernCornerMarginDp * scale;
    const float maxTopPx = std::max(0.0f, winH - bottomExtentPx);
    const float topPx = std::clamp(winH - bottomMarginPx - bottomExtentPx, 0.0f, maxTopPx);

    layout.leftMargin = static_cast<int>(std::lround(marginPx));
    layout.rightMargin = layout.leftMargin;
    layout.width = std::max(0, windowWidth - layout.leftMargin - layout.rightMargin);
    layout.height = static_cast<int>(std::lround(kModernBtnBoxHeightDp * scale));
    layout.minTop = 0;
    layout.maxTop = std::max(0, windowHeight - static_cast<int>(std::lround(bottomExtentPx)));
    layout.top = std::clamp(static_cast<int>(std::lround(topPx)), layout.minTop, layout.maxTop);
    layout.panelLeftPx = marginPx;
    layout.panelTopPx = topPx;
    layout.panelWidthPx = std::max(0.0f, winW - 2.0f * marginPx);
    layout.panelHeightPx = kModernBtnBoxHeightDp * scale;
    return layout;
}

void CLoginMainWin::ApplyPanelLayout(Rml::Element& panel, const BarLayout& layout)
{
    panel.SetProperty(Rml::PropertyId::Left, Rml::Property(layout.panelLeftPx, Rml::Unit::PX));
    panel.SetProperty(Rml::PropertyId::Top, Rml::Property(layout.panelTopPx, Rml::Unit::PX));
    panel.SetProperty(Rml::PropertyId::Width, Rml::Property(layout.panelWidthPx, Rml::Unit::PX));
    panel.SetProperty(Rml::PropertyId::Height, Rml::Property(layout.panelHeightPx, Rml::Unit::PX));
}

void CLoginMainWin::OnRmlBuilt()
{
    Rml::ElementDocument* document = m_RmlView.Document();
    if (Rml::Element* e = document->GetElementById("btn_menu"))
        e->AddEventListener(Rml::EventId::Click, new ClickCallbackListener([this] { RmlClickMenu(); }));
    if (Rml::Element* e = document->GetElementById("btn_credit"))
        e->AddEventListener(Rml::EventId::Click, new ClickCallbackListener([this] { RmlClickCredit(); }));
    SetPosition(m_ptPos.x, m_ptPos.y);
}

void CLoginMainWin::OnRmlReloaded()
{
    // Re-anchor to the active theme's corner margins and height on live theme switch.
    RefreshLayout();
    SetPosition(m_Layout.leftMargin, m_Layout.top);
}

void CLoginMainWin::RefreshLayout()
{
    const int windowWidth = static_cast<int>(WindowWidth);
    const int windowHeight = static_cast<int>(WindowHeight);
    m_Layout = CalculateLayout(windowWidth, windowHeight, UI::RmlBridge::ThemeUsesNativeTextSize(),
                               UI::RmlBridge::SceneWindowPixelRatio(windowWidth, windowHeight),
                               UI::Scaling::TypographyScale(windowWidth, windowHeight));
    m_Size.cx = m_Layout.width;
    m_Size.cy = m_Layout.height;
}

void CLoginMainWin::Release()
{
    // Called explicitly at each scene transition; without it this bar's icons stay visible and
    // overlap the next scene's own UI. Hide, not unload -- the document is created once and reused.
    Show(false);
}

void CLoginMainWin::SetPosition(int nXCoord, int nYCoord)
{
    const int maxX =
        std::max(m_Layout.leftMargin, static_cast<int>(WindowWidth) - m_Layout.rightMargin - static_cast<int>(m_Size.cx));
    m_ptPos.x = std::clamp(nXCoord, m_Layout.leftMargin, maxX);
    m_ptPos.y = std::clamp(nYCoord, m_Layout.minTop, m_Layout.maxTop);

    // #panel's bounding box is a genuinely computed value (tied to screen size), so it stays
    // C++-pushed; its children position themselves via login_main.rcss's anchor rules instead.
    if (m_RmlView.Document())
    {
        if (Rml::Element* panel = m_RmlView.Document()->GetElementById("panel"))
        {
            if (m_ptPos.x == m_Layout.leftMargin && m_ptPos.y == m_Layout.top)
            {
                ApplyPanelLayout(*panel, m_Layout);
            }
            else
            {
                panel->SetProperty("left", std::to_string(m_ptPos.x) + "px");
                panel->SetProperty("top", std::to_string(m_ptPos.y) + "px");
                panel->SetProperty("width", std::to_string(m_Size.cx) + "px");
                panel->SetProperty("height", std::to_string(m_Size.cy) + "px");
            }
        }
    }
}

void CLoginMainWin::Show(bool bShow)
{
    mu::ui::window::CObject::Show(bShow);

    if (m_RmlView.Document())
    {
        if (bShow) m_RmlView.Document()->Show();
        else if (m_RmlView.Document()->IsVisible())
            m_RmlView.Document()->Hide();
    }
}

bool CLoginMainWin::UpdateMouseEvent()
{
    if (!IsVisible())
        return true;

    RECT rc;
    ::SetRect(&rc, m_ptPos.x, m_ptPos.y, m_ptPos.x + m_Size.cx, m_ptPos.y + m_Size.cy);
    if (::PtInRect(&rc, CInput::Instance().GetCursorPos()))
        return false;

    return true;
}

void CLoginMainWin::OpenSysMenu()
{
    g_SysMenuWin.Show(true);
}

void CLoginMainWin::OpenCredits()
{
    LoginSceneReconnect::Instance().RequestServerList();

    // The login scene switches to the credits' theme (PlayLogInSceneMusic).
    g_CreditWin.Show(true);
}

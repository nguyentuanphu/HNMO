//*****************************************************************************
// File: LoginMainWin.cpp
//*****************************************************************************

#include "stdafx.h"
#include "UI/Windows/LoginMainWin.h"

#include "Core/Input/Input.h"
#include "Data/GameConfig/GameConfig.h"
#include "GameLogic/SeasonNine/MetadataEndpoint.h"
#include "Scenes/SceneCore.h"
#include "UI/Core/SceneUICoordinator.h"
#include "UI/RmlBridge/RmlSyncField.h"
#include "UI/Windows/SysMenuWin.h"
#include "UI/Windows/CreditWin.h"
#include "I18N/All.h"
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
    // (left: -105rem, top: -59rem, 189x103rem) extending 30rem right and 14rem below #btn_credit
    // (44rem below #panel top). Corner target: deco.right == W and deco.bottom == H (0px gaps),
    // with #btn_menu anchored at left == 0 and bottom == H (#panel spans [0..W-30rem, H-44rem..H]).
    constexpr float kLegacyMenuLeftRem = 0.0f;
    constexpr float kLegacyBtnWidthRem = 54.0f;
    constexpr float kLegacyBtnHeightRem = 30.0f;
    constexpr float kLegacyDecoLeftRem = -105.0f;
    constexpr float kLegacyDecoWidthRem = 189.0f;
    constexpr float kLegacyDecoTopOverhangRem = 59.0f;
    constexpr float kLegacyDecoHeightRem = 103.0f;
    constexpr float kLegacyDecoBottomMarginRem = 0.0f;

    // Modern theme units (1dp = TypographyScale px): 54x30dp buttons with 1dp border (56x32dp box),
    // plus 56x12dp captions placed 14dp above the buttons so both #btn_menu (left == 0, bottom == H)
    // and #btn_credit (right == W, bottom == H) touch the bottom corners with zero clipping.
    constexpr float kModernCornerMarginDp = 0.0f;
    constexpr float kModernBtnBoxHeightDp = 32.0f;
    constexpr float kModernCaptionTopClearanceDp = 14.0f;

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

bool CLoginMainWin::HasCornerDecoLayout(Rml::ElementDocument* document)
{
    if (document == nullptr)
        return UI::RmlBridge::ThemeUsesNativeTextSize();
    if (Rml::Element* panel = document->GetElementById("panel"))
    {
        const Rml::Property* panelDisplay = panel->GetProperty(Rml::PropertyId::Display);
        if (panelDisplay != nullptr && panelDisplay->Get<Rml::Style::Display>() == Rml::Style::Display::None)
            return false;
    }
    Rml::Element* deco = document->QuerySelector(".btn-credit-deco");
    if (deco == nullptr)
        return false;
    const Rml::Property* display = deco->GetProperty(Rml::PropertyId::Display);
    return display != nullptr && display->Get<Rml::Style::Display>() != Rml::Style::Display::None;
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
        const float marginPx = kLegacyMenuLeftRem * scale;
        const float overhangPx = (kLegacyDecoLeftRem * scale) + (kLegacyDecoWidthRem * scale) - (kLegacyBtnWidthRem * scale);
        // Anchor deco right to W and bottom to H (0 px gaps). On fractional scales subtract 0.01px
        // so RmlUi's float addition stays <= W and <= H without 1-2 ULP overflow/clipping.
        const float ulpSnap = (std::floor(scale) == scale) ? 0.0f : 0.01f;
        const float panelRightPx = std::max(0.0f, winW - overhangPx - ulpSnap);
        const float leftPx = std::min(marginPx, panelRightPx);

        const float minTopPx = kLegacyDecoTopOverhangRem * scale;
        const float bottomExtentPx = (-kLegacyDecoTopOverhangRem * scale) + (kLegacyDecoHeightRem * scale);
        const float bottomMarginPx = kLegacyDecoBottomMarginRem * scale;
        const float maxTopPx = std::max(minTopPx, winH - bottomExtentPx - ulpSnap);
        const float topPx = std::clamp(winH - bottomMarginPx - bottomExtentPx - ulpSnap, minTopPx, maxTopPx);

        layout.leftMargin = static_cast<int>(std::lround(leftPx));
        layout.rightMargin = static_cast<int>(std::lround(winW - panelRightPx));
        layout.width = std::max(0, windowWidth - layout.leftMargin - layout.rightMargin);
        layout.height = static_cast<int>(std::lround(bottomExtentPx));
        layout.minTop = static_cast<int>(std::lround(minTopPx));
        layout.maxTop = std::max(layout.minTop, windowHeight - layout.height);
        layout.top = std::clamp(static_cast<int>(std::lround(topPx)), layout.minTop, layout.maxTop);
        layout.panelLeftPx = leftPx;
        layout.panelTopPx = topPx;
        layout.panelWidthPx = std::max(0.0f, panelRightPx - leftPx);
        layout.panelHeightPx = bottomExtentPx;
        return layout;
    }

    const float scale = std::max(dpRatio, 1.0f);
    const float ulpSnap = (std::floor(scale) == scale) ? 0.0f : 0.01f;
    const float marginPx = kModernCornerMarginDp * scale;
    const float minTopPx = kModernCaptionTopClearanceDp * scale;
    const float boxHeightPx = kModernBtnBoxHeightDp * scale;
    const float maxTopPx = std::max(minTopPx, winH - boxHeightPx - ulpSnap);
    const float topPx = std::clamp(winH - marginPx - boxHeightPx - ulpSnap, minTopPx, maxTopPx);

    layout.leftMargin = static_cast<int>(std::lround(marginPx));
    layout.rightMargin = layout.leftMargin;
    layout.width = std::max(0, windowWidth - layout.leftMargin - layout.rightMargin);
    layout.height = static_cast<int>(std::lround(boxHeightPx));
    layout.minTop = static_cast<int>(std::lround(minTopPx));
    layout.maxTop = std::max(layout.minTop, windowHeight - layout.height);
    layout.top = std::clamp(static_cast<int>(std::lround(topPx)), layout.minTop, layout.maxTop);
    layout.panelLeftPx = marginPx;
    layout.panelTopPx = topPx;
    layout.panelWidthPx = std::max(0.0f, winW - 2.0f * marginPx - ulpSnap);
    layout.panelHeightPx = boxHeightPx;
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
    RefreshLayout();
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
    const bool decoLayout = HasCornerDecoLayout(m_RmlView.Document());
    const float decoScale = UI::RmlBridge::ThemeUsesNativeTextSize()
                                ? UI::RmlBridge::SceneWindowPixelRatio(windowWidth, windowHeight)
                                : UI::Scaling::TypographyScale(windowWidth, windowHeight);
    m_Layout = CalculateLayout(windowWidth, windowHeight, decoLayout, decoScale,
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
        if (Rml::Element* caption = m_RmlView.Document()->GetElementById("credit_caption"))
        {
            caption->SetInnerRML(mu_wchar_to_utf8(I18N::Game::Credits));
        }
        if (bShow)
        {
            RequestHostBrand();
            SyncHostBrandModel();
            m_RmlView.Document()->Show();
        }
        else if (m_RmlView.Document()->IsVisible())
            m_RmlView.Document()->Hide();
    }
}

void CLoginMainWin::BindRmlModel(Rml::DataModelConstructor& c, LoginMainRmlModel& model)
{
    c.Bind("host_brand_src", &model.hostBrandSrc);
    c.Bind("host_brand_name", &model.hostBrandName);
    c.Bind("host_brand_tagline", &model.hostBrandTagline);
}

void CLoginMainWin::RequestHostBrand()
{
    const auto endpoint = GameLogic::SeasonNine::ResolveMetadataEndpoint(
        GameLogic::SeasonNine::BuildMetadataEndpointSettings(szServerIpAddress, GameConfig::GetInstance()));
    const std::string server = endpoint.ok ? endpoint.BaseUrl() : std::string{};
    if (m_HostBrand.SetServer(server))
        m_HostBrandImage.Set(m_HostBrand.LogoBytes(), m_HostBrand.LogoExt());
    if (server.empty())
        return;

    m_HostBrandRequest.Start(server, m_HostBrand.LogoUrl(), m_HostBrand.LogoSha256(),
                             [endpoint](std::shared_ptr<const std::atomic<bool>> cancelled)
                             { return GameLogic::SeasonNine::MakeCancelableMetadataFetcher(endpoint, std::move(cancelled)); });
}

void CLoginMainWin::PollHostBrand()
{
    auto answer = m_HostBrandRequest.Poll();
    if (answer && m_HostBrand.Apply(std::move(*answer)))
        m_HostBrandImage.Set(m_HostBrand.LogoBytes(), m_HostBrand.LogoExt());
}

void CLoginMainWin::SyncHostBrandModel()
{
    if (!m_RmlView.Document())
        return;
    auto& binder = m_RmlView.Binder();

    SyncField(binder, &LoginMainRmlModel::hostBrandSrc, "host_brand_src", Rml::String(m_HostBrandImage.Source()));
    SyncField(binder, &LoginMainRmlModel::hostBrandName, "host_brand_name", Rml::String(m_HostBrand.ServerName()));
    SyncField(binder, &LoginMainRmlModel::hostBrandTagline, "host_brand_tagline",
              Rml::String(m_HostBrand.PickTagline(GameConfig::GetInstance().IsVietnamese())));
}

bool CLoginMainWin::Update()
{
    PollHostBrand();
    SyncHostBrandModel();
    return true;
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

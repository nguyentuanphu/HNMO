#include "stdafx.h"
#include "UI/MuHelper/UltimateAutoPlayWindow.h"

#include "Data/GameConfig/GameConfig.h"
#include "GameLogic/SeasonNine/SeasonNineClientState.h"
#include "MUHelper/MuHelper.h"
#include "MUHelper/MuHelperHnmoState.h"
#include "UI/Core/WindowSystem.h"
#include "UI/MuHelper/MuHelperConfigWindow.h"
#include "UI/RmlBridge/RmlDocumentVisibility.h"
#include "UI/RmlBridge/RmlSyncField.h"

namespace mu::ui::window
{
    namespace
    {
        bool IsVietnamese()
        {
            return GameConfig::GetInstance().IsVietnamese();
        }

        Rml::String Tx(const char* en, const char* vi)
        {
            return IsVietnamese() ? vi : en;
        }
    }

    CUltimateAutoPlayWindow::~CUltimateAutoPlayWindow()
    {
        Release();
    }

    bool CUltimateAutoPlayWindow::Create(CManager* pNewUIMng)
    {
        if (pNewUIMng == nullptr)
            return false;

        m_pNewUIMng = pNewUIMng;
        m_pNewUIMng->AddUIObj(INTERFACE_ULTIMATE_AUTOPLAY, this);
        Show(true);
        return true;
    }

    void CUltimateAutoPlayWindow::Release()
    {
        if (m_RmlView.Document())
            m_RmlView.Document()->Hide();
        m_RmlView.Release();

        if (m_pNewUIMng)
        {
            m_pNewUIMng->RemoveUIObj(this);
            m_pNewUIMng = nullptr;
        }
    }

    bool CUltimateAutoPlayWindow::Update()
    {
        SyncRmlModel();
        return true;
    }

    bool CUltimateAutoPlayWindow::ShouldShowHud() const
    {
        // Unified into the single AutoPlay config window; never show a separate floating HUD bar.
        return false;
    }

    void CUltimateAutoPlayWindow::OpenSettings() const
    {
        if (!GameLogic::SeasonNine::ClientState().MuHelperEnabled())
            return;

        CMuHelperConfigWindow* configWin = nullptr;
        if (m_pNewUIMng != nullptr)
        {
            configWin = dynamic_cast<CMuHelperConfigWindow*>(m_pNewUIMng->FindUIObj(INTERFACE_MUHELPER));
        }

        if (g_pNewUISystem && g_pNewUISystem->GetNewUIManager() == m_pNewUIMng && m_pNewUIMng != nullptr)
        {
            g_pNewUISystem->Show(INTERFACE_MUHELPER);
            if (configWin != nullptr)
            {
                configWin->SelectTab(3);
            }
            return;
        }

        if (m_pNewUIMng)
        {
            m_pNewUIMng->ShowInterface(INTERFACE_MUHELPER, true);
            if (configWin != nullptr)
            {
                configWin->SelectTab(3);
            }
        }
    }

    void CUltimateAutoPlayWindow::SyncDocVisibility(bool sceneAllowsShow)
    {
        const bool show = sceneAllowsShow && ShouldShowHud();
        if (!show && !m_RmlView.Document())
            return;

        if (show)
            SyncRmlModel();
        else
            SyncField(m_RmlView.Binder(), &UltimateAutoPlayRmlModel::visible, "visible", false);

        UI::RmlBridge::SyncDocumentVisibility(m_RmlView.Document(), show);
    }

    void CUltimateAutoPlayWindow::BindRmlModel(Rml::DataModelConstructor& c, UltimateAutoPlayRmlModel& model)
    {
        c.Bind("visible", &model.visible);
        c.Bind("minimized", &model.minimized);
        c.Bind("metrics_hidden", &model.metricsHidden);
        c.Bind("town_hidden", &model.townHidden);
        c.Bind("active", &model.active);
        c.Bind("on_trip", &model.onTrip);
        c.Bind("is_vip", &model.isVip);
        c.Bind("status_text", &model.statusText);
        c.Bind("vip_label", &model.vipLabel);
        c.Bind("kills_label", &model.killsLabel);
        c.Bind("kills", &model.kills);
        c.Bind("exp_hr", &model.expHr);
        c.Bind("toggle_label", &model.toggleLabel);
        c.Bind("town_label", &model.townLabel);
        c.Bind("open_label", &model.openLabel);
        c.Bind("minimize_label", &model.minimizeLabel);

        c.BindEventCallback("uap_toggle",
            [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&)
            {
                MUHelper::g_MuHelper.Toggle();
            });
        c.BindEventCallback("uap_town",
            [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&)
            {
                // Town-trip automation is unimplemented on the desktop client and hidden from the HUD.
            });
        c.BindEventCallback("uap_open",
            [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&)
            {
                OpenSettings();
            });
        c.BindEventCallback("uap_minimize",
            [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&)
            {
                m_minimized = !m_minimized;
                SyncRmlModel();
            });
    }

    void CUltimateAutoPlayWindow::SyncRmlModel()
    {
        const bool shouldShow = ShouldShowHud();
        if (!shouldShow && !m_RmlView.Document())
            return;

        m_RmlView.Ensure();
        if (!m_RmlView.Document())
            return;

        const auto& state = MUHelper::HnmoState();
        const auto& policy = state.Policy();
        const auto& stats = state.Stats();
        const bool active = MUHelper::g_MuHelper.IsActive();
        const bool onTrip = state.OnTrip();
        const bool visible = shouldShow;

        SyncField(m_RmlView.Binder(), &UltimateAutoPlayRmlModel::visible, "visible", visible);
        SyncField(m_RmlView.Binder(), &UltimateAutoPlayRmlModel::minimized, "minimized", m_minimized);
        SyncField(m_RmlView.Binder(), &UltimateAutoPlayRmlModel::metricsHidden, "metrics_hidden", true);
        SyncField(m_RmlView.Binder(), &UltimateAutoPlayRmlModel::townHidden, "town_hidden", true);
        SyncField(m_RmlView.Binder(), &UltimateAutoPlayRmlModel::active, "active", active);
        SyncField(m_RmlView.Binder(), &UltimateAutoPlayRmlModel::onTrip, "on_trip", onTrip);
        SyncField(m_RmlView.Binder(), &UltimateAutoPlayRmlModel::isVip, "is_vip", false);

        Rml::String status = onTrip
            ? Tx("Ultimate: Trip", "Ultimate: Về thành")
            : (active ? Tx("Ultimate: ON", "Ultimate: BẬT") : Tx("Ultimate: OFF", "Ultimate: TẮT"));
        SyncField(m_RmlView.Binder(), &UltimateAutoPlayRmlModel::statusText, "status_text", status);
        SyncField(m_RmlView.Binder(), &UltimateAutoPlayRmlModel::vipLabel, "vip_label",
            Rml::String(policy.vipLevel >= 2 ? "VIP 2+" : "VIP"));
        SyncField(m_RmlView.Binder(), &UltimateAutoPlayRmlModel::killsLabel, "kills_label", Tx("Kills", "Quái"));
        SyncField(m_RmlView.Binder(), &UltimateAutoPlayRmlModel::kills, "kills", std::to_string(stats.kills));

        const uint64_t expHr = stats.elapsedMs >= 5000 ? (stats.expGained * 3600000ULL) / stats.elapsedMs : 0ULL;
        SyncField(m_RmlView.Binder(), &UltimateAutoPlayRmlModel::expHr, "exp_hr", std::to_string(expHr));
        SyncField(m_RmlView.Binder(), &UltimateAutoPlayRmlModel::toggleLabel, "toggle_label",
            active ? Tx("Stop", "Dừng") : Tx("Start", "Chạy"));
        SyncField(m_RmlView.Binder(), &UltimateAutoPlayRmlModel::townLabel, "town_label", Tx("Town", "Về thành"));
        SyncField(m_RmlView.Binder(), &UltimateAutoPlayRmlModel::openLabel, "open_label",
            Tx("Settings (Z)", "Cài đặt (Z)"));
        SyncField(m_RmlView.Binder(), &UltimateAutoPlayRmlModel::minimizeLabel, "minimize_label",
            Rml::String(m_minimized ? "+" : "-"));
    }
}

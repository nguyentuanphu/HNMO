#include "stdafx.h"
#include "UI/MuHelper/UltimateAutoPlayWindow.h"

#include "Data/GameConfig/GameConfig.h"
#include "MUHelper/MuHelper.h"
#include "MUHelper/MuHelperHnmoState.h"
#include "UI/Core/WindowSystem.h"
#include "UI/RmlBridge/RmlDocumentVisibility.h"
#include "UI/RmlBridge/RmlSyncField.h"

namespace mu::ui::window
{
    namespace
    {
        bool IsVietnamese()
        {
            const std::wstring lang = GameConfig::GetInstance().GetLanguageSelection();
            return lang.rfind(L"Vie", 0) == 0 || lang.rfind(L"vi", 0) == 0 || lang.rfind(L"Vi", 0) == 0;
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
        m_RmlView.Ensure();
        Show(true);
        return true;
    }

    void CUltimateAutoPlayWindow::Release()
    {
        m_RmlView.Release();
        m_pNewUIMng = nullptr;
    }

    bool CUltimateAutoPlayWindow::Update()
    {
        SyncRmlModel();
        return true;
    }

    void CUltimateAutoPlayWindow::SyncDocVisibility(bool sceneAllowsShow)
    {
        m_RmlView.Ensure();
        const auto& state = MUHelper::HnmoState();
        const bool show = sceneAllowsShow && IsVisible() && state.Policy().enabled && state.Settings().showUltimateHud;
        UI::RmlBridge::SyncDocumentVisibility(m_RmlView.Document(), show);
    }

    void CUltimateAutoPlayWindow::BindRmlModel(Rml::DataModelConstructor& c, UltimateAutoPlayRmlModel& model)
    {
        c.Bind("visible", &model.visible);
        c.Bind("minimized", &model.minimized);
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
                MUHelper::HnmoState().SetOnTrip(true, "Town");
            });
        c.BindEventCallback("uap_open",
            [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&)
            {
                if (g_pNewUISystem)
                    g_pNewUISystem->Show(INTERFACE_MUHELPER);
            });
        c.BindEventCallback("uap_minimize",
            [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&)
            {
                m_minimized = !m_minimized;
            });
    }

    void CUltimateAutoPlayWindow::SyncRmlModel()
    {
        m_RmlView.Ensure();
        if (!m_RmlView.Document())
            return;

        const auto& state = MUHelper::HnmoState();
        const auto& policy = state.Policy();
        const auto& stats = state.Stats();
        const bool active = MUHelper::g_MuHelper.IsActive();
        const bool onTrip = state.OnTrip();
        const bool visible = policy.enabled && state.Settings().showUltimateHud;

        SyncField(m_RmlView.Binder(), &UltimateAutoPlayRmlModel::visible, "visible", visible);
        SyncField(m_RmlView.Binder(), &UltimateAutoPlayRmlModel::minimized, "minimized", m_minimized);
        SyncField(m_RmlView.Binder(), &UltimateAutoPlayRmlModel::active, "active", active);
        SyncField(m_RmlView.Binder(), &UltimateAutoPlayRmlModel::onTrip, "on_trip", onTrip);
        SyncField(m_RmlView.Binder(), &UltimateAutoPlayRmlModel::isVip, "is_vip", policy.isVip);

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
            Tx("Ultimate (Alt+Z)", "Cài đặt (Alt+Z)"));
        SyncField(m_RmlView.Binder(), &UltimateAutoPlayRmlModel::minimizeLabel, "minimize_label",
            Rml::String(m_minimized ? "+" : "-"));
    }
}

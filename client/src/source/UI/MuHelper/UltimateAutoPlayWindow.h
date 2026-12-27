#pragma once

#include "UI/Core/WindowObject.h"
#include "UI/Core/WindowManager.h"
#include "UI/RmlBridge/RmlThemedView.h"

namespace mu::ui::window
{
    struct UltimateAutoPlayRmlModel
    {
        bool visible = false;
        bool minimized = false;
        bool metricsHidden = true;
        bool townHidden = true;
        bool active = false;
        bool onTrip = false;
        bool isVip = false;
        Rml::String statusText;
        Rml::String vipLabel;
        Rml::String killsLabel;
        Rml::String kills;
        Rml::String expHr;
        Rml::String toggleLabel;
        Rml::String townLabel;
        Rml::String openLabel;
        Rml::String minimizeLabel;
    };

    // Floating Ultimate Auto Play HUD pill (#hnmo-ultimate-hud) backed by ultimate_autoplay_window.rml.
    class CUltimateAutoPlayWindow : public CObject
    {
    public:
        CUltimateAutoPlayWindow() = default;
        ~CUltimateAutoPlayWindow() override;

        bool Create(CManager* pNewUIMng);
        void Release();

        bool UpdateMouseEvent() override { return true; }
        bool UpdateKeyEvent() override { return true; }
        bool Update() override;
        bool Render() override { return true; }
        float GetLayerDepth() override { return 4.3f; }
        void SyncDocVisibility(bool sceneAllowsShow);
        Rml::ElementDocument* Document() const { return m_RmlView.Document(); }

    private:
        bool ShouldShowHud() const;
        void OpenSettings() const;
        void BindRmlModel(Rml::DataModelConstructor& c, UltimateAutoPlayRmlModel& model);
        void SyncRmlModel();

        CManager* m_pNewUIMng = nullptr;
        bool m_minimized = false;

        UI::RmlBridge::ThemedView<UltimateAutoPlayRmlModel> m_RmlView{"ultimate_autoplay_window",
            [this](Rml::DataModelConstructor& c, UltimateAutoPlayRmlModel& model) { BindRmlModel(c, model); },
            {{"Data/Interface/RmlUi/ultimate_autoplay_window.rml"}}};
    };
}

#pragma once

#include "UI/Core/WindowObject.h"
#include "UI/RmlBridge/RmlStackingOrder.h"
#include "UI/RmlBridge/RmlThemedView.h"
#include "UI/Windows/MatchingRmlModel.h"

#include <vector>

namespace mu::ui::window
{
class CManager;

class CMatchingWindow : public CObject
{
public:
    static constexpr float LayerDepth = UI::RmlBridge::ForegroundPanelLayerDepth;

    CMatchingWindow();
    ~CMatchingWindow() override;

    bool Create(CManager* pNewUIMng);
    void Release();

    bool UpdateMouseEvent() override;
    bool UpdateKeyEvent() override;
    bool Update() override;
    bool Render() override;

    Rml::ElementDocument* GetPlacedDocument() const override { return m_RmlView.Document(); }
    float GetLayerDepth() override { return LayerDepth; }
    float GetKeyEventOrder() override { return 7.0f; }

    void OpenningProcess();
    void ClosingProcess();

private:
    struct Listing
    {
        int kind = 0;
        Rml::String leader;
        Rml::String title;
        int minLevel = 1;
    };

    void BuildRmlUi();
    void SyncRmlModel();
    void BindRmlModel(Rml::DataModelConstructor& c, MatchingRmlModel& model);

    CManager* m_pNewUIMng = nullptr;
    UI::RmlBridge::ThemedView<MatchingRmlModel> m_RmlView{"matching_window",
        [this](Rml::DataModelConstructor& c, MatchingRmlModel& model) { BindRmlModel(c, model); },
        {{"Data/Interface/RmlUi/matching_window.rml"}}};
    bool m_PendingClose = false;
    int m_ActiveTab = 0;
    bool m_PendingPost = false;
    std::vector<Listing> m_Listings;
};
} // namespace mu::ui::window

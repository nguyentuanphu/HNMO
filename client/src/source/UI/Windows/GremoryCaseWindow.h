#pragma once

#include "UI/Core/WindowObject.h"
#include "UI/RmlBridge/RmlStackingOrder.h"
#include "UI/RmlBridge/RmlThemedView.h"
#include "UI/Windows/GremoryCaseRmlModel.h"

namespace mu::ui::window
{
class CManager;

class CGremoryCaseWindow : public CObject
{
public:
    static constexpr float LayerDepth = UI::RmlBridge::ForegroundPanelLayerDepth;

    CGremoryCaseWindow();
    ~CGremoryCaseWindow() override;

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
    struct RewardItem
    {
        int id = 0;
        int storage = 0;
        Rml::String name;
        Rml::String meta;
    };

    void BuildRmlUi();
    void SyncRmlModel();
    void BindRmlModel(Rml::DataModelConstructor& c, GremoryCaseRmlModel& model);

    CManager* m_pNewUIMng = nullptr;
    UI::RmlBridge::ThemedView<GremoryCaseRmlModel> m_RmlView{"gremory_case",
        [this](Rml::DataModelConstructor& c, GremoryCaseRmlModel& model) { BindRmlModel(c, model); },
        {{"Data/Interface/RmlUi/gremory_case.rml"}}};
    bool m_PendingClose = false;
    int m_ActiveTab = 0;
    int m_PendingClaimId = 0;
    std::vector<RewardItem> m_Items;
};
} // namespace mu::ui::window

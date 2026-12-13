#pragma once

#include "UI/Core/WindowObject.h"
#include "UI/RmlBridge/RmlStackingOrder.h"
#include "UI/RmlBridge/RmlThemedView.h"
#include "UI/Windows/EventInventoryRmlModel.h"

#include <string>
#include <vector>

namespace mu::ui::window
{
class CManager;

class CEventInventoryWindow : public CObject
{
public:
    static constexpr float LayerDepth = UI::RmlBridge::ForegroundPanelLayerDepth;

    CEventInventoryWindow();
    ~CEventInventoryWindow() override;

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
    void BuildRmlUi();
    void SyncRmlModel();
    void BindRmlModel(Rml::DataModelConstructor& c, EventInventoryRmlModel& model);

    CManager* m_pNewUIMng = nullptr;
    UI::RmlBridge::ThemedView<EventInventoryRmlModel> m_RmlView{"event_inventory",
        [this](Rml::DataModelConstructor& c, EventInventoryRmlModel& model) { BindRmlModel(c, model); },
        {{"Data/Interface/RmlUi/event_inventory.rml"}}};
    bool m_PendingClose = false;
    std::vector<int> m_SelectedSlots;
    std::string m_PendingCommand;
};
} // namespace mu::ui::window

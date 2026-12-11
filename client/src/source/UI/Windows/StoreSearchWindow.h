#pragma once

#include "UI/Core/WindowObject.h"
#include "UI/RmlBridge/RmlStackingOrder.h"
#include "UI/RmlBridge/RmlThemedView.h"
#include "UI/Windows/StoreSearchRmlModel.h"

namespace mu::ui::window
{
class CManager;

class CStoreSearchWindow : public CObject
{
public:
    static constexpr float LayerDepth = UI::RmlBridge::ForegroundPanelLayerDepth;

    CStoreSearchWindow();
    ~CStoreSearchWindow() override;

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
    void BindRmlModel(Rml::DataModelConstructor& c, StoreSearchRmlModel& model);

    CManager* m_pNewUIMng = nullptr;
    UI::RmlBridge::ThemedView<StoreSearchRmlModel> m_RmlView{"store_search",
        [this](Rml::DataModelConstructor& c, StoreSearchRmlModel& model) { BindRmlModel(c, model); },
        {{"Data/Interface/RmlUi/store_search.rml"}}};
    bool m_PendingClose = false;
    int m_PendingOpenKey = -1;
};
} // namespace mu::ui::window

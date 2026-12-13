#pragma once

#include "GameLogic/SeasonNine/S9ServerFeatures.h"
#include "UI/Core/WindowObject.h"
#include "UI/RmlBridge/RmlStackingOrder.h"
#include "UI/RmlBridge/RmlThemedView.h"
#include "UI/Windows/StoreSearchRmlModel.h"

#include <cstddef>
#include <cstdint>
#include <optional>
#include <string>

namespace mu::ui::window
{
class CManager;

/// Season 9 Personal Store Search: the server searches every open personal store by item name (F5 6A -> F5 6B) and
/// tells the seller, the map and the position. Buying still means walking to the store; a store in view can be
/// inspected.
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

    /// F5 6B from the server; false for any other packet.
    bool HandlePacket(const std::uint8_t* data, std::size_t size);

private:
    void BuildRmlUi();
    void SyncRmlModel();
    void BindRmlModel(Rml::DataModelConstructor& c, StoreSearchRmlModel& model);
    void Search();

    CManager* m_pNewUIMng = nullptr;
    UI::RmlBridge::ThemedView<StoreSearchRmlModel> m_RmlView{"store_search",
        [this](Rml::DataModelConstructor& c, StoreSearchRmlModel& model) { BindRmlModel(c, model); },
        {{"Data/Interface/RmlUi/store_search.rml"}}};
    bool m_PendingClose = false;
    bool m_PendingSearch = false;
    int m_PendingOpenKey = -1;
    std::string m_PendingOpenSeller;
    std::optional<GameLogic::SeasonNine::Features::StoreSearchResult> m_Result;
    Rml::String m_Status;
    bool m_StatusError = false;
};
} // namespace mu::ui::window

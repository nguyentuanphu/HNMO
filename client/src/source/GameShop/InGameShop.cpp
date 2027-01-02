
#include "stdafx.h"
#include "I18N/All.h"

#ifdef PBG_ADD_INGAMESHOP_UI_ITEMSHOP
#include "App/Platform/Windows/iexplorer.h"
#include "UI/Core/WindowSystem.h"
#include "UI/RmlBridge/RmlElementBox.h"
#include "UI/RmlBridge/RmlPointer.h"
#include "InGameShop.h"
#include "MsgBoxIGSBuyPackageItem.h"
#include "MsgBoxIGSBuySelectItem.h"
#include "MsgBoxIGSSendGift.h"
#include "MsgBoxIGSStorageItemInfo.h"
#include "MsgBoxIGSGiftStorageItemInfo.h"
#include "Data/GameConfig/GameConfig.h"
#include "GameLogic/SeasonNine/MetadataEndpoint.h"
#include "GameLogic/SeasonNine/RealmDiscovery.h"
#include "GameLogic/SeasonNine/SeasonNineClientState.h"
#include "World/MapInfra/MapManager.h"
#include "Audio/DSPlaySound.h"
#include "UI/Core/WindowCommon.h"
#include "UI/Events/EventPreview.h"
#include "Core/Utilities/StringUtils.h"
#include "UI/RmlBridge/RmlSyncField.h"
#include "UI/RmlBridge/RmlDocumentVisibility.h"
#include "UI/RmlBridge/RmlNativeTextSize.h"
#include "GameShop/HostWebsite.h"
#include "Scenes/SceneCore.h" // szServerIpAddress
#include <RmlUi/Core/ElementDocument.h>
#include <RmlUi/Core/Event.h>

#include <algorithm>

static_assert(GameShop::kStorageTextLength == MAX_TEXT_LENGTH);
static_assert(GameShop::kStorageUserNameSize == MAX_USERNAME_SIZE);
static_assert(GameShop::kStorageMessageSize == MAX_GIFT_MESSAGE_SIZE);

using namespace SEASON3B;
using namespace mu::ui::window;

namespace
{
Rml::String Narrow(const wchar_t* text)
{
    return StringUtils::WideToNarrow(text ? text : L"");
}

std::vector<Rml::String> Names(const type_listName& names)
{
    std::vector<Rml::String> result;
    for (const std::wstring& name : names)
        result.push_back(Narrow(CInGameShopSystem::ScriptText(name.c_str()).c_str()));
    return result;
}

// Shown while the host has no banner of its own: the game's own neutral picture. The script's banner advertises the
// shop of another service. RmlUi reads a leading '/' as the working directory.
constexpr const char* OwnBannerSource = "/Data/Interface/InGameShop/ingame_banner.jpg";

std::string ActiveSeasonKey()
{
    const auto realm = GameLogic::SeasonNine::RealmSessionCache::Instance().ActiveRealm();
    return std::string(GameLogic::SeasonNine::SeasonKeyForRealm(realm));
}

// Opens a page of the host's website; nothing when `path` isn't one of its own.
void OpenHostPage(std::string_view path)
{
    const auto endpoint = mu::ui::window::CInGameShop::ResolveHostWebsiteEndpoint();
    if (!endpoint.ok)
    {
        CreateOkMessageBoxWithTitle(I18N::Game::Error, I18N::Game::TheHostWebsiteIsNotAvailable);
        return;
    }
    const std::string url = GameShop::HostWebsite::PageUrl(endpoint.BaseUrl(), path, ActiveSeasonKey());
    if (!url.empty())
        leaf::OpenExplorer(StringUtils::NarrowToWide(url.c_str()));
}
} // namespace

GameLogic::SeasonNine::MetadataEndpoint CInGameShop::ResolveHostWebsiteEndpoint()
{
    return GameLogic::SeasonNine::ResolveMetadataEndpoint(
        GameLogic::SeasonNine::BuildMetadataEndpointSettings(szServerIpAddress, GameConfig::GetInstance()));
}

CInGameShop::CInGameShop()
{
    Init();
}

CInGameShop::~CInGameShop()
{
    Release();
}

void CInGameShop::Init()
{
    m_pNewUIMng = nullptr;
    m_iStorageTotalItemCnt = 0;
    m_iStorageCurrentPageItemCnt = 0;
    m_iStorageTotalPage = 0;
    m_iStorageCurrentPage = 0;
    m_iSelectedStorageItemIndex = 0;
    m_iStorageCurrentPageReceiveItemCnt = 0;
    m_bRequestCurrentPage = false;
}

void CInGameShop::Release()
{
    m_ItemTarget.Disable();
    m_RmlView.Release();

    m_HostBannerRequest.Cancel();
    m_HostBannerImage.Set({}, {});
    m_HostBrandRequest.Cancel();
    m_HostBrandImage.Set({}, {});

    if (m_pNewUIMng)
    {
        m_pNewUIMng->RemoveUIObj(this);
        m_pNewUIMng = NULL;
    }

    ClearAllStorageItem();
}

bool CInGameShop::Create(CManager* pNewUIMng)
{
    if (pNewUIMng == NULL)
        return false;

    m_pNewUIMng = pNewUIMng;
    m_pNewUIMng->AddUIObj(mu::ui::window::INTERFACE_INGAMESHOP, this);
    m_ItemTarget.SetFieldOfView(2.f);
    m_RmlView.Ensure();
    Show(false);

    return true;
}

void CInGameShop::BindRmlModel(Rml::DataModelConstructor& c, InGameShopRmlModel& model)
{
    c.Bind("text_px", &model.textPx);

    auto radio = c.RegisterStruct<RadioEntry>();
    radio.RegisterMember("name", &RadioEntry::name);
    radio.RegisterMember("selected", &RadioEntry::selected);
    radio.RegisterMember("last", &RadioEntry::last);
    c.RegisterArray<std::vector<RadioEntry>>();
    auto package = c.RegisterStruct<PackageEntry>();
    package.RegisterMember("name", &PackageEntry::name);
    package.RegisterMember("price", &PackageEntry::price);
    package.RegisterMember("sale_time", &PackageEntry::saleTime);
    package.RegisterMember("shown", &PackageEntry::shown);
    c.RegisterArray<std::vector<PackageEntry>>();
    auto wallet = c.RegisterStruct<WalletEntry>();
    wallet.RegisterMember("label", &WalletEntry::label);
    wallet.RegisterMember("value", &WalletEntry::value);
    c.RegisterArray<std::vector<WalletEntry>>();
    auto row = c.RegisterStruct<StorageRow>();
    row.RegisterMember("name", &StorageRow::name);
    row.RegisterMember("period", &StorageRow::period);
    row.RegisterMember("selected", &StorageRow::selected);
    c.RegisterArray<std::vector<StorageRow>>();

    c.Bind("character_name", &model.characterName);
    c.Bind("wallet", &model.wallet);
    c.Bind("zones", &model.zones);
    c.Bind("categories", &model.categories);
    c.Bind("packages", &model.packages);
    c.Bind("page", &model.page);
    c.Bind("total_pages", &model.totalPages);
    c.Bind("storage_tabs", &model.storageTabs);
    c.Bind("storage_rows", &model.storageRows);
    c.Bind("storage_page", &model.storagePage);
    c.Bind("storage_total_pages", &model.storageTotalPages);
    c.Bind("buy_label", &model.buyLabel);
    c.Bind("gift_hint", &model.giftHint);
    c.Bind("charge_hint", &model.chargeHint);
    c.Bind("refresh_hint", &model.refreshHint);
    c.Bind("close_hint", &model.closeHint);
    c.Bind("gift_mode", &model.giftMode);
    c.Bind("charge_shown", &model.chargeShown);
    c.Bind("refresh_locked", &model.refreshLocked);
    c.Bind("use_label", &model.useLabel);
    c.Bind("item_name_label", &model.itemNameLabel);
    c.Bind("duration_label", &model.durationLabel);
    c.Bind("banner_src", &model.bannerSrc);
    c.Bind("banner_rect", &model.bannerRect);
    c.Bind("banner_linked", &model.bannerLinked);
    c.Bind("host_brand_src", &model.hostBrandSrc);
    c.Bind("host_brand_name", &model.hostBrandName);
    c.Bind("host_brand_tagline", &model.hostBrandTagline);
    c.Bind("script_version", &model.scriptVersion);
    c.Bind("banner_version", &model.bannerVersion);

    const auto queue = [this](std::function<void()> action) { m_PendingActions.push_back(std::move(action)); };
    const auto indexed = [queue](void (CInGameShop::*method)(int), CInGameShop* self)
    {
        return [queue, method, self](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args)
        {
            if (args.size() == 1)
                queue([self, method, index = args[0].Get<int>(-1)] { (self->*method)(index); });
        };
    };
    c.BindEventCallback("igs_zone", indexed(&CInGameShop::SelectZone, this));
    c.BindEventCallback("igs_category", indexed(&CInGameShop::SelectCategory, this));
    c.BindEventCallback("igs_storage_tab", indexed(&CInGameShop::SelectStorageBox, this));
    c.BindEventCallback("igs_buy", indexed(&CInGameShop::BuyPackage, this));
    c.BindEventCallback("igs_page",
                        [queue](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args)
                        {
                            if (args.size() != 1)
                                return;
                            const bool next = args[0].Get<int>(0) > 0;
                            queue([next] { next ? g_InGameShopSystem->NextPage() : g_InGameShopSystem->PrePage(); });
                        });
    c.BindEventCallback("igs_storage_page",
                        [this, queue](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args)
                        {
                            if (args.size() != 1)
                                return;
                            const bool next = args[0].Get<int>(0) > 0;
                            queue([this, next] { next ? StorageNextPage() : StoragePrevPage(); });
                        });
    c.BindEventCallback("igs_gift",
                        [this, queue](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&)
                        {
                            queue([this] { ToggleGiftMode(); });
                        });
    c.BindEventCallback("igs_charge",
                        [this, queue](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&)
                        {
                            queue([this] { OpenTopUpPage(); });
                        });
    c.BindEventCallback("igs_refresh",
                        [this, queue](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&)
                        {
                            queue([this] { RefreshBalance(); });
                        });
    c.BindEventCallback("igs_use",
                        [this, queue](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { queue([this] { UseStorageItem(); }); });
    c.BindEventCallback("igs_close",
                        [this, queue](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { queue([this] { Close(); }); });
    c.BindEventCallback("igs_banner",
                        [this, queue](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&)
                        {
                            queue([this] { OpenBannerLink(); });
                        });
    c.BindEventCallback("igs_select_storage",
                        [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args)
                        {
                            if (args.size() == 1 && m_StorageItems.SelectRow(args[0].Get<int>(-1)))
                                m_StorageRowsDirty = true;
                        });
}

void CInGameShop::SyncRmlModel()
{
    m_ItemTarget.Sync(m_RmlView.Document() ? m_RmlView.Document()->GetElementById("igs_items") : nullptr, IsVisible());
    if (!m_RmlView.Document())
        return;
    UI::RmlBridge::SyncDocumentVisibility(m_RmlView.Document(), IsVisible());
    if (!IsVisible())
        return;
    auto& binder = m_RmlView.Binder();
    UI::RmlBridge::SyncNativeTextSize(binder);

    SyncField(binder, &InGameShopRmlModel::characterName, "character_name", Narrow(Hero->ID));

    // RenderTexts(): "My W Coin :" and the rest, each with its balance.
    std::vector<WalletEntry> wallet;
    const auto addBalance = [&wallet](const wchar_t* format, double amount, int decimals)
    {
        wchar_t label[MAX_TEXT_LENGTH] = {};
        wchar_t value[MAX_TEXT_LENGTH] = {};
        mu_swprintf(label, format, L"");
        ConvertGold(amount, value, decimals);
        wallet.push_back({Narrow(label), Narrow(value)});
    };
    addBalance(I18N::Game::MyWCoinS, g_InGameShopSystem->GetCashCreditCard(), 0);
    addBalance(I18N::Game::MyWCoinPS, g_InGameShopSystem->GetCashPrepaid(), 0);
    addBalance(I18N::Game::GoblinPointsS, g_InGameShopSystem->GetTotalMileage(), 1);
    SyncField(binder, &InGameShopRmlModel::wallet, "wallet", std::move(wallet));

    const auto radio = [](const std::vector<Rml::String>& names, int selected)
    {
        std::vector<RadioEntry> entries;
        for (size_t i = 0; i < names.size(); ++i)
            entries.push_back({names[i], static_cast<int>(i) == selected, i + 1 == names.size()});
        return entries;
    };
    std::vector<Rml::String> zoneNames;
    if (g_InGameShopSystem->GetSizeZones() > 0)
        zoneNames = Names(g_InGameShopSystem->GetZoneName());
    SyncField(binder, &InGameShopRmlModel::zones, "zones", radio(zoneNames, m_SelectedZone));
    std::vector<Rml::String> categoryNames;
    if (g_InGameShopSystem->GetSizeCategoriesAsSelectedZone() > 0)
        categoryNames = Names(g_InGameShopSystem->GetCategoryName());
    SyncField(binder, &InGameShopRmlModel::categories, "categories", radio(categoryNames, m_SelectedCategory));

    std::vector<PackageEntry> packages(INGAMESHOP_DISPLAY_ITEMLIST_SIZE);
    for (int i = 0; i < g_InGameShopSystem->GetSizePackageAsDisplayPackage() && i < INGAMESHOP_DISPLAY_ITEMLIST_SIZE; ++i)
    {
        CShopPackage* pPackage = g_InGameShopSystem->GetDisplayPackage(i);
        if (pPackage == nullptr)
            continue;
        const std::wstring priceText = g_InGameShopSystem->GetShownPrice(*pPackage).text;
        std::wstring saleTimeText;
        if (const auto secsLeft = g_InGameShopSystem->GetSaleSecondsLeft(pPackage->PackageProductSeq))
        {
            saleTimeText = GameShop::ServerShopPrices::FormatRemaining(*secsLeft, GameConfig::GetInstance().IsVietnamese());
        }
        packages[i] = {Narrow(CInGameShopSystem::ScriptText(pPackage->PackageProductName).c_str()),
                       Narrow(priceText.c_str()),
                       Narrow(saleTimeText.c_str()),
                       true};
    }
    SyncField(binder, &InGameShopRmlModel::packages, "packages", std::move(packages));
    SyncField(binder, &InGameShopRmlModel::page, "page", std::to_string(g_InGameShopSystem->GetSelectPage()));
    SyncField(binder, &InGameShopRmlModel::totalPages, "total_pages", std::to_string(g_InGameShopSystem->GetTotalPages()));

    SyncField(binder, &InGameShopRmlModel::storageTabs, "storage_tabs",
              radio({Narrow(I18N::Game::Storage), Narrow(I18N::Game::GiftInventory)}, m_StorageBox));
    SyncStorageRows();
    SyncField(binder, &InGameShopRmlModel::storagePage, "storage_page", std::to_string(m_iStorageCurrentPage));
    SyncField(binder, &InGameShopRmlModel::storageTotalPages, "storage_total_pages", std::to_string(m_iStorageTotalPage));

    SyncField(binder, &InGameShopRmlModel::buyLabel, "buy_label", Narrow(m_GiftMode.IsOn() ? I18N::Game::Gift : I18N::Game::Buy1124));
    SyncField(binder, &InGameShopRmlModel::giftHint, "gift_hint", Narrow(I18N::Game::SendGiftItems));
    SyncField(binder, &InGameShopRmlModel::chargeHint, "charge_hint", Narrow(I18N::Game::TopUpCoins));
    SyncField(binder, &InGameShopRmlModel::refreshHint, "refresh_hint", Narrow(I18N::Game::UpdateInformation));
    SyncField(binder, &InGameShopRmlModel::closeHint, "close_hint", Narrow(I18N::Game::Close388));
    SyncField(binder, &InGameShopRmlModel::giftMode, "gift_mode", m_GiftMode.IsOn());
    SyncField(binder, &InGameShopRmlModel::chargeShown, "charge_shown", GameLogic::SeasonNine::ClientState().PaymentsEnabled());
    SyncField(binder, &InGameShopRmlModel::refreshLocked, "refresh_locked", m_BalanceRefresh.IsLocked(GameShop::BalanceRefresh::Clock::now()));
    SyncField(binder, &InGameShopRmlModel::useLabel, "use_label", Narrow(I18N::Game::Use));
    SyncField(binder, &InGameShopRmlModel::itemNameLabel, "item_name_label", Narrow(I18N::Game::ItemName));
    SyncField(binder, &InGameShopRmlModel::durationLabel, "duration_label", Narrow(I18N::Game::Duration));
    const bool hostBanner = !m_HostBannerImage.Source().empty();
    SyncField(binder, &InGameShopRmlModel::bannerSrc, "banner_src", hostBanner ? m_HostBannerImage.Source() : Rml::String(OwnBannerSource));
    // The host's picture and the game's own one have this size.
    SyncField(binder, &InGameShopRmlModel::bannerRect, "banner_rect", Rml::String("0 0 152 62"));
    SyncField(binder, &InGameShopRmlModel::bannerLinked, "banner_linked", hostBanner && !m_HostBanner.Link().empty());
    SyncField(binder, &InGameShopRmlModel::hostBrandSrc, "host_brand_src", Rml::String(m_HostBrandImage.Source()));
    SyncField(binder, &InGameShopRmlModel::hostBrandName, "host_brand_name", Rml::String(m_HostBrand.ServerName()));
    SyncField(binder, &InGameShopRmlModel::hostBrandTagline, "host_brand_tagline",
              Rml::String(m_HostBrand.PickTagline(GameConfig::GetInstance().IsVietnamese())));

#ifdef _DEBUG // for developers: not in a player's client
    wchar_t text[MAX_TEXT_LENGTH] = {};
    CListVersionInfo version = g_InGameShopSystem->GetCurrentScriptVer();
    mu_swprintf(text, L"Script Ver. %d.%d.%d", version.Zone, version.year, version.yearId);
    SyncField(binder, &InGameShopRmlModel::scriptVersion, "script_version", Narrow(text));
    version = g_InGameShopSystem->GetCurrentBannerVer();
    mu_swprintf(text, L"Banner Ver. %d.%d.%d", version.Zone, version.year, version.yearId);
    SyncField(binder, &InGameShopRmlModel::bannerVersion, "banner_version", Narrow(text));
#endif // _DEBUG
}

void CInGameShop::SyncStorageRows()
{
    if (!m_StorageRowsDirty)
        return;
    m_StorageRowsDirty = false;

    std::vector<StorageRow> rows;
    rows.reserve(m_StorageItems.Items().size());
    const int selected = m_StorageItems.SelectedRow();
    int index = 0;
    for (const GameShop::StorageItem& item : m_StorageItems.Items())
    {
        StorageRow row;
        // RenderDataLine() appended the count to the name when there was more than one.
        wchar_t name[MAX_TEXT_LENGTH] = {};
        if (item.m_iNum > 1)
            mu_swprintf(name, L"%ls(%d)", item.m_szName, item.m_iNum);
        else
            wcsncpy_s(name, item.m_szName, _TRUNCATE);
        row.name = StringUtils::WideToNarrow(name);
        row.period = StringUtils::WideToNarrow(item.m_szPeriod);
        row.selected = (index == selected);
        rows.push_back(std::move(row));
        ++index;
    }
    SyncField(m_RmlView.Binder(), &InGameShopRmlModel::storageRows, "storage_rows", std::move(rows));
}

bool CInGameShop::Render()
{
    return true;
}

// Into #igs_items, in window pixels: each shown package's item in its card's .igs-package-item.
void CInGameShop::RenderItems()
{
    Rml::ElementDocument* document = m_RmlView.Document();
    if (document == nullptr)
        return;
    Rml::ElementList boxes;
    document->QuerySelectorAll(boxes, ".igs-package-item");
    const int count = std::min({g_InGameShopSystem->GetSizePackageAsDisplayPackage(),
                                static_cast<int>(INGAMESHOP_DISPLAY_ITEMLIST_SIZE), static_cast<int>(boxes.size())});
    for (int i = 0; i < count; i++)
    {
        Rml::Vector2f offset;
        Rml::Vector2f size;
        if (UI::RmlBridge::DrawnBox(*boxes[i], Rml::BoxArea::Border, offset, size))
            RenderItem3DInMiddle(offset.x, offset.y, size.x, size.y, g_InGameShopSystem->GetPackageItemCode(i));
    }
}

bool CInGameShop::SendsRequests() const
{
    return !UI::EventPreview::IsShowing(UI::EventPreview::Event::CashShop);
}

void CInGameShop::SelectZone(int index)
{
    if (index < 0 || index >= g_InGameShopSystem->GetSizeZones() || index == m_SelectedZone)
        return;
    g_InGameShopSystem->CancelEventPackageRequest();
    m_SelectedZone = index;
    g_InGameShopSystem->SelectZone(index);
    InitCategoryBtn();
    g_InGameShopSystem->SelectCategory(m_SelectedCategory);
}

void CInGameShop::SelectCategory(int index)
{
    if (index < 0 || index >= g_InGameShopSystem->GetSizeCategoriesAsSelectedZone() || index == m_SelectedCategory)
        return;
    g_InGameShopSystem->CancelEventPackageRequest();
    m_SelectedCategory = index;
    g_InGameShopSystem->SelectCategory(index);
}

void CInGameShop::SelectStorageBox(int index)
{
    if (index < 0 || index >= IGS_TOTAL_LISTBOX || index == m_StorageBox)
        return;
    m_StorageBox = index;
    m_iSelectedStorageItemIndex = 0;
    m_bRequestCurrentPage = true;
    if (SendsRequests())
        SocketClient->ToGameServer()->SendCashShopStorageListRequest(1, GetCurrentStorageCode());
}

void CInGameShop::BuyPackage(int index)
{
    const bool isVi = GameConfig::GetInstance().IsVietnamese();
    if (index < 0 || index >= g_InGameShopSystem->GetSizePackageAsDisplayPackage())
    {
        CreateOkMessageBoxWithTitle(I18N::Game::Error,
            isVi ? L"Không tìm thấy gói vật phẩm này." : L"This package is no longer available.");
        return;
    }
    CShopPackage* pPackage = g_InGameShopSystem->GetDisplayPackage(index);
    if (pPackage == nullptr)
    {
        CreateOkMessageBoxWithTitle(I18N::Game::Error,
            isVi ? L"Không tìm thấy thông tin gói vật phẩm." : L"Could not load this package.");
        return;
    }
    if (!g_InGameShopSystem->IsPackageForSale(*pPackage))
    {
        CreateOkMessageBoxWithTitle(I18N::Game::Error,
            isVi ? L"Gói vật phẩm này hiện chưa mở bán." : L"This package is not currently for sale.");
        return;
    }
    switch (m_GiftMode.Choose(pPackage->IsGiftable(), pPackage->PriceCount))
    {
    case GameShop::PackageAction::Buy:
    {
        CMsgBoxIGSBuyPackageItem* pMsgBox = NULL;
        CreateMessageBox(MSGBOX_LAYOUT_CLASS(CMsgBoxBuyPackageItemLayout), &pMsgBox);
        if (pMsgBox != nullptr)
            pMsgBox->Initialize(pPackage);
        break;
    }
    case GameShop::PackageAction::BuyOption:
        OpenPriceOptions(*pPackage, false);
        break;
    case GameShop::PackageAction::Gift:
        OpenGiftWindow(*pPackage);
        break;
    case GameShop::PackageAction::GiftOption:
        OpenPriceOptions(*pPackage, true);
        break;
    case GameShop::PackageAction::NotGiftable:
        CreateOkMessageBoxWithTitle(I18N::Game::Error, I18N::Game::ThisItemCannotBeSentAsAGift);
        break;
    case GameShop::PackageAction::None:
        CreateOkMessageBoxWithTitle(I18N::Game::Error,
            isVi ? L"Không thể mua gói vật phẩm này lúc này." : L"This package cannot be purchased right now.");
        break;
    }
}

void CInGameShop::OpenPriceOptions(CShopPackage& package, bool giftOnly)
{
    CMsgBoxIGSBuySelectItem* pMsgBox = NULL;
    CreateMessageBox(MSGBOX_LAYOUT_CLASS(CMsgBoxIGSBuySelectItemLayout), &pMsgBox);
    pMsgBox->Initialize(&package, giftOnly);
}

// A package with one price: the gift window opens without the box a purchase goes through.
void CInGameShop::OpenGiftWindow(CShopPackage& package)
{
    const CInGameShopSystem::ShownPrice price = g_InGameShopSystem->GetShownPrice(package);
    const std::wstring name = CInGameShopSystem::ScriptText(package.PackageProductName);
    const std::wstring period = g_InGameShopSystem->GetPackagePeriodText(package);

    CMsgBoxIGSSendGift* pMsgBox = NULL;
    CreateMessageBox(MSGBOX_LAYOUT_CLASS(CMsgBoxIGSSendGiftLayout), &pMsgBox);
    pMsgBox->Initialize(package.PackageProductSeq, package.ProductDisplaySeq, 0,
                        g_InGameShopSystem->ResolvePackageItemCode(package),
                        price.cashType, name.c_str(), price.text.c_str(), period.c_str());
}

void CInGameShop::OnPricesChanged()
{
    g_InGameShopSystem->PriceListChanged();
    g_MessageBox->CloseMessageBoxes(
        [](const CMessageBoxBase& box)
        {
            return dynamic_cast<const CMsgBoxIGSBuyPackageItem*>(&box) != nullptr ||
                   dynamic_cast<const CMsgBoxIGSBuySelectItem*>(&box) != nullptr ||
                   dynamic_cast<const CMsgBoxIGSSendGift*>(&box) != nullptr;
        });
}

void CInGameShop::UseStorageItem()
{
    if (m_StorageItems.Empty())
    {
        CreateOkMessageBoxWithTitle(I18N::Game::Error, I18N::Game::ThereIsNoUsableItem);
        return;
    }

    const GameShop::StorageItem* pSelectItem = m_StorageItems.Selected();
    if (pSelectItem == nullptr)
        return;

    if (m_StorageBox == IGS_SAFEKEEPING_LISTBOX)
    {
        ShowIGSStorageItemInfoDialog(pSelectItem->m_iStorageSeq, pSelectItem->m_iStorageItemSeq, pSelectItem->m_wItemCode, static_cast<char>(pSelectItem->m_szType),
            pSelectItem->m_szName, pSelectItem->m_szNum, pSelectItem->m_szPeriod);
    }
    else if (m_StorageBox == IGS_PRESENTBOX_LISTBOX)
    {
        ShowIGSGiftStorageItemInfoDialog(pSelectItem->m_iStorageSeq, pSelectItem->m_iStorageItemSeq, pSelectItem->m_wItemCode,
            pSelectItem->m_szType, pSelectItem->m_szSendUserName, pSelectItem->m_szMessage,
            pSelectItem->m_szName, pSelectItem->m_szNum, pSelectItem->m_szPeriod);
    }
}

void CInGameShop::Close()
{
    if (!g_pNewUISystem->IsVisible(mu::ui::window::INTERFACE_INGAMESHOP))
        return;
    if (SendsRequests())
        SocketClient->ToGameServer()->SendCashShopOpenState(1);
    g_pNewUISystem->Hide(mu::ui::window::INTERFACE_INGAMESHOP);
}

void CInGameShop::OpenTopUpPage()
{
    if (GameLogic::SeasonNine::ClientState().PaymentsEnabled())
        OpenHostPage(GameShop::HostWebsite::kTopUpPath);
}

void CInGameShop::ToggleGiftMode()
{
    if (m_GiftMode.Toggle())
        CreateOkMessageBoxWithTitle(I18N::Game::SendGiftItems, I18N::Game::ChooseThePackageYouWantToGive);
}

void CInGameShop::EndGiftMode()
{
    m_GiftMode.End();
}

void CInGameShop::RefreshBalance()
{
    const auto now = GameShop::BalanceRefresh::Clock::now();
    if (!m_BalanceRefresh.Press(now) || !SendsRequests())
        return;

    m_BalanceRefresh.ExpectAnswer(now);
    SocketClient->ToGameServer()->SendCashShopPointInfoRequest();
}

void CInGameShop::OnPointInfoReceived()
{
    if (m_BalanceRefresh.TakeAnswer(GameShop::BalanceRefresh::Clock::now()))
        CreateOkMessageBoxWithTitle(I18N::Game::UpdateInformation, I18N::Game::BalanceUpdated);
}

void CInGameShop::OpenBannerLink()
{
    if (!m_HostBannerImage.Source().empty() && !m_HostBanner.Link().empty())
        OpenHostPage(m_HostBanner.Link());
}

void CInGameShop::RequestHostBanner()
{
    const auto endpoint = ResolveHostWebsiteEndpoint();
    const std::string server = endpoint.ok ? endpoint.BaseUrl() : std::string{};
    if (m_HostBanner.SetServer(server))
        ShowHostBanner();
    if (server.empty())
        return;

    m_HostBannerRequest.Start(server, m_HostBanner.Version(),
                              [&endpoint](std::shared_ptr<const std::atomic<bool>> cancelled)
                              { return GameLogic::SeasonNine::MakeCancelableMetadataFetcher(endpoint, std::move(cancelled)); });
    RequestHostBrand();
}

void CInGameShop::RequestHostBrand()
{
    const auto endpoint = ResolveHostWebsiteEndpoint();
    const std::string server = endpoint.ok ? endpoint.BaseUrl() : std::string{};
    if (m_HostBrand.SetServer(server))
        ShowHostBrand();
    if (server.empty())
        return;

    m_HostBrandRequest.Start(server, m_HostBrand.LogoUrl(), m_HostBrand.LogoSha256(),
                             [endpoint](std::shared_ptr<const std::atomic<bool>> cancelled)
                             { return GameLogic::SeasonNine::MakeCancelableMetadataFetcher(endpoint, std::move(cancelled)); });
}

void CInGameShop::PollHostBrand()
{
    auto answer = m_HostBrandRequest.Poll();
    if (answer && m_HostBrand.Apply(std::move(*answer)))
        ShowHostBrand();
}

void CInGameShop::ShowHostBrand()
{
    m_HostBrandImage.Set(m_HostBrand.LogoBytes(), m_HostBrand.LogoExt());
}

void CInGameShop::PollHostBanner()
{
    auto answer = m_HostBannerRequest.Poll();
    if (answer && m_HostBanner.Apply(std::move(*answer)))
        ShowHostBanner();
}

void CInGameShop::ShowHostBanner()
{
    m_HostBannerImage.Set(m_HostBanner.Jpeg(), "jpg");
}

bool CInGameShop::Update()
{
    // The document's clicks, in the order they came, where the native buttons ran.
    std::vector<std::function<void()>> actions;
    actions.swap(m_PendingActions);
    if (IsVisible())
    {
        for (const auto& action : actions)
            action();
        // The host turned the shop off while it was open.
        if (SendsRequests() && !GameLogic::SeasonNine::ClientState().CashShopEnabled())
            Close();
    }

    PollHostBanner();
    PollHostBrand();
    SyncRmlModel();
    return true;
}

bool CInGameShop::UpdateMouseEvent()
{
    if (IsVisible() == false)
        return true;

    // Nothing under the shop takes the pointer: its drawn panel holds it.
    Rml::ElementDocument* document = m_RmlView.Document();
    if (UI::RmlBridge::IsPointerWithin(document != nullptr ? document->GetElementById("panel") : nullptr))
    {
        if (mu::ui::window::IsPress(VK_RBUTTON))
        {
            MouseRButton = false;
            MouseRButtonPop = false;
            MouseRButtonPush = false;
        }
        return false;
    }

    return true;
}

bool CInGameShop::UpdateKeyEvent()
{
    if (g_pNewUISystem->IsVisible(mu::ui::window::INTERFACE_INGAMESHOP) == true)
    {
        if (mu::ui::window::IsPress(VK_ESCAPE) == true)
        {
            Close();
            return false;
        }
    }
    return true;
}

bool CInGameShop::IsInGameShopOpen()
{
    g_ConsoleDebug->Write(MCD_NORMAL, L"InGameShopStatue.Txt CallStack - CInGameShop::IsInGameShopOpen()");
    if (!GameLogic::SeasonNine::ClientState().CashShopEnabled())
        return false;

    if (Hero->Movement)
        return false;

    if (!(Hero->SafeZone) && !(WD_0LORENCIA == gMapManager.WorldActive || WD_3NORIA == gMapManager.WorldActive || WD_2DEVIAS == gMapManager.WorldActive || WD_51HOME_6TH_CHAR == gMapManager.WorldActive))
    {
        CreateOkMessageBoxWithTitle(I18N::Game::Error, I18N::Game::YouCanOnlyOpenTheItemShopInATownOrSafeZone);
        g_ConsoleDebug->Write(MCD_NORMAL, L"InGameShopStatue.Txt Return - false <%ls>", I18N::Game::YouCanOnlyOpenTheItemShopInATownOrSafeZone);
        return false;
    }

    if (g_InGameShopSystem->IsShopOpen() == false)
    {
        CreateOkMessageBoxWithTitle(I18N::Game::Error, I18N::Game::CannotOpenTheItemShopPleaseReconnectToTheGame);
        g_ConsoleDebug->Write(MCD_NORMAL, L"InGameShopStatue.Txt Return - false <%ls>", I18N::Game::CannotOpenTheItemShopPleaseReconnectToTheGame);
        return false;
    }
    g_ConsoleDebug->Write(MCD_NORMAL, L"InGameShopStatue.Txt Return - true");
    return true;
}

bool CInGameShop::IsInGameShop()
{
    if (g_pNewUISystem->IsVisible(mu::ui::window::INTERFACE_INGAMESHOP))
        return true;
    else
        return false;
}

void CInGameShop::OpeningProcess()
{
    g_ConsoleDebug->Write(MCD_NORMAL, L"InGameShopStatue.Txt CallStack - CInGameShop::OpeningProcess()");
    PlayBuffer(SOUND_CLICK01);
    g_InGameShopSystem->Initalize();
    g_InGameShopSystem->SelectZone(0);
    InitZoneBtn();
    g_InGameShopSystem->SelectCategory(0);
    InitCategoryBtn();
    g_InGameShopSystem->SetRequestEventPackge();
    if (SendsRequests())
    {
        // The host may have changed them since the character entered.
        GameLogic::SeasonNine::ClientState().RequestFeatures();
        RequestHostBanner();
    }
}

void CInGameShop::ClosingProcess()
{
    PlayBuffer(SOUND_CLICK01);
    ResetForLogout();
}

void CInGameShop::ResetForLogout()
{
    m_StorageBox = IGS_SAFEKEEPING_LISTBOX;
    m_PendingActions.clear();
    m_GiftMode.End();
    m_BalanceRefresh.Forget();
    m_HostBannerRequest.Cancel();
    ClearAllStorageItem();
}

// The zone tabs and the category column follow the shop system's lists (SyncRmlModel()); these
// reset the selection to the first, as the native radio groups did when rebuilt.
void CInGameShop::InitZoneBtn()
{
    m_SelectedZone = 0;
}

void CInGameShop::InitCategoryBtn()
{
    m_SelectedCategory = 0;
}

void CInGameShop::AddStorageItem(int iStorageSeq, int iStorageItemSeq, int iStorageGroupCode, int iProductSeq, int iPriceSeq, int iCashPoint, wchar_t chItemType, wchar_t* pszUserName /* = NULL */, wchar_t* pszMessage /* = NULL */)
{
    int iValue = -1;
    wchar_t szText[MAX_TEXT_LENGTH] = { '\0', };
    GameShop::StorageItem Item;

    Item.m_iStorageSeq = iStorageSeq;
    Item.m_iStorageItemSeq = iStorageItemSeq;
    Item.m_iStorageGroupCode = iStorageGroupCode;
    Item.m_iProductSeq = iProductSeq;
    Item.m_iPriceSeq = iPriceSeq;
    Item.m_iCashPoint = iCashPoint;
    Item.m_iNum = 1;
    Item.m_szType = chItemType;
    Item.m_wItemCode = -1;

    if (pszUserName == NULL)
    {
        Item.m_szSendUserName[0] = '\0';
    }
    else
    {
        wcscpy(Item.m_szSendUserName, pszUserName);
    }

    if (pszMessage == NULL)
    {
        Item.m_szMessage[0] = '\0';
    }
    else
    {
        wcscpy(Item.m_szMessage, pszMessage);
    }

    if (chItemType == 'C' || chItemType == 'c')
    {
        wchar_t szValue[MAX_TEXT_LENGTH] = { '\0', };
        ConvertGold(iCashPoint, szValue);
        // Name
        mu_swprintf(Item.m_szName, I18N::Game::WCoinSCoins, szValue);

        // Num
        mu_swprintf(Item.m_szNum, I18N::Game::SWCoin, szValue);
        Item.m_iNum = iCashPoint;

        // Period
        mu_swprintf(Item.m_szPeriod, L"-");
    }
    else if (chItemType == 'P' || chItemType == 'p')
    {
        if (iPriceSeq > 0)
        {
            // Name
            if (g_InGameShopSystem->GetProductInfoFromPriceSeq(iProductSeq, iPriceSeq, CInGameShopSystem::IGS_PRODUCT_ATT_TYPE_ITEMNAME, iValue, Item.m_szName) == false)
            {
                mu_swprintf(Item.m_szName, L"aaa");
            }

            g_InGameShopSystem->GetProductInfoFromPriceSeq(iProductSeq, iPriceSeq, CInGameShopSystem::IGS_PRODUCT_ATT_TYPE_NUM, iValue, szText);
            if (iValue > 0)
            {
                mu_swprintf(Item.m_szNum, L"%d %ls", iValue, szText);
                Item.m_iNum = iValue;
            }
            else
            {
                mu_swprintf(Item.m_szNum, L"-");
            }

            // Period
            g_InGameShopSystem->GetProductInfoFromPriceSeq(iProductSeq, iPriceSeq, CInGameShopSystem::IGS_PRODUCT_ATT_TYPE_USE_LIMIT_PERIOD, iValue, szText);
            if (iValue > 0)
            {
                mu_swprintf(Item.m_szPeriod, L"%d %ls", iValue, szText);
            }
            else
            {
                mu_swprintf(Item.m_szPeriod, L"-");
            }

            g_InGameShopSystem->GetProductInfoFromPriceSeq(iProductSeq, iPriceSeq, CInGameShopSystem::IGS_PRODUCT_ATT_TYPE_ITEMCODE, iValue, szText);
            Item.m_wItemCode = iValue;
        }
        else
        {
            if (g_InGameShopSystem->GetProductInfoFromProductSeq(iProductSeq, CInGameShopSystem::IGS_PRODUCT_ATT_TYPE_ITEMNAME, iValue, Item.m_szName) == false)
                return;

            // Num
            g_InGameShopSystem->GetProductInfoFromProductSeq(iProductSeq, CInGameShopSystem::IGS_PRODUCT_ATT_TYPE_NUM, iValue, szText);
            if (iValue > 0)
            {
                mu_swprintf(Item.m_szNum, L"%d %ls", iValue, szText);
                Item.m_iNum = iValue;
            }
            else
            {
                mu_swprintf(Item.m_szNum, L"-");
            }

            // Period
            g_InGameShopSystem->GetProductInfoFromProductSeq(iProductSeq, CInGameShopSystem::IGS_PRODUCT_ATT_TYPE_USE_LIMIT_PERIOD, iValue, szText);
            if (iValue > 0)
            {
                mu_swprintf(Item.m_szPeriod, L"%d %ls", iValue, szText);
            }
            else
            {
                mu_swprintf(Item.m_szPeriod, L"-");
            }

            g_InGameShopSystem->GetProductInfoFromProductSeq(iProductSeq, CInGameShopSystem::IGS_PRODUCT_ATT_TYPE_ITEMCODE, iValue, szText);
            Item.m_wItemCode = iValue;
        }
    }
    else
    {
        return;
    }

    m_iStorageCurrentPageReceiveItemCnt++;

    m_StorageItems.Add(Item);
    m_StorageRowsDirty = true;
    // The native list box selected each row as it arrived; the pair of SLSetSelectLine calls
    // below then settled on the remembered one once the page was complete.
    m_StorageItems.SelectLast();
    m_StorageRowsDirty = true;

    if (m_iStorageCurrentPageReceiveItemCnt >= m_iStorageCurrentPageItemCnt)
    {
        if (m_iSelectedStorageItemIndex > m_iStorageCurrentPageItemCnt)
        {
            m_StorageItems.SelectRow(m_iStorageCurrentPageItemCnt - 1);
            m_StorageRowsDirty = true;
        }
        else
        {
            m_StorageItems.SelectRow(m_iSelectedStorageItemIndex - 1);
            m_StorageRowsDirty = true;
        }
    }
}

void CInGameShop::ClearAllStorageItem()
{
    m_iStorageTotalItemCnt = 0;
    m_iStorageCurrentPageItemCnt = 0;
    m_iStorageTotalPage = 0;
    m_iStorageCurrentPage = 0;
    m_iStorageCurrentPageReceiveItemCnt = 0;
    m_StorageItems.Clear();
    m_StorageRowsDirty = true;
}

void CInGameShop::InitStorage(int iTotalItemCnt, int iCurrentPageItemCnt, int iTotalPage, int iCurrentPage)
{
    ClearAllStorageItem();

    m_iStorageTotalItemCnt = iTotalItemCnt;
    m_iStorageCurrentPageItemCnt = iCurrentPageItemCnt;
    m_iStorageTotalPage = iTotalPage;

    if (m_iStorageTotalPage > 0)
    {
        m_iStorageCurrentPage = iCurrentPage;
    }
    else
    {
        m_iStorageCurrentPage = 0;
    }

    if (m_iSelectedStorageItemIndex == 0 || m_bRequestCurrentPage == false)
    {
        m_iSelectedStorageItemIndex = iCurrentPageItemCnt;
    }

    m_bRequestCurrentPage = false;
}

char CInGameShop::GetCurrentStorageCode()
{
    char szCode;
    switch (m_StorageBox)
    {
    case IGS_SAFEKEEPING_LISTBOX:
        szCode = 'S';
        break;
    case IGS_PRESENTBOX_LISTBOX:
        szCode = 'G';
        break;
    default:
        szCode = 'Z';
        break;
    }
    return szCode;
}

void CInGameShop::StoragePrevPage()
{
    if (m_iStorageCurrentPage > 1)
    {
        char szCode = GetCurrentStorageCode();
        m_iSelectedStorageItemIndex = 0;
        m_bRequestCurrentPage = true;
        SocketClient->ToGameServer()->SendCashShopStorageListRequest(m_iStorageCurrentPage - 1, szCode);
    }
}

void CInGameShop::StorageNextPage()
{
    if (m_iStorageCurrentPage < m_iStorageTotalPage)
    {
        char szCode = GetCurrentStorageCode();
        m_iSelectedStorageItemIndex = 0;
        m_bRequestCurrentPage = true;
        SocketClient->ToGameServer()->SendCashShopStorageListRequest(m_iStorageCurrentPage + 1, szCode);
    }
}

void CInGameShop::UpdateStorageItemList()
{
    char szCode = GetCurrentStorageCode();
    // SLGetSelectLineNum() was 1-based, and the arithmetic below still reads that way.
    const int iSelectLineIndex = m_StorageItems.SelectedRow() + 1;
    m_bRequestCurrentPage = true;

    if ((m_iStorageCurrentPageItemCnt == 1) && (m_iStorageTotalPage > 1))
    {
        m_iSelectedStorageItemIndex = 1;
        SocketClient->ToGameServer()->SendCashShopStorageListRequest(m_iStorageCurrentPage - 1, szCode);
    }
    else if (iSelectLineIndex == 1)
    {
        m_iSelectedStorageItemIndex = iSelectLineIndex;
        SocketClient->ToGameServer()->SendCashShopStorageListRequest(m_iStorageCurrentPage, szCode);
    }
    else if (m_iStorageCurrentPageItemCnt < IGS_STORAGE_TOTAL_ITEM_PER_PAGE)
    {
        m_iSelectedStorageItemIndex = (iSelectLineIndex - 1);
        SocketClient->ToGameServer()->SendCashShopStorageListRequest(m_iStorageCurrentPage, szCode);
    }
    else
    {
        m_iSelectedStorageItemIndex = iSelectLineIndex;
        SocketClient->ToGameServer()->SendCashShopStorageListRequest(m_iStorageCurrentPage, szCode);
    }
}

#endif //PBG_ADD_INGAMESHOP_UI_ITEMSHOP

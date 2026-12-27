#pragma once

#include "UI/Hnmo/HnmoMoneyAnswer.h"
#include "UI/Hnmo/HnmoVietQr.h"
#include "UI/RmlBridge/RmlMemoryImage.h"
#include "UI/RmlBridge/RmlThemedView.h"
#include "json.hpp"

#include <cstddef>
#include <cstdint>
#include <functional>
#include <string>
#include <utility>
#include <vector>

namespace mu::ui::hnmo
{
struct GiftCodeLineItem
{
    Rml::String line;
    bool operator==(const GiftCodeLineItem&) const = default;
};

struct GiftCodesRmlModel
{
    bool hasOwed = false;
    bool hasRecent = false;
    bool resultOk = false;
    Rml::String title;
    Rml::String introText;
    Rml::String codeInput;
    Rml::String codePlaceholder;
    Rml::String enterLabel;
    Rml::String resultText;
    Rml::String owedHead;
    Rml::String takeLabel;
    Rml::String recentHead;
    Rml::String hintText;
    Rml::String closeLabel;
    std::vector<GiftCodeLineItem> owed;
    std::vector<GiftCodeLineItem> recent;
};

class CHnmoGiftCodesWindow
{
public:
    static CHnmoGiftCodesWindow& Instance();
    void Open();
    void Close();
    bool HandlePacket(const std::uint8_t* data, std::size_t size);
    bool IsOpen() const { return m_Open; }
    const GiftCodesRmlModel& ModelForTesting() const { return m_View.GetModel(); }

private:
    CHnmoGiftCodesWindow() = default;
    void BindModel(Rml::DataModelConstructor& c, GiftCodesRmlModel& model);
    void RefreshLabels();

    bool m_Open = false;
    UI::RmlBridge::ThemedView<GiftCodesRmlModel> m_View{
        "hnmo_gift_codes",
        [this](Rml::DataModelConstructor& c, GiftCodesRmlModel& m) { BindModel(c, m); },
        {{"Data/Interface/RmlUi/hnmo_gift_codes.rml"}}};
};

// A command to the jewel bank as the server reads it (HnmoJewelBankCommandHandlerPlugIn).
struct JewelBankCommand
{
    enum Action : std::uint8_t
    {
        Request = 1,
        DepositSlot = 2,
        DepositAll = 3,
        Withdraw = 4,
        ClearMaster = 5,
    };
    std::uint8_t action = Request;
    std::uint8_t slot = 0;
    std::uint32_t amount = 0;
    std::string key;
    bool operator==(const JewelBankCommand&) const = default;
};

struct JewelBankRowItem
{
    Rml::String key;
    Rml::String boundKey;
    Rml::String name;
    Rml::String balance;
    Rml::String boundBalance;
    Rml::String depositLabel;
    int bagSlot = -1; // the jewel in the bag which the next deposit takes; -1: none
    bool canWithdraw = false;
    bool canWithdrawBound = false;
    bool operator==(const JewelBankRowItem&) const = default;
};

struct JewelBankRmlModel
{
    bool loading = true;
    bool ready = false; // the answer was read completely and no command waits for one
    bool isOff = false;
    bool hasRows = false;
    bool canDepositAll = false;
    bool offersMaster = false;
    bool canClearMaster = false;
    Rml::String title;
    Rml::String loadingLabel;
    Rml::String offLabel;
    Rml::String feeText;
    Rml::String amountLabel;
    Rml::String amountInput = "1";
    Rml::String depositAllLabel;
    Rml::String withdrawLabel;
    Rml::String withdrawBoundLabel;
    Rml::String masterHead;
    Rml::String masterText;
    Rml::String clearMasterLabel;
    Rml::String refreshLabel;
    Rml::String closeLabel;
    Rml::String statusText;
    std::vector<JewelBankRowItem> rows;
};

class CHnmoJewelBankWindow
{
public:
    using CommandSender = std::function<void(const JewelBankCommand&)>;
    static constexpr int kMostAtOnce = 50;

    static CHnmoJewelBankWindow& Instance();
    void Open();
    void Close();
    bool IsOpen() const { return m_Open; }
    bool HandlePacket(const std::uint8_t* data, std::size_t size);

    void Refresh();
    void Deposit(const std::string& key);
    void DepositAll();
    void Withdraw(const std::string& key, bool bound);
    void ClearMaster();

    void SetCommandSenderForTesting(CommandSender sender) { m_CommandSenderForTesting = std::move(sender); }
    void TypeAmountForTesting(const Rml::String& text) { m_View.Binder().GetModel().amountInput = text; }
    const JewelBankRmlModel& ModelForTesting() const { return m_View.GetModel(); }

private:
    CHnmoJewelBankWindow() = default;
    void BindModel(Rml::DataModelConstructor& c, JewelBankRmlModel& model);
    void RefreshLabels();
    void Send(const JewelBankCommand& command);
    const JewelBankRowItem* FindRow(const std::string& key) const;

    bool m_Open = false;
    CommandSender m_CommandSenderForTesting;
    UI::RmlBridge::ThemedView<JewelBankRmlModel> m_View{
        "jewel_bank_window",
        [this](Rml::DataModelConstructor& c, JewelBankRmlModel& m) { BindModel(c, m); },
        {{"Data/Interface/RmlUi/jewel_bank_window.rml"}}};
};

// A command to the market as the server reads it (HnmoMarketCommandHandlerPlugIn).
struct MarketCommand
{
    HnmoMarketActionType action = HnmoMarketActionType::Request;
    std::uint8_t slot = 0;
    std::uint8_t currency = 0;
    std::uint32_t price = 0;
    std::string listingId;
    bool operator==(const MarketCommand&) const = default;
};

struct MarketRowItem
{
    Rml::String id;
    Rml::String name;
    Rml::String price;
    Rml::String details;
    Rml::String button;
    bool enabled = false;
    bool operator==(const MarketRowItem&) const = default;
};

struct MarketBagRowItem
{
    int slot = -1;
    Rml::String name;
    bool selected = false;
    bool operator==(const MarketBagRowItem&) const = default;
};

struct MarketRmlModel
{
    bool loading = true;
    bool ready = false;
    bool isOff = false;
    bool isBrowse = true;
    bool isSell = false;
    bool isMine = false;
    bool isEmpty = true;
    bool hasAccessBar = false;
    bool offersSelling = false;
    bool offersBuying = false;
    bool hasClaim = false;
    bool confirming = false;
    bool canList = false;
    Rml::String title;
    Rml::String loadingLabel;
    Rml::String offLabel;
    Rml::String statusText;
    Rml::String browseTab;
    Rml::String sellTab;
    Rml::String mineTab;
    Rml::String emptyLabel;
    Rml::String searchLabel;
    Rml::String searchInput;
    Rml::String currencyLabel;
    Rml::String accessText;
    Rml::String paySellingLabel;
    Rml::String payBuyingLabel;
    Rml::String claimText;
    Rml::String claimLabel;
    Rml::String confirmText;
    Rml::String confirmLabel;
    Rml::String backLabel;
    Rml::String priceLabel;
    Rml::String priceInput;
    Rml::String sellCurrencyLabel;
    Rml::String previewText;
    Rml::String listLabel;
    Rml::String refreshLabel;
    Rml::String closeLabel;
    std::vector<MarketRowItem> rows;
    std::vector<MarketBagRowItem> bag;
};

class CHnmoMarketWindow
{
public:
    using CommandSender = std::function<void(const MarketCommand&)>;
    static constexpr std::int64_t kHighestPrice = 2000000000;
    enum class Tab
    {
        Browse,
        Sell,
        Mine,
    };

    static CHnmoMarketWindow& Instance();
    void Open();
    void Close();
    void ResetSession();
    bool IsOpen() const { return m_Open; }
    bool HandlePacket(const std::uint8_t* data, std::size_t size);

    void Refresh();
    void ShowTab(Tab tab);
    void NextFilter();
    // Buys only after Confirm; an own listing is taken back at once.
    void Press(const std::string& listingId);
    void Confirm();
    void Back();
    void Claim();
    void PayAccess(bool selling);
    void ChooseItem(int slot);
    void NextSellCurrency();
    void List();
    // The text as it is now in the field: the model gets it only after this event.
    void TextChanged(const Rml::String& field, const Rml::String& text);

    void SetCommandSenderForTesting(CommandSender sender) { m_CommandSenderForTesting = std::move(sender); }
    void TypeForTesting(const Rml::String& search, const Rml::String& price)
    {
        TextChanged("search", search);
        TextChanged("price", price);
    }
    const MarketRmlModel& ModelForTesting() const { return m_View.GetModel(); }

private:
    struct Listing
    {
        std::string id;
        std::string name;
        std::string seller;
        int currency = 0;
        std::int64_t price = 0;
        std::int64_t expiresAt = 0;
        bool mine = false;
    };
    struct BagItem
    {
        int slot = -1;
        std::string name;
    };

    CHnmoMarketWindow() = default;
    void BindModel(Rml::DataModelConstructor& c, MarketRmlModel& model);
    void RefreshLabels();
    void ShowRows();
    void Send(const MarketCommand& command);
    const Listing* FindListing(const std::string& id) const;
    bool IsReady() const { return m_View.GetModel().ready; }

    bool m_Open = false;
    bool m_CanBuy = false;
    bool m_CanSell = false;
    Tab m_Tab = Tab::Browse;
    int m_Filter = -1; // the currency shown; -1: all
    int m_SellCurrency = 0;
    int m_ChosenSlot = -1;
    double m_FeePercent = 0.0;
    std::int64_t m_ListingFee = 0;
    std::string m_BuyingId;
    std::vector<int> m_Currencies; // those the host allows
    std::vector<Listing> m_Listings;
    std::vector<BagItem> m_Bag;
    CommandSender m_CommandSenderForTesting;
    UI::RmlBridge::ThemedView<MarketRmlModel> m_View{
        "market_window",
        [this](Rml::DataModelConstructor& c, MarketRmlModel& m) { BindModel(c, m); },
        {{"Data/Interface/RmlUi/market_window.rml"}}};
};

// A command to the escrow as the server reads it (EscrowContractsPlugIn): the payload is a JSON object.
enum class EscrowAction : std::uint8_t
{
    Request = 0,
    Create = 1,
    Accept = 2,
    Cancel = 3,
    Claim = 4,
    CreateDirectVnd = 5,
    ReserveDirectVnd = 6,
    ExtendDirectVnd = 7,
    BuyerMarkPaid = 8,
    SellerConfirmPaid = 9,
    OpenDispute = 10,
    CreateHostVnd = 11,
    ReserveHostVnd = 12,
    RegisterTradeCreditBank = 13,
    ConvertTradeCreditToCoins = 14,
    RequestTradeCreditCashOut = 15,
};

struct EscrowCommand
{
    EscrowAction action = EscrowAction::Request;
    std::string payload;
    bool operator==(const EscrowCommand&) const = default;
};

struct EscrowRowItem
{
    Rml::String id;
    Rml::String goods;
    Rml::String price;
    Rml::String details;
    Rml::String button;
    bool hasButton = false;
    bool enabled = false;
    Rml::String extraButton;
    bool hasExtra = false;
    bool extraEnabled = false;
    Rml::String disputeButton;
    bool hasDispute = false;
    bool disputeEnabled = false;
    bool operator==(const EscrowRowItem&) const = default;
};

struct EscrowBagRowItem
{
    int slot = -1;
    Rml::String name;
    bool selected = false;
    bool operator==(const EscrowBagRowItem&) const = default;
};

struct EscrowRmlModel
{
    bool loading = true;
    bool ready = false;
    bool isOff = false;
    bool isOpenTab = true;
    bool isCreate = false;
    bool isHistory = false;
    bool isEmpty = true;
    bool needsPin = false;
    bool hasClaim = false;
    bool hasWebNote = false;
    bool confirming = false;
    bool canCreate = false;
    bool hasQr = false;
    bool hasMultiQr = false;
    bool hasNoteRow = false;
    bool showModeButton = false;
    bool isInGameMode = true;
    bool isVndMode = false;
    bool isDirectVndMode = false;
    bool hasTradeCredit = false;
    bool tcBankLocked = false;
    Rml::String title;
    Rml::String loadingLabel;
    Rml::String offLabel;
    Rml::String statusText;
    Rml::String openTab;
    Rml::String createTab;
    Rml::String historyTab;
    Rml::String emptyLabel;
    Rml::String webNote;
    Rml::String searchLabel;
    Rml::String searchInput;
    Rml::String pinLabel;
    Rml::String pinInput;
    Rml::String claimText;
    Rml::String claimLabel;
    Rml::String confirmText;
    Rml::String confirmLabel;
    Rml::String backLabel;
    Rml::String qrSrc;
    Rml::String qrTitleText;
    Rml::String qrDetailsText;
    Rml::String qrNextLabel;
    Rml::String noteLabel;
    Rml::String noteInput;
    Rml::String modeLabel;
    Rml::String modeButton;
    Rml::String bankLabel;
    Rml::String bankButton;
    Rml::String binLabel;
    Rml::String binInput = "970436";
    Rml::String bankAcctLabel;
    Rml::String bankAcctInput;
    Rml::String bankHolderLabel;
    Rml::String bankHolderInput;
    Rml::String bondLabel;
    Rml::String bondInput;
    Rml::String webhookLabel;
    Rml::String webhookInput;
    Rml::String zenLabel;
    Rml::String zenInput;
    Rml::String jewelLabel;
    Rml::String jewelButton;
    Rml::String jewelInput;
    Rml::String buyerLabel;
    Rml::String buyerInput;
    Rml::String priceLabel;
    Rml::String priceInput;
    Rml::String currencyButton;
    Rml::String hoursLabel;
    Rml::String hoursInput = "24";
    Rml::String previewText;
    Rml::String createLabel;
    Rml::String refreshLabel;
    Rml::String closeLabel;
    Rml::String tcSummaryText;
    Rml::String tcLockedText;
    Rml::String tcUnitsLabel;
    Rml::String tcUnitsInput = "10";
    Rml::String tcSaveBankLabel;
    Rml::String tcConvertLabel;
    Rml::String tcCashOutLabel;
    std::vector<EscrowRowItem> rows;
    std::vector<EscrowBagRowItem> bag;
};

// Contracts paid inside the game, in real VND (Direct P2P / Host VietQR), and the Trade Credit wallet.
class CHnmoEscrowWindow
{
public:
    using CommandSender = std::function<void(const EscrowCommand&)>;
    static constexpr std::size_t kMostItems = 5; // the server takes no more into one contract
    // The packet's length is one byte: 255 less the header, the action and the text's end.
    static constexpr std::size_t kLongestPayload = 249;
    enum class Tab
    {
        Open,
        Create,
        History,
    };
    enum class CreateMode
    {
        InGame,
        DirectVnd,
        HostVnd,
    };
    struct Typed
    {
        Rml::String search, pin, zen, jewels, buyer, price, hours = "24";
        Rml::String note, bin = "970436", bankAcct, bankHolder, bond, webhook, tcUnits = "10";
    };

    static CHnmoEscrowWindow& Instance();
    void Open();
    void Close();
    void ResetSession();
    bool IsOpen() const { return m_Open; }
    bool HandlePacket(const std::uint8_t* data, std::size_t size);

    void Refresh();
    void ShowTab(Tab tab);
    // Primary action button on an open or lapsed contract row.
    void Press(const std::string& contractId);
    // Secondary action button (e.g. Extend Once on a reserved Direct VND contract).
    void PressExtra(const std::string& contractId);
    // Opens confirmation to raise a dispute on an active VND contract or lapsed reservation.
    void Dispute(const std::string& contractId);
    // Asks before the goods are locked.
    void Create();
    void Confirm();
    void Back();
    void Claim();
    void ChooseItem(int slot);
    void NextJewel();
    void NextCurrency();
    void NextMode();
    void NextBank();
    void NextQr();
    void RegisterTradeCreditBank();
    void ConvertTradeCredit();
    void RequestTradeCreditCashOut();
    // The text as it is now in the field: the model gets it only after this event.
    void TextChanged(const Rml::String& field, const Rml::String& text);

    void SetCommandSenderForTesting(CommandSender sender) { m_CommandSenderForTesting = std::move(sender); }
    void TypeForTesting(const Typed& typed);
    const EscrowRmlModel& ModelForTesting() const { return m_View.GetModel(); }

private:
    enum class ConfirmKind
    {
        None,
        AcceptInGame,
        CreateContract,
        ReserveDirectVnd,
        ReserveHostVnd,
        SellerConfirmPaid,
        OpenDispute,
        CashOutTradeCredit,
    };
    struct Contract
    {
        std::string id;
        std::string mode;
        int statusCode = 0;
        std::string goods;
        std::string seller;
        std::string buyer;
        std::string price;
        std::int64_t priceAmount = 0;
        std::string pays; // what the buyer pays, with the fee
        std::string gets; // what the seller gets
        std::string until;
        std::string status;
        bool mine = false;
        bool inGame = false;
        bool directVnd = false;
        bool hostVnd = false;
        bool open = false;
        bool frozen = false;
        std::string bankBin;
        std::string bankName;
        std::string bankAccountNumber;
        std::string bankAccountName;
        std::string paymentReference;
        std::string paymentDeadlineSydney;
        std::string payoutDueAtSydney;
        std::string payoutStatus;
        bool extendedOnce = false;
        std::int64_t sellerBondCoins = 0;
        std::int64_t serviceFeeCoins = 0;
        std::int64_t hostFeeVnd = 0;
        std::int64_t netSellerPayoutVnd = 0;
    };
    struct LapsedReservation
    {
        std::string contractId;
        std::string sellerCharacter;
        std::int64_t priceAmount = 0;
        std::string paymentReference;
        std::string disputeUntilSydney;
        bool isNoted = false;
    };
    struct TradeCreditCashOut
    {
        std::string requestId;
        std::string status;
        std::int64_t netUnits = 0;
        std::int64_t netVnd = 0;
        std::string when;
        std::string payoutReference;
    };
    struct TradeCreditLedgerEntry
    {
        std::string entryId;
        std::string kind;
        std::int64_t units = 0;
        std::string summary;
        std::string when;
    };
    struct BagItem
    {
        int slot = -1;
        std::string name;
    };

    CHnmoEscrowWindow() = default;
    void BindModel(Rml::DataModelConstructor& c, EscrowRmlModel& model);
    void RefreshLabels();
    void ShowRows();
    void Leave(); // the question
    void Send(const EscrowCommand& command);
    void SendOnce(EscrowAction action, nlohmann::json payload);
    void SendWithPin(EscrowAction action, nlohmann::json payload);
    std::string ChosenGoods() const;
    const Contract* FindContract(const std::string& id) const;
    const LapsedReservation* FindLapsed(const std::string& id) const;
    bool IsReady() const { return m_View.GetModel().ready; }
    std::vector<const Contract*> ActiveQrContracts() const;

    bool m_Open = false;
    ConfirmKind m_ConfirmKind = ConfirmKind::None;
    Tab m_Tab = Tab::Open;
    CreateMode m_CreateMode = CreateMode::InGame;
    std::size_t m_Jewel = 0;
    std::size_t m_BankIndex = 0;
    std::size_t m_QrIndex = 0;
    std::string m_Currency;
    std::string m_FeePayer;
    double m_FeePercent = 0.0;
    std::int64_t m_LowestFee = 0;
    std::int64_t m_HighestFee = 0;
    bool m_DirectVndEnabled = false;
    std::string m_DirectVndServiceFeeCurrency = "WCoinC";
    std::int64_t m_DirectVndServiceFeeCoins = 0;
    double m_DirectVndServiceFeePercent = 0.0;
    std::string m_DirectVndFeePayer = "Seller";
    std::int64_t m_DirectVndMaxSellerBondCoins = 0;
    bool m_HostVndEnabled = false;
    double m_HostVndFeePercent = 0.0;
    std::int64_t m_HostVndMinFeeVnd = 0;
    std::int64_t m_HostVndMaxFeeVnd = 0;
    std::int64_t m_HostVndPayoutDays = 3;
    bool m_TradeCreditEnabled = false;
    std::int64_t m_TradeCreditVndPerUnit = 1000;
    std::int64_t m_TradeCreditToCoinRate = 1;
    std::int64_t m_TradeCreditHoldHours = 72;
    double m_TradeCreditFeePercent = 0.0;
    std::int64_t m_TradeCreditMinFeeUnits = 0;
    std::int64_t m_TcSpendableUnits = 0;
    std::int64_t m_TcGeneralUnits = 0;
    std::int64_t m_TcEligibleCashOutUnits = 0;
    std::int64_t m_TcLockedCashOutUnits = 0;
    bool m_TcBankLocked = false;
    std::string m_TcVerifiedBankName;
    std::string m_TcVerifiedBankAccountNumber;
    std::string m_TcVerifiedBankAccountName;
    std::string m_ConfirmContractId;
    std::int64_t m_ConfirmUnits = 0;
    // The same command sent again after a lost answer keeps its id, so the server does it only once.
    std::string m_UnansweredCommand;
    std::string m_UnansweredId;
    bool m_CreateSent = false;
    std::vector<int> m_ChosenSlots;
    std::vector<std::string> m_Currencies;
    std::vector<std::int64_t> m_JewelBalances;
    std::vector<Contract> m_Contracts;
    std::vector<LapsedReservation> m_Lapsed;
    std::vector<Contract> m_History;
    std::vector<TradeCreditCashOut> m_TcCashOuts;
    std::vector<TradeCreditLedgerEntry> m_TcLedger;
    std::vector<BagItem> m_Bag;
    std::string m_LastQrKey;
    UI::RmlBridge::MemoryImage m_QrImage;
    CommandSender m_CommandSenderForTesting;
    UI::RmlBridge::ThemedView<EscrowRmlModel> m_View{
        "escrow_window",
        [this](Rml::DataModelConstructor& c, EscrowRmlModel& m) { BindModel(c, m); },
        {{"Data/Interface/RmlUi/escrow_window.rml"}}};
};

struct LeftoversRowItem
{
    Rml::String id;
    int action = 0;
    Rml::String name;
    Rml::String needs;
    Rml::String reason;
    Rml::String button;
    bool enabled = false;
    bool operator==(const LeftoversRowItem&) const = default;
};

struct LeftoversRmlModel
{
    bool loading = true;
    bool ready = false;
    bool isOff = false;
    bool isCombine = true;
    bool isEmpty = true;
    Rml::String title;
    Rml::String loadingLabel;
    Rml::String offLabel;
    Rml::String statusText;
    Rml::String combineTab;
    Rml::String exchangeTab;
    Rml::String capText;
    Rml::String emptyLabel;
    Rml::String refreshLabel;
    Rml::String closeLabel;
    std::vector<LeftoversRowItem> rows;
};

class CHnmoLeftoversWindow
{
public:
    using CommandSender = std::function<void(const IdCommand&)>;
    // The actions as the server reads them (HnmoLeftoversCommandHandlerPlugIn).
    enum Action
    {
        Request = 0,
        Combine = 1,
        Exchange = 2,
    };

    static CHnmoLeftoversWindow& Instance();
    void Open();
    void Close();
    bool IsOpen() const { return m_Open; }
    bool HandlePacket(const std::uint8_t* data, std::size_t size);

    void Refresh();
    void ShowTab(bool combine);
    void Act(int action, const std::string& id);

    void SetCommandSenderForTesting(CommandSender sender) { m_CommandSenderForTesting = std::move(sender); }
    const LeftoversRmlModel& ModelForTesting() const { return m_View.GetModel(); }

private:
    CHnmoLeftoversWindow() = default;
    void BindModel(Rml::DataModelConstructor& c, LeftoversRmlModel& model);
    void RefreshLabels();
    void Send(const IdCommand& command);
    void ShowRows();

    std::vector<LeftoversRowItem> m_Rows; // both tabs

    bool m_Open = false;
    CommandSender m_CommandSenderForTesting;
    UI::RmlBridge::ThemedView<LeftoversRmlModel> m_View{
        "leftovers_window",
        [this](Rml::DataModelConstructor& c, LeftoversRmlModel& m) { BindModel(c, m); },
        {{"Data/Interface/RmlUi/leftovers_window.rml"}}};
};
} // namespace mu::ui::hnmo

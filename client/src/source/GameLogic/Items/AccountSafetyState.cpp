#include "stdafx.h"
#include "GameLogic/Items/AccountSafetyState.h"

#include "json.hpp"

#include <chrono>
#include <cstdio>
#include <cstring>
#include <limits>

namespace GameLogic::Items
{
namespace
{
using nlohmann::json;

bool ReadBool(const json& obj, const char* key, bool fallback)
{
    if (!obj.contains(key) || !obj[key].is_boolean())
        return fallback;
    return obj[key].get<bool>();
}

int ReadInt(const json& obj, const char* key, int fallback)
{
    if (!obj.contains(key) || !obj[key].is_number_integer())
        return fallback;
    const auto value = obj[key].get<std::int64_t>();
    if (value < std::numeric_limits<int>::min() || value > std::numeric_limits<int>::max())
        return fallback;
    return static_cast<int>(value);
}

std::string ReadString(const json& obj, const char* key)
{
    if (!obj.contains(key) || !obj[key].is_string())
        return {};
    return obj[key].get<std::string>();
}

std::wstring AsciiToWide(const std::string& text)
{
    return std::wstring(text.begin(), text.end());
}

bool ParseTwoDigits(const std::string& s, std::size_t pos, int& out)
{
    if (pos + 2 > s.size() || s[pos] < '0' || s[pos] > '9' || s[pos + 1] < '0' || s[pos + 1] > '9')
        return false;
    out = (s[pos] - '0') * 10 + (s[pos + 1] - '0');
    return true;
}

bool ParseFourDigits(const std::string& s, std::size_t pos, int& out)
{
    if (pos + 4 > s.size())
        return false;
    int value = 0;
    for (std::size_t i = 0; i < 4; ++i)
    {
        const char ch = s[pos + i];
        if (ch < '0' || ch > '9')
            return false;
        value = value * 10 + (ch - '0');
    }
    out = value;
    return true;
}

// Howard Hinnant's civil-to-days algorithm (UTC, Gregorian proleptic calendar).
std::int64_t DaysFromCivil(int year, unsigned month, unsigned day)
{
    year -= (month <= 2) ? 1 : 0;
    const std::int64_t era = (year >= 0 ? year : year - 399) / 400;
    const auto yoe = static_cast<unsigned>(year - era * 400);
    const unsigned doy = (153 * (month + (month > 2 ? -3 : 9)) + 2) / 5 + day - 1;
    const unsigned doe = yoe * 365 + yoe / 4 - yoe / 100 + doy;
    return era * 146097 + static_cast<std::int64_t>(doe) - 719468;
}

// Howard Hinnant's days-to-civil algorithm (Gregorian proleptic calendar).
void CivilFromDays(std::int64_t z, int& year, unsigned& month, unsigned& day)
{
    z += 719468;
    const std::int64_t era = (z >= 0 ? z : z - 146096) / 146097;
    const auto doe = static_cast<unsigned>(z - era * 146097);
    const unsigned yoe = (doe - doe / 1460 + doe / 36524 - doe / 146096) / 365;
    const std::int64_t y = static_cast<std::int64_t>(yoe) + era * 400;
    const unsigned doy = doe - (365 * yoe + yoe / 4 - yoe / 100);
    const unsigned mp = (5 * doy + 2) / 153;
    const unsigned d = doy - (153 * mp + 2) / 5 + 1;
    const unsigned m = mp < 10 ? mp + 3 : mp - 9;
    year = static_cast<int>(y + (m <= 2 ? 1 : 0));
    month = m;
    day = d;
}

// 0 = Sun, 1 = Mon, ..., 6 = Sat
int WeekdayFromDays(std::int64_t z)
{
    return static_cast<int>(z >= -4 ? (z + 4) % 7 : (z + 5) % 7 + 6);
}

std::int64_t FirstSundayDays(int year, unsigned month)
{
    const std::int64_t firstDay = DaysFromCivil(year, month, 1);
    const int dow = WeekdayFromDays(firstDay);
    return firstDay + ((7 - dow) % 7);
}

// Australia/Sydney DST offset (NSW rules since 2008):
// AEDT (UTC+11) ends first Sunday of April at 03:00 AEDT (Saturday 16:00 UTC),
// and starts first Sunday of October at 02:00 AEST (Saturday 16:00 UTC).
int SydneyUtcOffsetSeconds(std::int64_t utcEpochSeconds)
{
    const std::int64_t utcDays = utcEpochSeconds >= 0
        ? utcEpochSeconds / 86400LL
        : (utcEpochSeconds - 86399LL) / 86400LL;
    int year = 0;
    unsigned month = 0;
    unsigned day = 0;
    CivilFromDays(utcDays, year, month, day);

    const std::int64_t dstEndUtc = FirstSundayDays(year, 4) * 86400LL - 8 * 3600LL;
    const std::int64_t dstStartUtc = FirstSundayDays(year, 10) * 86400LL - 8 * 3600LL;
    const bool isAedt = (utcEpochSeconds < dstEndUtc) || (utcEpochSeconds >= dstStartUtc);
    return isAedt ? (11 * 3600) : (10 * 3600);
}
} // namespace

std::optional<std::int64_t> AccountSafetyState::ParseUtcIsoSeconds(const std::string& iso)
{
    // Minimum form: "YYYY-MM-DDTHH:MM:SSZ" (20 chars)
    if (iso.size() < 19 || iso[4] != '-' || iso[7] != '-' || (iso[10] != 'T' && iso[10] != 't' && iso[10] != ' ') ||
        iso[13] != ':' || iso[16] != ':')
    {
        return std::nullopt;
    }

    int year = 0;
    int month = 0;
    int day = 0;
    int hour = 0;
    int minute = 0;
    int second = 0;
    if (!ParseFourDigits(iso, 0, year) || !ParseTwoDigits(iso, 5, month) || !ParseTwoDigits(iso, 8, day) ||
        !ParseTwoDigits(iso, 11, hour) || !ParseTwoDigits(iso, 14, minute) || !ParseTwoDigits(iso, 17, second))
    {
        return std::nullopt;
    }

    if (month < 1 || month > 12 || day < 1 || day > 31 || hour < 0 || hour > 23 || minute < 0 || minute > 59 ||
        second < 0 || second > 59)
    {
        return std::nullopt;
    }

    // Require UTC suffix ("Z" / "z" or "+00:00" / "-00:00"), skipping optional fractional seconds.
    std::size_t pos = 19;
    if (pos < iso.size() && iso[pos] == '.')
    {
        ++pos;
        const std::size_t fracStart = pos;
        while (pos < iso.size() && iso[pos] >= '0' && iso[pos] <= '9')
            ++pos;
        if (pos == fracStart)
            return std::nullopt;
    }
    if (pos < iso.size())
    {
        const std::string tz = iso.substr(pos);
        if (tz != "Z" && tz != "z" && tz != "+00:00" && tz != "-00:00")
            return std::nullopt;
    }
    else
    {
        return std::nullopt;
    }

    const std::int64_t days = DaysFromCivil(year, static_cast<unsigned>(month), static_cast<unsigned>(day));
    return days * 86400LL + hour * 3600LL + minute * 60LL + second;
}

std::string AccountSafetyState::FormatUtcIsoDisplay(const std::string& iso)
{
    if (!ParseUtcIsoSeconds(iso).has_value())
        return iso;
    // "YYYY-MM-DD HH:MM UTC"
    return iso.substr(0, 10) + " " + iso.substr(11, 5) + " UTC";
}

std::string AccountSafetyState::FormatSydneyIsoDisplay(const std::string& iso)
{
    const auto utcSeconds = ParseUtcIsoSeconds(iso);
    if (!utcSeconds.has_value())
        return iso;

    const std::int64_t localSeconds = *utcSeconds + SydneyUtcOffsetSeconds(*utcSeconds);
    const std::int64_t localDays = localSeconds >= 0
        ? localSeconds / 86400LL
        : (localSeconds - 86399LL) / 86400LL;
    const std::int64_t secOfDay = localSeconds - localDays * 86400LL;
    const int hour = static_cast<int>(secOfDay / 3600LL);
    const int minute = static_cast<int>((secOfDay % 3600LL) / 60LL);

    int year = 0;
    unsigned month = 0;
    unsigned day = 0;
    CivilFromDays(localDays, year, month, day);

    static constexpr const char* kWeekdays[] = { "Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat" };
    static constexpr const char* kMonths[] = { "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec" };
    const char* wd = kWeekdays[WeekdayFromDays(localDays)];
    const char* mo = (month >= 1 && month <= 12) ? kMonths[month - 1] : "Jan";

    char buffer[64]{};
    std::snprintf(buffer, sizeof(buffer), "%s, %u %s, %02d:%02d", wd, day, mo, hour, minute);
    return buffer;
}

std::int64_t AccountSafetyState::CurrentUtcEpochSeconds()
{
    const auto now = std::chrono::system_clock::now();
    return std::chrono::duration_cast<std::chrono::seconds>(now.time_since_epoch()).count();
}

void AccountSafetyState::Reset()
{
    m_received = false;
    m_hasPin = false;
    m_entered = false;
    m_itemLockEnabled = false;
    m_itemLockWaitHours = 0;
    m_promptPending = false;
    m_locks.clear();
    m_gifts.clear();
    m_event.reset();
    m_pendingToggle.reset();
}

bool AccountSafetyState::HandleStatePacket(const std::uint8_t* data, std::size_t size)
{
    if (data == nullptr || size <= 5 || data[0] != 0xC2 || data[3] != 0xF5 || data[4] != 0x21)
        return false;

    const char* start = reinterpret_cast<const char*>(data + 5);
    const std::size_t maxLen = size - 5;
    const void* nul = std::memchr(start, '\0', maxLen);
    const std::size_t len = nul != nullptr ? static_cast<std::size_t>(static_cast<const char*>(nul) - start) : maxLen;
    if (len == 0)
        return false;

    const json parsed = json::parse(start, start + len, nullptr, false);
    if (parsed.is_discarded() || !parsed.is_object())
        return false;

    m_received = true;
    m_hasPin = ReadBool(parsed, "hasPin", false);
    m_entered = ReadBool(parsed, "entered", false);

    m_itemLockEnabled = false;
    m_itemLockWaitHours = 0;
    if (parsed.contains("itemLock") && parsed["itemLock"].is_object())
    {
        const auto& itemLock = parsed["itemLock"];
        m_itemLockEnabled = ReadBool(itemLock, "enabled", false);
        m_itemLockWaitHours = ReadInt(itemLock, "waitHours", 0);
    }

    m_locks.clear();
    if (parsed.contains("locks") && parsed["locks"].is_array())
    {
        for (const auto& entry : parsed["locks"])
        {
            if (!entry.is_object())
                continue;
            const std::string storage = ReadString(entry, "storage");
            if (storage != "vault" && storage != "inventory")
                continue;
            const int slot = ReadInt(entry, "slot", -1);
            if (slot < 0 || slot > 255)
                continue;

            AccountSafetyLockEntry lock;
            lock.vault = (storage == "vault");
            lock.slot = slot;
            lock.name = ReadString(entry, "name");
            lock.unlockAt = ReadString(entry, "unlockAt");
            lock.instantUntil = ReadString(entry, "instantUntil");
            m_locks.push_back(std::move(lock));
        }
    }

    m_gifts.clear();
    if (parsed.contains("gifts") && parsed["gifts"].is_array())
    {
        for (const auto& entry : parsed["gifts"])
        {
            if (!entry.is_object())
                continue;
            const std::string storage = ReadString(entry, "storage");
            if (storage != "vault" && storage != "inventory")
                continue;
            const int slot = ReadInt(entry, "slot", -1);
            if (slot < 0 || slot > 255)
                continue;

            AccountSafetyGiftMark gift;
            gift.vault = (storage == "vault");
            gift.slot = slot;
            gift.bound = ReadBool(entry, "bound", false);
            gift.funClone = ReadBool(entry, "funClone", false);
            m_gifts.push_back(gift);
        }
    }

    m_event.reset();
    m_promptPending = false;
    if (parsed.contains("event") && parsed["event"].is_object())
    {
        const auto& evObj = parsed["event"];
        AccountSafetyEvent ev;
        ev.type = ReadString(evObj, "type");
        ev.action = ReadString(evObj, "action");
        ev.result = ReadString(evObj, "result");
        ev.triesLeft = ReadInt(evObj, "triesLeft", 0);
        ev.until = ReadString(evObj, "until");
        ev.name = ReadString(evObj, "name");
        if (!ev.type.empty())
        {
            m_promptPending = (ev.type == "prompt" && !m_entered);
            m_event = std::move(ev);
        }
    }

    return true;
}

const AccountSafetyLockEntry* AccountSafetyState::FindLock(bool vault, int slot) const
{
    for (const auto& lock : m_locks)
    {
        if (lock.vault == vault && lock.slot == slot)
            return &lock;
    }
    return nullptr;
}

const AccountSafetyGiftMark* AccountSafetyState::FindGift(bool vault, int slot) const
{
    for (const auto& gift : m_gifts)
    {
        if (gift.vault == vault && gift.slot == slot)
            return &gift;
    }
    return nullptr;
}

void AccountSafetyState::QueuePendingToggle(bool vault, int slot)
{
    if (slot < 0 || slot > 255)
        return;
    m_pendingToggle = PendingAccountSafetyToggle{ vault, slot };
}

std::optional<PendingAccountSafetyToggle> AccountSafetyState::TakePendingToggle()
{
    auto pending = m_pendingToggle;
    m_pendingToggle.reset();
    return pending;
}

bool AccountSafetyState::ConsumePromptEvent()
{
    if (!m_promptPending)
        return false;
    m_promptPending = false;
    return true;
}

AccountSafetyToggleDecision AccountSafetyState::DecideToggle(bool vault, int slot, std::int64_t nowEpochSeconds) const
{
    if (!m_received)
        return AccountSafetyToggleDecision::RequestState;

    const AccountSafetyLockEntry* lock = FindLock(vault, slot);
    if (!m_itemLockEnabled && lock == nullptr)
        return AccountSafetyToggleDecision::FeatureOff;

    if (lock == nullptr)
        return AccountSafetyToggleDecision::ConfirmLock;

    if (!lock->unlockAt.empty())
        return AccountSafetyToggleDecision::ConfirmCancelUnlock;

    bool instantAvailable = false;
    if (!lock->instantUntil.empty())
    {
        const auto instantEpoch = ParseUtcIsoSeconds(lock->instantUntil);
        if (instantEpoch.has_value() && *instantEpoch > nowEpochSeconds)
            instantAvailable = true;
    }

    if (instantAvailable)
        return m_hasPin ? AccountSafetyToggleDecision::PromptPinThenUnlockInstant
                        : AccountSafetyToggleDecision::SendUnlockInstantNoPin;

    if (m_hasPin)
        return AccountSafetyToggleDecision::PromptPinThenUnlock;

    return AccountSafetyToggleDecision::SendUnlockNoPin;
}

AccountSafetyToggleDecision AccountSafetyState::DecideToggle(bool vault, int slot) const
{
    return DecideToggle(vault, slot, CurrentUtcEpochSeconds());
}

std::vector<AccountSafetyTooltipLine> AccountSafetyState::BuildTooltipLines(bool vault, int slot, bool isVietnamese) const
{
    const AccountSafetyLockEntry* lock = FindLock(vault, slot);
    const AccountSafetyGiftMark* gift = FindGift(vault, slot);
    if (lock == nullptr && gift == nullptr)
        return {};

    std::vector<AccountSafetyTooltipLine> lines;
    if (gift != nullptr)
    {
        lines.push_back({ true, L"\n", AccountSafetyTooltipColor::White });
        if (gift->funClone)
        {
            lines.push_back({ false, L"[Fun/Clone]", AccountSafetyTooltipColor::Aqua });
        }
        if (!gift->funClone || gift->bound)
        {
            if (gift->bound)
            {
                lines.push_back({
                    false,
                    isVietnamese ? L"Qu\x00E0 t\x1EB7ng (kh\x00F3a)" : L"Gift (bound)",
                    AccountSafetyTooltipColor::Yellow,
                });
            }
            else
            {
                lines.push_back({
                    false,
                    isVietnamese ? L"Qu\x00E0 t\x1EB7ng" : L"Gift",
                    AccountSafetyTooltipColor::Aqua,
                });
            }
        }
    }

    if (lock != nullptr)
    {
        lines.push_back({ true, L"\n", AccountSafetyTooltipColor::White });
        lines.push_back({
            false,
            isVietnamese ? L"\x0110\x00E3 kh\x00F3a (b\x1EA3o v\x1EC7 t\x00E0i kho\x1EA3n)" : L"Locked (account safety)",
            AccountSafetyTooltipColor::Red,
        });
        if (!lock->unlockAt.empty())
        {
            const std::wstring formatted = AsciiToWide(FormatSydneyIsoDisplay(lock->unlockAt));
            lines.push_back({
                false,
                isVietnamese
                    ? (L"M\x1EDF kh\x00F3a l\x00FAc " + formatted + L" (gi\x1EDD Sydney)")
                    : (L"Unlocks at " + formatted + L" (Sydney time)"),
                AccountSafetyTooltipColor::Yellow,
            });
        }
    }

    return lines;
}

AccountSafetyState& AccountSafety()
{
    static AccountSafetyState instance;
    return instance;
}
} // namespace GameLogic::Items

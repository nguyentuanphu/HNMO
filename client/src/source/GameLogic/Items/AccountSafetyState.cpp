#include "stdafx.h"
#include "GameLogic/Items/AccountSafetyState.h"

#include "json.hpp"

#include <cstring>

namespace GameLogic::Items
{
namespace
{
using nlohmann::json;

int ReadInt(const json& obj, const char* key, int fallback)
{
    if (!obj.contains(key) || !obj[key].is_number())
        return fallback;
    return obj[key].get<int>();
}

std::string ReadString(const json& obj, const char* key)
{
    if (!obj.contains(key) || !obj[key].is_string())
        return {};
    return obj[key].get<std::string>();
}
} // namespace

void AccountSafetyState::Reset()
{
    m_received = false;
    m_hasPin = false;
    m_entered = false;
    m_itemLockEnabled = false;
    m_itemLockWaitHours = 0;
    m_graceSeconds = 0;
    m_graceUntil.clear();
    m_locks.clear();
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
    m_hasPin = parsed.value("hasPin", false);
    m_entered = parsed.value("entered", false);

    m_itemLockEnabled = false;
    m_itemLockWaitHours = 0;
    if (parsed.contains("itemLock") && parsed["itemLock"].is_object())
    {
        const auto& itemLock = parsed["itemLock"];
        m_itemLockEnabled = itemLock.value("enabled", false);
        m_itemLockWaitHours = ReadInt(itemLock, "waitHours", 0);
        m_graceSeconds = ReadInt(itemLock, "graceSeconds", 0);
    }
    else
    {
        m_graceSeconds = 0;
    }

    // Additive grace-window fields at top level (ignored when absent on the legacy packet).
    if (parsed.contains("graceSeconds"))
        m_graceSeconds = ReadInt(parsed, "graceSeconds", m_graceSeconds);
    else if (parsed.contains("graceWindowSeconds"))
        m_graceSeconds = ReadInt(parsed, "graceWindowSeconds", m_graceSeconds);

    m_graceUntil = ReadString(parsed, "graceUntil");
    if (m_graceUntil.empty())
        m_graceUntil = ReadString(parsed, "pinGraceUntil");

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
            m_locks.push_back(std::move(lock));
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

AccountSafetyToggleDecision AccountSafetyState::DecideToggle(bool vault, int slot) const
{
    if (!m_received)
        return AccountSafetyToggleDecision::RequestState;

    const AccountSafetyLockEntry* lock = FindLock(vault, slot);
    if (!m_itemLockEnabled && lock == nullptr)
        return AccountSafetyToggleDecision::FeatureOff;

    if (lock == nullptr)
        return AccountSafetyToggleDecision::SendLock;

    if (!lock->unlockAt.empty())
        return AccountSafetyToggleDecision::SendCancelUnlock;

    if (m_hasPin)
        return AccountSafetyToggleDecision::PromptPinThenUnlock;

    return AccountSafetyToggleDecision::SendUnlockNoPin;
}

AccountSafetyState& AccountSafety()
{
    static AccountSafetyState instance;
    return instance;
}
} // namespace GameLogic::Items

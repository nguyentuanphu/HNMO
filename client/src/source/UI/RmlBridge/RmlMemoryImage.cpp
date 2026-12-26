#include "UI/RmlBridge/RmlMemoryImage.h"

#include <cstdint>
#include <unordered_map>
#include <utility>

namespace UI::RmlBridge
{
namespace
{
// RmlUi takes a source with a colon before its first slash as it is, whichever document names it.
constexpr char kSourcePrefix[] = "mem:";

bool& StoreAlive()
{
    static bool alive = false;
    return alive;
}

std::unordered_map<Rml::String, std::string>& Pictures()
{
    struct StoreGuard
    {
        std::unordered_map<Rml::String, std::string> map;
        StoreGuard() { StoreAlive() = true; }
        ~StoreGuard() { StoreAlive() = false; }
    };
    static StoreGuard store;
    return store.map;
}
} // namespace

MemoryImage::~MemoryImage()
{
    if (!m_source.empty() && StoreAlive())
        Pictures().erase(m_source);
    m_source.clear();
}

void MemoryImage::Set(std::string bytes, const std::string& extension)
{
    static std::uint64_t s_nextSerial = 1;

    if (!m_source.empty() && StoreAlive())
        Pictures().erase(m_source);
    m_source.clear();
    if (bytes.empty())
        return;
    auto& pictures = Pictures();
    if (!StoreAlive())
        return;
    m_source = kSourcePrefix + std::to_string(s_nextSerial++) + "." + extension;
    pictures.emplace(m_source, std::move(bytes));
}

const std::string* MemoryImage::Find(const Rml::String& source)
{
    if (source.empty())
        return nullptr;
    auto& pictures = Pictures();
    if (!StoreAlive())
        return nullptr;
    const auto picture = pictures.find(source);
    return picture != pictures.end() ? &picture->second : nullptr;
}
} // namespace UI::RmlBridge

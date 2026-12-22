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

std::unordered_map<Rml::String, std::string>& Pictures()
{
    static std::unordered_map<Rml::String, std::string> pictures;
    return pictures;
}
} // namespace

MemoryImage::~MemoryImage()
{
    Set({}, {});
}

void MemoryImage::Set(std::string bytes, const std::string& extension)
{
    static std::uint64_t s_nextSerial = 1;

    Pictures().erase(m_source);
    m_source.clear();
    if (bytes.empty())
        return;
    m_source = kSourcePrefix + std::to_string(s_nextSerial++) + "." + extension;
    Pictures().emplace(m_source, std::move(bytes));
}

const std::string* MemoryImage::Find(const Rml::String& source)
{
    const auto picture = Pictures().find(source);
    return picture != Pictures().end() ? &picture->second : nullptr;
}
} // namespace UI::RmlBridge

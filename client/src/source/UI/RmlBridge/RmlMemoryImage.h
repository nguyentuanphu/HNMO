#pragma once

#include <RmlUi/Core/Types.h>

#include <string>

// An encoded picture (JPEG or PNG) held in memory that an RmlUi document shows like any other image: bind Source() to
// an <img src>. For pictures that come from the host's website, which are never written to the client's folder.
namespace UI::RmlBridge
{
class MemoryImage
{
public:
    MemoryImage() = default;
    ~MemoryImage();
    MemoryImage(const MemoryImage&) = delete;
    MemoryImage& operator=(const MemoryImage&) = delete;

    // `extension` names the format: "jpg" or "png". Empty bytes show nothing.
    void Set(std::string bytes, const std::string& extension);

    // Empty while there is no picture. Every picture has a source of its own, since RmlUi keeps what it loaded for one.
    [[nodiscard]] const Rml::String& Source() const { return m_source; }

    // For RmlUiRenderInterface::LoadTexture(): the picture behind `source`, or null when it names none.
    static const std::string* Find(const Rml::String& source);

private:
    Rml::String m_source;
};
} // namespace UI::RmlBridge

#pragma once

#include "stdafx.h"
#include <RmlUi/Core/FileInterface.h>
#include <RmlUi_Renderer_SDL_GPU.h>
#include <functional>
#include <unordered_map>
#include <unordered_set>

// Rml::RenderInterface implementation for the SDL_GPU renderer. Subclasses RmlUi's own vendored
// RenderInterface_SDL_GPU (ThirdParty/RmlUi/Backends/RmlUi_Renderer_SDL_GPU.cpp) and only
// overrides the two methods that need to integrate with this engine's texture cache:
// LoadTexture/ReleaseTexture. Everything else (CompileGeometry/RenderGeometry/ReleaseGeometry/
// GenerateTexture/scissor/SetTransform, including CSS `transform` support) delegates to the base
// class's own tested pipeline/buffer-pooling code untouched.
class RmlUiRenderInterface : public RenderInterface_SDL_GPU
{
public:
    RmlUiRenderInterface(SDL_GPUDevice* device, SDL_Window* window);

    Rml::TextureHandle LoadTexture(Rml::Vector2i& texture_dimensions, const Rml::String& source) override;
    void ReleaseTexture(Rml::TextureHandle texture_handle) override;

    // True when `source`/`normalized` should decode through SDL_image instead of CGlobalBitmap's OZJ/OZT/OZP path.
    static bool ShouldUseSdlPngLoader(const Rml::String& source, const Rml::String& normalized,
                                      Rml::FileInterface* fileInterface = nullptr);

    // Texture sources the game draws itself (RmlUiRuntimeHooks::resolveTexture).
    using TextureSourceResolver = std::function<bool(const Rml::String& source, void*& texture, int& width, int& height)>;
    void SetTextureSourceResolver(TextureSourceResolver resolver) { m_ResolveTextureSource = std::move(resolver); }

    using TextureFileResolver = std::function<Rml::String(const Rml::String&)>;
    void SetTextureFileResolver(TextureFileResolver resolver) { m_ResolveTextureFile = std::move(resolver); }

    // Pictures held in memory (RmlUiRuntimeHooks::resolveTextureBytes).
    using TextureBytesResolver = std::function<const std::string*(const Rml::String& source)>;
    void SetTextureBytesResolver(TextureBytesResolver resolver) { m_ResolveTextureBytes = std::move(resolver); }

private:
    Rml::TextureHandle LoadEncodedTexture(Rml::Vector2i& texture_dimensions, const std::string& bytes,
                                          const Rml::String& source);

    TextureBytesResolver m_ResolveTextureBytes;
    TextureFileResolver m_ResolveTextureFile;
    TextureSourceResolver m_ResolveTextureSource;
    // RmlUi's own TextureHandle IS the raw SDL_GPUTexture* (see RenderInterface_SDL_GPU.cpp) --
    // ReleaseTexture only gets that value back, not which path created it, so this engine needs
    // its own kind-tracking. FileBacked entries route release through Bitmaps.UnloadImage()
    // (ref-counted -- the underlying SDL_GPUTexture* is owned by this engine's shared texture
    // cache, not by this class, so it must never be handed to the base class's own
    // SDL_ReleaseGPUTexture command). Anything not in this map is assumed base-class-owned
    // (GenerateTexture's font/glyph atlases) and released via
    // RenderInterface_SDL_GPU::ReleaseTexture as before.
    std::unordered_map<Rml::TextureHandle, std::uint32_t> m_FileBackedBitmapIndexByHandle;
    // Owned by their UI::RmlBridge::RenderTarget, which retires them itself; never released here.
    std::unordered_set<Rml::TextureHandle> m_RenderTargetHandles;
};

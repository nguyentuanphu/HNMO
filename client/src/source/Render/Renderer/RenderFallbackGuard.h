#pragma once

#include <array>
#include <cstdint>

namespace Render::Renderer
{
struct ShaderFallbackDecision
{
    bool useFallback = false;
    bool canDraw = false;
};

[[nodiscard]] std::uint32_t SanitizeTextureBindId(int textureId, std::uint32_t fallbackTextureId = 0u) noexcept;

[[nodiscard]] bool ValidateTextureUploadDimensions(int width, int height, int maxExtent = 8192) noexcept;

[[nodiscard]] ShaderFallbackDecision ResolveShaderPipelineFallback(bool shaderCompileOk, bool pipelineCreateOk,
                                                                   bool hasFallbackPipeline) noexcept;

[[nodiscard]] std::array<std::uint8_t, 4> GenerateFallbackRgba1x1(std::uint8_t r = 255, std::uint8_t g = 255,
                                                                  std::uint8_t b = 255,
                                                                  std::uint8_t a = 255) noexcept;
} // namespace Render::Renderer

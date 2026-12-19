#include <filesystem>
#include <iterator>
#include <string_view>

#include <doctest.h>
#include <SDL3_ttf/SDL_ttf.h>

#include "Core/Platform/BundledFonts.h"
#include "UI/Scaling/UITransform.h"

TEST_CASE("bundled font roles resolve deterministically [platform][bundled_font]")
{
    CHECK(ResolveBundledFont("").family == std::string_view("DejaVu Sans"));
    CHECK(ResolveBundledFont("unknown").family == std::string_view("DejaVu Sans"));
    CHECK(ResolveBundledFont("Liberation Sans").regular ==
          std::string_view("fonts/LiberationSans-Regular.ttf"));
    CHECK(ResolveBundledFont("Liberation Sans").bold ==
          std::string_view("fonts/LiberationSans-Bold.ttf"));
    CHECK(std::string_view(kBundledFixedFont.family) == "Cousine");
    CHECK(std::string_view(kBundledFixedFont.regular) == "fonts/Cousine-Regular.ttf");
    CHECK(ResolveBundledFont("Noto Sans TC").regular == std::string_view("fonts/NotoSansTC-Regular.otf"));
    CHECK(ResolveBundledFont("Noto Sans TC").bold == std::string_view("fonts/NotoSansTC-Bold.otf"));
    CHECK(ResolveBundledFont("Noto Sans SC").regular == std::string_view("fonts/NotoSansSC-Regular.otf"));
    CHECK(ResolveBundledFont("Noto Sans SC").bold == std::string_view("fonts/NotoSansSC-Bold.otf"));
    REQUIRE(std::size(kBundledFallbackFonts) == 4);
    CHECK(std::string_view(kBundledFallbackFonts[0].family) == "DejaVu Sans");
    CHECK(std::string_view(kBundledFallbackFonts[1].family) == "Noto Sans TC");
    CHECK(std::string_view(kBundledFallbackFonts[2].family) == "Nanum Gothic");
    CHECK(std::string_view(kBundledFallbackFonts[2].regular) == "fonts/NanumGothic-Regular.ttf");
    CHECK(std::string_view(kBundledFallbackFonts[3].family) == "Noto Sans SC");
}

TEST_CASE("bundled font paths follow the normalized runtime directory [platform][bundled_font]")
{
    const std::filesystem::path relativePath = "fonts/DejaVuSans.ttf";
    CHECK(ResolveBundledFontPath(relativePath) == std::filesystem::current_path() / relativePath);
}

TEST_CASE("bundled font roles load their maximum responsive size [platform][bundled_font]")
{
    using UI::Scaling::FontRole;
    CHECK(UI::Scaling::MaximumFontPointSize(FontRole::Normal) == 16);
    CHECK(UI::Scaling::MaximumFontPointSize(FontRole::Bold) == 16);
    CHECK(UI::Scaling::MaximumFontPointSize(FontRole::Big) == 32);
    CHECK(UI::Scaling::MaximumFontPointSize(FontRole::Fixed) == 18);
}

TEST_CASE("bundled fallback font covers Hangul and Latin accents [platform][bundled_font]")
{
    REQUIRE(TTF_Init());
    const std::filesystem::path fallbackPath =
        std::filesystem::path(MU_TEST_ASSET_SOURCE) / kBundledFallbackFonts[2].regular;
    const std::filesystem::path basePath =
        std::filesystem::path(MU_TEST_ASSET_SOURCE) / ResolveBundledFont("DejaVu Sans").regular;
    TTF_Font* base = TTF_OpenFont(basePath.string().c_str(), 16.0f);
    TTF_Font* fallback = TTF_OpenFont(fallbackPath.string().c_str(), 16.0f);
    REQUIRE(base != nullptr);
    REQUIRE(fallback != nullptr);

    CHECK_FALSE(TTF_FontHasGlyph(base, 0xD55C)); // 한
    REQUIRE(TTF_AddFallbackFont(base, fallback));
    CHECK(TTF_FontHasGlyph(base, 0xD55C)); // 한
    CHECK(TTF_FontHasGlyph(base, 0xAE00)); // 글
    CHECK(TTF_FontHasGlyph(base, 0x00E1)); // á
    CHECK(TTF_FontHasGlyph(base, 0x00E3)); // ã

    TTF_CloseFont(base);
    TTF_CloseFont(fallback);
    TTF_Quit();
}

TEST_CASE("bundled default UI font covers Vietnamese diacritics for Tieng Viet [platform][bundled_font][u2]")
{
    REQUIRE(TTF_Init());
    const std::filesystem::path basePath =
        std::filesystem::path(MU_TEST_ASSET_SOURCE) / ResolveBundledFont("").regular;
    TTF_Font* base = TTF_OpenFont(basePath.string().c_str(), 16.0f);
    REQUIRE(base != nullptr);

    // Ti\x1EBFng Vi\x1EC7t and Vietnamese UI labels use Latin Extended Additional + đ/ơ/ư.
    CHECK(TTF_FontHasGlyph(base, 0x1EBF)); // ế
    CHECK(TTF_FontHasGlyph(base, 0x1EC7)); // ệ
    CHECK(TTF_FontHasGlyph(base, 0x1EA1)); // ạ
    CHECK(TTF_FontHasGlyph(base, 0x1ED9)); // ộ
    CHECK(TTF_FontHasGlyph(base, 0x01A1)); // ơ
    CHECK(TTF_FontHasGlyph(base, 0x01B0)); // ư
    CHECK(TTF_FontHasGlyph(base, 0x0111)); // đ

    TTF_CloseFont(base);
    TTF_Quit();
}

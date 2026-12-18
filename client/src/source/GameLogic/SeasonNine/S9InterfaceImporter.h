#pragma once

#include <cstdint>
#include <filesystem>
#include <functional>
#include <optional>
#include <string>
#include <vector>

namespace GameLogic::SeasonNine
{
inline constexpr std::uint32_t kS9ImportSchemaVersion = 1;
inline constexpr std::uint32_t kS9ImportRecipeVersion = 2;
// 2: placements carry their frame; sprites their removals and frame labels (button states).
// 3: every bitmap fill of a shape (NewStyles too), each with the extent its edges draw.
// 4: textures scaled back from their power-of-two DDS to their GFx size, not cropped to it.
// 5: text fields (DefineEditText): their box, font size, alignment and margins.
// 6: sub-images (DefineSubImage): the bitmaps a frame keeps in one atlas, by their place in it.
inline constexpr std::uint32_t kS9ImportConverterVersion = 6;
inline constexpr std::size_t kMaxS9OzgFileBytes = 8u * 1024u * 1024u;
inline constexpr std::size_t kMaxS9OzdFileBytes = 16u * 1024u * 1024u;
inline constexpr std::size_t kMaxS9RecipeBytes = 256u * 1024u;
inline constexpr std::size_t kMaxS9OutputCount = 2048u;

struct S9RecipeFrame
{
    std::string id;       // e.g. "MainFrame"
    std::string ozgFile;  // e.g. "MainFrame.ozg"
};

struct S9ImportRecipe
{
    std::uint32_t schemaVersion = kS9ImportSchemaVersion;
    std::uint32_t recipeVersion = kS9ImportRecipeVersion;
    std::string gfxSubdir = "Interface/GFx";
    std::vector<S9RecipeFrame> frames;
};

struct S9ImportOptions
{
    std::filesystem::path sourceRoot;
    std::filesystem::path cacheRoot;  // Empty -> DefaultS9CacheRoot()
    std::filesystem::path recipePath; // Empty -> DefaultS9Recipe()
    std::string realmId = "s9";
};

struct S9ImportResult
{
    bool ok = false;
    bool cacheHit = false;
    std::string cacheKey;
    std::filesystem::path bundleDir;
    std::filesystem::path manifestPath;
    std::size_t convertedGfxCount = 0;
    std::size_t convertedPngCount = 0;
    std::string errorCode;
};

// Returns the built-in recipe for Phase 2 core frames (MainFrame, InventoryFrame, CharacterFrame).
S9ImportRecipe DefaultS9Recipe();

// Loads and validates a recipe JSON file.
std::optional<S9ImportRecipe> LoadS9Recipe(const std::filesystem::path& recipePath, std::string* outError = nullptr);

// Returns the per-user app-data cache root (%LOCALAPPDATA%/HNMO/s9_cache on Windows,
// ~/Library/Application Support/HNMO/s9_cache on macOS, ~/.cache/HNMO/s9_cache elsewhere).
std::filesystem::path DefaultS9CacheRoot();

// Resolves a relative path strictly inside root, rejecting '..', absolute paths, symlinks/reparse points,
// and case-normalized filename collisions.
std::optional<std::filesystem::path> ResolveContainedAssetPath(const std::filesystem::path& root,
                                                               const std::string& relativeUtf8,
                                                               std::string* outError = nullptr);

// Imports S9 .ozg/.ozd assets into a content-addressed bundle under cacheRoot.
// Uses atomic staging + per-key file lock and never keys off file mtimes.
S9ImportResult ImportS9InterfaceAssets(const S9ImportOptions& options);

// Validates manifest.json and verifies all declared JSON/PNG files exist, are non-symlinks inside bundleDir,
// and match their recorded SHA-256 digests.
bool ValidateS9BundleManifest(const std::filesystem::path& bundleDir, std::string* outError = nullptr);

// Finds the latest valid bundle directory for realmId under cacheRoot (and updates/reads active pointer).
// On failure `outError` says why: no_active_bundle, bad_active_pointer, or the manifest check's reason.
std::optional<std::filesystem::path> FindActiveS9BundleDir(const std::filesystem::path& cacheRoot,
                                                           const std::string& realmId = "s9",
                                                           std::string* outError = nullptr);

// Resolves a normalized PNG relative path (e.g. "MainFrame_I1.png" or "tex/MainFrame_I1.png") inside an active bundle.
std::optional<std::filesystem::path> ResolveS9BundleTexture(const std::filesystem::path& bundleDir,
                                                            const std::string& relativePng);

struct MetadataEndpoint;
struct HttpFetchResult;

// Ensures an up-to-date S9 bundle is available in cacheRoot:
// 1. Imports from localDataS9Dir if it contains Interface/GFx (content-hashed cache hit if unchanged).
// 2. Otherwise fetches the recipe's .ozg/.ozd files from endpoint (/data/s9/Interface/GFx/...) using per-host scope
//    and content-SHA256 keys (falling back offline only to that same host's previously verified bundle).
S9ImportResult EnsureS9BundleFromLocalOrHost(const MetadataEndpoint* endpoint,
                                             const std::filesystem::path& localDataS9Dir = {},
                                             const std::filesystem::path& cacheRoot = {});

// Validates a single filename before staging or fetching: rejects directories, colons, Windows reserved
// device names (with or without extensions), control chars, and trailing dots or spaces.
bool IsSafeSingleFileName(std::string_view name);

// Resolves fileName strictly inside stagingDir and confirms canonical containment.
std::optional<std::filesystem::path> ResolveSafeStagingFilePath(const std::filesystem::path& stagingDir,
                                                                std::string_view fileName);

#ifndef HNMO_S9_IMPORT_CLI
// Testable seam accepting an explicit asset fetcher and optional recipe override.
S9ImportResult EnsureS9BundleFromLocalOrHostWithFetcher(
    const MetadataEndpoint* endpoint, const std::filesystem::path& localDataS9Dir,
    const std::filesystem::path& cacheRoot,
    const std::function<HttpFetchResult(const std::string&, long)>& fetcher,
    const std::filesystem::path& recipePath = {});
#endif
} // namespace GameLogic::SeasonNine

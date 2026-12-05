#include "GameLogic/SeasonNine/S9InterfaceImporter.h"

#include <iostream>
#include <string>

int main(int argc, char** argv)
{
    GameLogic::SeasonNine::S9ImportOptions options;
    for (int i = 1; i < argc; ++i)
    {
        const std::string arg = argv[i];
        if (arg == "--source" && i + 1 < argc)
        {
            options.sourceRoot = std::filesystem::u8path(argv[++i]);
        }
        else if (arg == "--cache" && i + 1 < argc)
        {
            options.cacheRoot = std::filesystem::u8path(argv[++i]);
        }
        else if (arg == "--recipe" && i + 1 < argc)
        {
            options.recipePath = std::filesystem::u8path(argv[++i]);
        }
        else if (arg == "--realm" && i + 1 < argc)
        {
            options.realmId = argv[++i];
        }
        else if (arg == "--help" || arg == "-h")
        {
            std::cout << "Usage: hnmo_s9_import --source <s9_data_dir> [--cache <cache_dir>] [--recipe <recipe.json>] [--realm s9]\n";
            return 0;
        }
    }

    if (options.sourceRoot.empty())
    {
        std::cerr << "Missing required --source <s9_data_dir>\n";
        return 2;
    }

    const auto result = GameLogic::SeasonNine::ImportS9InterfaceAssets(options);
    if (!result.ok)
    {
        std::cerr << "S9 import failed: " << result.errorCode << "\n";
        return 1;
    }

    std::cout << "ok=1 cacheHit=" << (result.cacheHit ? "1" : "0")
              << " cacheKey=" << result.cacheKey
              << " gfx=" << result.convertedGfxCount
              << " png=" << result.convertedPngCount
              << " bundle=" << result.bundleDir.string() << "\n";
    return 0;
}

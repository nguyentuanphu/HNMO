#include "stdafx.h"
#include "RmlTheme.h"
#include "RmlNativeText.h"
#include "RmlStackingOrder.h"
#include "UI/RmlBridge/ThemeInheritance.h"
#include "UI/RmlBridge/ThemeFonts.h"
#include "UI/RmlBridge/S9ThemeLayout.h"
#include "Data/GameConfig/GameConfig.h"
#include "Core/Platform/WinIni.h"
#include "Render/RmlUi/RmlUiRuntime.h"
#include "Core/Text/Utf8Path.h"
#include "Core/Utilities/Log/MuLogger.h"
#include "Data/SeasonData/SeasonDataRoot.h"
#include "GameLogic/SeasonNine/RealmDiscovery.h"
#include "GameLogic/SeasonNine/S9InterfaceImporter.h"
#include "GameLogic/SeasonNine/SeasonNineClientState.h"

#include <RmlUi/Core/Context.h>
#include <RmlUi/Core/Core.h>
#include <RmlUi/Core/ElementDocument.h>
#include <RmlUi/Core/Factory.h>

#include <algorithm>
#include <cctype>
#include <chrono>
#include <cmath>
#include <cstdlib>
#include <deque>
#include <filesystem>
#include <fstream>
#include <map>
#include <memory>
#include <set>
#include <sstream>
#include <utility>
#include <vector>

extern EGameScene SceneFlag;

namespace UI::RmlBridge
{
    namespace
    {
        // Theme names are simple ASCII identifiers ("legacy", "modern", ...) by convention, so a
        // plain narrow cast is safe here -- no need for the WideToUtf8 machinery LoginWin.cpp
        // uses for real (possibly non-ASCII) localized strings.
        std::string NarrowAscii(const std::wstring& s)
        {
            std::string out(s.size(), '\0');
            std::transform(s.begin(), s.end(), out.begin(), [](wchar_t c) { return static_cast<char>(c); });
            return out;
        }

        std::string ToLower(std::string s)
        {
            std::transform(s.begin(), s.end(), s.begin(), [](unsigned char c) { return (char)std::tolower(c); });
            return s;
        }

        // Inverse of NarrowAscii -- theme.ini paths built from GetActiveThemeName() are plain
        // ASCII by the same convention, so a naive widen is safe here.
        std::wstring WidenAscii(const std::string& s)
        {
            std::wstring out(s.size(), L'\0');
            std::transform(s.begin(), s.end(), out.begin(), [](char c) { return static_cast<wchar_t>(c); });
            return out;
        }

    }

    namespace
    {
        // Function-local statics, not namespace-scope globals, purely to sidestep static
        // initialization order -- both are written after their first read (SetActiveThemeName(),
        // ThemeExists()'s callers), so "mutable" is the operative word here, not "cached once".
        std::string& ActiveThemeNameStorage()
        {
            static std::string name = ResolveStartupThemeName(NarrowAscii(GameConfig::GetInstance().GetRmlTheme()));
            return name;
        }

        bool ComputeUsesNativeTextSize(const std::string& themeName)
        {
            const ThemeInheritance theme(std::filesystem::path("Data/Interface/RmlUi/themes") / themeName);
            const auto setting = theme.GetSetting("Capabilities", "NativeTextSize");
            return setting && std::strtol(setting->value.c_str(), nullptr, 10) != 0;
        }

        bool& UsesNativeTextSizeStorage()
        {
            static bool usesNativeTextSize = ComputeUsesNativeTextSize(ActiveThemeNameStorage());
            return usesNativeTextSize;
        }

        // The active theme's chain, for its [Stacking] entries: read once per theme, not on every
        // document load. Built on first use and dropped by SetActiveThemeName().
        std::unique_ptr<ThemeInheritance>& ActiveThemeInheritanceStorage()
        {
            static std::unique_ptr<ThemeInheritance> theme;
            return theme;
        }

        const ThemeInheritance& ActiveThemeInheritance()
        {
            auto& theme = ActiveThemeInheritanceStorage();
            if (!theme)
                theme = std::make_unique<ThemeInheritance>(std::filesystem::path("Data/Interface/RmlUi/themes") /
                                                           ActiveThemeNameStorage());
            return *theme;
        }
    }

    const std::string& GetActiveThemeName()
    {
        return ActiveThemeNameStorage();
    }

    std::optional<std::string> GetActiveThemeToken(const std::string& token)
    {
        const auto setting = ActiveThemeInheritance().GetSetting("Tokens", token);
        if (!setting)
            return std::nullopt;
        return setting->value;
    }

    std::vector<std::pair<std::string, std::string>> GetActiveThemeSection(const std::string& section)
    {
        std::vector<std::pair<std::string, std::string>> values;
        for (const auto& [key, setting] : ActiveThemeInheritance().Section(section))
            values.emplace_back(key, setting.value);
        return values;
    }

    bool ActiveThemeFontHasItalic(const std::string& token)
    {
        return ThemeFontHasItalic(ActiveThemeInheritance(), token);
    }

    std::string ResolvePlayerThemeName(const std::string& savedName)
    {
        return IsPlayerTheme(savedName) ? savedName : std::string("legacy");
    }

    std::string ResolveStartupThemeName(const std::string& savedName)
    {
        const std::string name = ToLower(ResolvePlayerThemeName(savedName));
        if (ThemeExists(name))
            return name;

        constexpr const char* fallback = "legacy";
        if (ThemeExists(fallback))
        {
            g_ErrorReport.Write(L"> [RmlTheme] Saved theme '%hs' is unavailable; using '%hs'.\r\n",
                                savedName.c_str(), fallback);
            return fallback;
        }
        g_ErrorReport.Write(L"> [RmlTheme] Saved theme '%hs' and fallback '%hs' are unavailable.\r\n",
                            savedName.c_str(), fallback);
        return {};
    }

    std::string ResolveSavedPlayerThemeName()
    {
        std::string restored = ResolveStartupThemeName(NarrowAscii(GameConfig::GetInstance().GetRmlTheme()));
        if (restored.empty() || restored == "s9" || restored == "classic")
        {
            return "legacy";
        }
        return restored;
    }

    std::string ResolveThemeForRealm(GameLogic::SeasonNine::RealmKey realm)
    {
        using GameLogic::SeasonNine::RealmKey;
        switch (realm)
        {
        case RealmKey::SeasonNine:
            return "s9";
        case RealmKey::Classic:
            return ThemeExists("classic") ? std::string("classic") : ResolveSavedPlayerThemeName();
        case RealmKey::SeasonSix:
        case RealmKey::Arena:
        default:
            return ResolveSavedPlayerThemeName();
        }
    }

    bool ThemeUsesNativeTextSize()
    {
        return UsesNativeTextSizeStorage();
    }

    bool ThemeUsesNativeTextSize(const Rml::ElementDocument* document)
    {
        if (!document)
            return ThemeUsesNativeTextSize();
        // Asked for every document every frame, so each address is read once: its theme, and what that theme says.
        struct Look
        {
            std::string theme;
            bool usesNativeTextSize = false;
        };
        static std::map<std::string, Look> known;
        const auto [entry, added] = known.try_emplace(document->GetSourceURL());
        Look& look = entry->second;
        if (added)
        {
            if (const auto directory = ThemeDirectoryForResource(entry->first))
            {
                look.theme = ToLower(directory->filename().string());
                look.usesNativeTextSize = ComputeUsesNativeTextSize(look.theme);
            }
        }
        return look.theme.empty() || look.theme == GetActiveThemeName() ? ThemeUsesNativeTextSize()
                                                                        : look.usesNativeTextSize;
    }

    void SetActiveThemeName(const std::string& themeName, bool revalidateS9Bundle)
    {
        std::string resolvedName = ToLower(themeName);
        if (revalidateS9Bundle)
        {
            // The S9 bundle is validated again for each activation unless a worker just validated it.
            ResetS9BundleCache();
        }
        std::string s9Reason;
        if (resolvedName == "s9" && !S9ThemeAvailable(&s9Reason) && ThemeExists("legacy"))
        {
            g_ErrorReport.Write(L"> [RmlTheme] Theme 's9' is unavailable (%hs); falling back to 'legacy'.\r\n",
                                s9Reason.c_str());
            resolvedName = "legacy";
        }
        ActiveThemeNameStorage() = resolvedName;
        UsesNativeTextSizeStorage() = ComputeUsesNativeTextSize(ActiveThemeNameStorage());
        ActiveThemeInheritanceStorage().reset();

        // Both themes deliberately reuse the same <template name="..."> for a shared concept
        // (e.g. "window_shell_bg") in their own themes/<theme>/ copy. Rml::TemplateCache caches a
        // template both by its resolved file path (fine -- each theme's path is distinct) and by
        // that declared name (Factory.h's GetTemplate()/TemplateCache::GetTemplate(), used to
        // resolve <body template="...">) -- and the by-name entry is only refreshed when a path is
        // loaded for the first time, not on every lookup. Once both themes' copies of a shared
        // template name have been loaded at least once each, the by-name entry keeps pointing at
        // whichever theme's copy was most recently loaded fresh, regardless of which theme is
        // active now -- so a document reloaded against the *other* theme could still splice in the
        // wrong theme's template content. Clearing here forces every <body template="..."> lookup
        // after this point to reload fresh from the now-active theme's own file.
        // A theme reload must read updated token values and RCSS, including when switching
        // back to a theme whose sheets were cached earlier this session.
        Rml::Factory::ClearStyleSheetCache();
        Rml::Factory::ClearTemplateCache();
        if (Rml::GetNumContexts() > 0)
        {
            ClearThemeFontCache();
            LoadActiveThemeFonts();
        }
    }

    namespace
    {
        bool ThemeFilesExist(const std::string& lower)
        {
            const ThemeInheritance theme(std::filesystem::path("Data/Interface/RmlUi/themes") / lower);
            const auto base = theme.ResolveFile("base.rcss");
            if (!base)
                return false;
            if (Data::SeasonData::IsPakActive() && Data::SeasonData::PakContains(base->wstring()))
                return true;
            std::ifstream file(*base, std::ios::binary);
            return file.good();
        }
    }

    bool S9ThemeAvailable(std::string* reason)
    {
        const auto& cache = GameLogic::SeasonNine::RealmSessionCache::Instance();
        if (cache.ActiveRealm() != GameLogic::SeasonNine::RealmKey::SeasonNine &&
            !GameLogic::SeasonNine::ClientState().IsSeasonNineRealm())
        {
            if (reason)
                *reason = "the active realm is not Season 9";
            return false;
        }
        std::string bundleError;
        if (!ActiveS9BundleDir(&bundleError).has_value())
        {
            const auto imported = GameLogic::SeasonNine::EnsureS9BundleFromLocalOrHost(
                nullptr, std::filesystem::current_path() / "Data_S9");
            if (imported.ok && !imported.bundleDir.empty())
            {
                SetValidatedS9BundleDir(imported.bundleDir);
                bundleError.clear();
            }
            else if (!imported.errorCode.empty())
            {
                bundleError = imported.errorCode;
            }
        }
        if (!ActiveS9BundleDir(&bundleError).has_value())
        {
            if (reason)
                *reason = "no valid S9 bundle: " + bundleError;
            return false;
        }
        if (!ThemeFilesExist("s9"))
        {
            if (reason)
                *reason = "themes/s9 has no base.rcss along its Base chain";
            return false;
        }
        return true;
    }

    bool ThemeExists(const std::string& themeName)
    {
        const std::string lower = ToLower(themeName);
        if (!ThemeInheritance::IsValidName(lower))
            return false;
        if (lower == "s9")
            return S9ThemeAvailable(nullptr);
        return ThemeFilesExist(lower);
    }

    std::string ThemeForDocument(const ThemeInheritance& theme, const std::string& documentName,
                                 const std::string& themeName)
    {
        const auto look = theme.GetSetting("Looks", documentName);
        if (!look)
            return themeName;
        std::string name = ToLower(look->value);
        if (ThemeInheritance::IsValidName(name) && ThemeFilesExist(name))
            return name;
        g_ErrorReport.Write(L"> [RmlTheme] Bad [Looks] theme '%hs' for '%hs'.\r\n", look->value.c_str(),
                            documentName.c_str());
        return themeName;
    }

    std::string ThemedDocumentSourceUrl(const char* documentName, const std::string& themeName)
    {
        return std::string("Data/Interface/RmlUi/themes/") + ToLower(themeName) + "/" + documentName;
    }

    bool IsPlayerTheme(const std::string& themeName)
    {
        return ToLower(themeName) != "modern";
    }

    std::vector<std::string> DiscoverAvailableThemes()
    {
        std::set<std::string> themes;
        std::error_code ec;
        const std::filesystem::path themesDir("Data/Interface/RmlUi/themes");
        for (const auto& entry : std::filesystem::directory_iterator(themesDir, ec))
        {
            if (!entry.is_directory())
                continue;
            std::string name = ToLower(entry.path().filename().string());
            if (IsPlayerTheme(name) && ThemeExists(name))
                themes.insert(std::move(name));
        }
        if (Data::SeasonData::IsPakActive())
        {
            for (const std::string& dir : Data::SeasonData::ListPakSubdirectories(themesDir))
            {
                std::string name = ToLower(dir);
                if (IsPlayerTheme(name) && ThemeExists(name))
                    themes.insert(std::move(name));
            }
        }
        return {themes.begin(), themes.end()};
    }

    std::string GetThemeDisplayName(const std::string& themeName)
    {
        const auto themeDir = std::filesystem::path("Data/Interface/RmlUi/themes") / ToLower(themeName);
        if (const auto configured = ThemeInheritance::ReadSetting(themeDir, "Meta", "DisplayName");
            configured && !configured->empty())
        {
            return *configured;
        }

        // No theme.ini/[Meta]/DisplayName -- fall back to the folder name, capitalized.
        std::string displayName = themeName;
        if (!displayName.empty())
            displayName[0] = static_cast<char>(std::toupper(static_cast<unsigned char>(displayName[0])));
        return displayName;
    }

    namespace
    {
    // Set on the document element of every main-scene document, see
    // SuspendMainSceneDocumentsOutsideMainScene().
    constexpr const char* MainSceneDocumentAttribute = "data-main-scene-document";
    // A DocumentScene::Every document's depths, in and outside the main scene.
    constexpr const char* MainSceneDepthAttribute = "data-main-scene-depth";
    constexpr const char* OtherSceneDepthAttribute = "data-other-scene-depth";
    bool s_mainSceneDocumentsSuspended = false;

    template <typename Visit> void ForEachMainSceneDocument(Visit&& visit)
    {
        for (int contextIndex = 0; contextIndex < Rml::GetNumContexts(); ++contextIndex)
        {
            Rml::Context* context = Rml::GetContext(contextIndex);
            for (int documentIndex = 0; documentIndex < context->GetNumDocuments(); ++documentIndex)
            {
                Rml::ElementDocument* document = context->GetDocument(documentIndex);
                if (document->HasAttribute(MainSceneDocumentAttribute))
                    visit(document);
            }
        }
    }
    } // namespace

    std::optional<std::string> ReadThemedMarkup(const std::string& sourceUrl, const char* documentPath)
    {
        std::vector<std::uint8_t> bytes;
        const std::string resolved = ResolveThemeResource(sourceUrl);
        bool loaded = !resolved.empty()
            && Data::SeasonData::ReadPakOrDiskBytes(Core::Text::PathFromUtf8(resolved).wstring(), bytes);
        if (!loaded && documentPath != nullptr && documentPath[0] != '\0')
        {
            loaded = Data::SeasonData::ReadPakOrDiskBytes(Core::Text::PathFromUtf8(documentPath).wstring(), bytes);
        }
        if (!loaded)
        {
            g_ErrorReport.Write(L"> [RmlTheme] Failed to open '%hs' or '%hs'.\r\n", sourceUrl.c_str(), documentPath);
            return std::nullopt;
        }
        return std::string(reinterpret_cast<const char*>(bytes.data()), bytes.size());
    }

    namespace
    {
    void ApplyModelName(std::string& markup, const std::string& placeholder, const std::string& modelName)
    {
        if (placeholder.empty())
            return;
        for (size_t at = markup.find(placeholder); at != std::string::npos;
             at = markup.find(placeholder, at + modelName.size()))
            markup.replace(at, placeholder.size(), modelName);
    }
    } // namespace

    Rml::ElementDocument* ThemedDocumentLoader::Load(Rml::Context* context, const char* documentPath)
    {
        return Load(context, documentPath, std::string(), std::string());
    }

    Rml::ElementDocument* ThemedDocumentLoader::Load(Rml::Context* context, const char* documentPath,
                                                     const std::string& modelPlaceholder, const std::string& modelName)
    {
        if (GetActiveThemeName().empty())
            return nullptr;

        // documentPath's basename (the part after the last '/') is what the per-theme source URL
        // needs -- e.g. "Data/Interface/RmlUi/login.rml" -> "login.rml".
        const std::string path(documentPath);
        const size_t lastSlash = path.find_last_of('/');
        const std::string documentName = (lastSlash == std::string::npos) ? path : path.substr(lastSlash + 1);

        const std::string themeName = ThemeForDocument(ActiveThemeInheritance(), documentName, GetActiveThemeName());
        const std::string sourceUrl = ThemedDocumentSourceUrl(documentName.c_str(), themeName);

        LoadActiveThemeFonts();
        // Two looks share their templates' names, and a template is found by its name (SetActiveThemeName()).
        static std::string s_lastTheme;
        if (s_lastTheme != themeName)
        {
            Rml::Factory::ClearTemplateCache();
            if (themeName != GetActiveThemeName())
                LoadThemeFonts(ThemeInheritance(std::filesystem::path("Data/Interface/RmlUi/themes") / themeName));
            s_lastTheme = themeName;
        }
        const auto markup = ReadThemedMarkup(sourceUrl, documentPath);
        if (!markup)
            return nullptr;
        std::string rmlText = *markup;
        ApplyModelName(rmlText, modelPlaceholder, modelName);
        // A document drawn from an S9 frame also takes the theme's frame styles (themes/s9/s9_frames.rcss,
        // and s9_windows.rcss for the windows whose parts are all drawn from the S9 pictures).
        const bool s9Layout = HasS9Layout(documentName);
        if (s9Layout)
        {
            rmlText = PrepareS9Markup(documentName, std::move(rmlText));
            if (const size_t head = rmlText.find("</head>"); head != std::string::npos)
                rmlText.insert(head, "<link type=\"text/rcss\" href=\"s9_frames.rcss\"/>"
                                     "<link type=\"text/rcss\" href=\"s9_windows.rcss\"/>");
        }

        Rml::ElementDocument* doc = context->LoadDocumentFromMemory(rmlText, sourceUrl);
        if (s9Layout)
            ApplyS9Layout(doc, documentName);
        ApplyNativeTextSize(doc);
        ApplyStackingDepth(doc, documentName);
        ApplyDocumentScene(doc, documentName);
        if (!doc)
            g_ErrorReport.Write(L"> [RmlTheme] Failed to load '%hs' as theme '%hs' (source url '%hs').\r\n",
                documentPath, GetActiveThemeName().c_str(), sourceUrl.c_str());

        return doc;
    }

    std::optional<float> ThemedStackingDepth(const ThemeInheritance& theme, std::string_view documentName)
    {
        const auto setting = theme.GetSetting("Stacking", std::string(documentName));
        if (!setting)
            return StackingDepthForDocument(documentName);

        char* end = nullptr;
        const float depth = std::strtof(setting->value.c_str(), &end);
        if (end == setting->value.c_str() || *end != '\0' || !std::isfinite(depth))
        {
            g_ErrorReport.Write(L"> [RmlTheme] Bad [Stacking] depth '%hs' for '%hs'.\r\n", setting->value.c_str(),
                                std::string(documentName).c_str());
            return StackingDepthForDocument(documentName);
        }
        return depth;
    }

    namespace
    {
    std::optional<float> ActiveThemeStackingDepth(const std::string& documentName)
    {
        return ThemedStackingDepth(ActiveThemeInheritance(), documentName);
    }
    } // namespace

    void ApplyStackingDepth(Rml::ElementDocument* document, const std::string& documentName)
    {
        if (document == nullptr)
            return;

        const std::optional<float> depth = ActiveThemeStackingDepth(documentName);
        if (!depth)
        {
            g_ErrorReport.Write(L"> [RmlTheme] No stacking depth for '%hs'.\r\n", documentName.c_str());
            return;
        }
        document->SetProperty(Rml::PropertyId::ZIndex, Rml::Property(*depth, Rml::Unit::NUMBER));
    }

    void ApplyDocumentScene(Rml::ElementDocument* document, const std::string& documentName)
    {
        if (document == nullptr)
            return;
        if (SceneForDocument(documentName) == DocumentScene::Main)
            document->SetAttribute(MainSceneDocumentAttribute, true);
        const std::optional<float> mainDepth = ActiveThemeStackingDepth(documentName);
        if (const std::optional<float> otherDepth = StackingDepthOutsideMainScene(documentName); otherDepth && mainDepth)
        {
            document->SetAttribute(MainSceneDepthAttribute, *mainDepth);
            document->SetAttribute(OtherSceneDepthAttribute, *otherDepth);
        }
    }

    void ApplySceneStackingDepths()
    {
        const char* attribute = SceneFlag == MAIN_SCENE ? MainSceneDepthAttribute : OtherSceneDepthAttribute;
        for (int contextIndex = 0; contextIndex < Rml::GetNumContexts(); ++contextIndex)
        {
            Rml::Context* context = Rml::GetContext(contextIndex);
            for (int documentIndex = 0; documentIndex < context->GetNumDocuments(); ++documentIndex)
            {
                Rml::ElementDocument* document = context->GetDocument(documentIndex);
                if (!document->HasAttribute(attribute))
                    continue;
                const float depth = document->GetAttribute<float>(attribute, 0.f);
                const Rml::Property* current = document->GetLocalProperty(Rml::PropertyId::ZIndex);
                if (current == nullptr || current->Get<float>() != depth)
                    document->SetProperty(Rml::PropertyId::ZIndex, Rml::Property(depth, Rml::Unit::NUMBER));
            }
        }
    }

    void SuspendMainSceneDocumentsOutsideMainScene()
    {
        if (SceneFlag == MAIN_SCENE)
            return;

        ForEachMainSceneDocument(
            [](Rml::ElementDocument* document)
            {
                if (document->GetLocalProperty(Rml::PropertyId::Display) == nullptr)
                    document->SetProperty(Rml::PropertyId::Display, Rml::Property(Rml::Style::Display::None));
            });
        s_mainSceneDocumentsSuspended = true;
    }

    void ResumeMainSceneDocuments()
    {
        if (!s_mainSceneDocumentsSuspended)
            return;

        s_mainSceneDocumentsSuspended = false;
        ForEachMainSceneDocument([](Rml::ElementDocument* document)
                                 { document->RemoveProperty(Rml::PropertyId::Display); });
    }

    namespace
    {
        struct ThemeReloadEntry
        {
            const void* owner;
            ThemeReloadRegistry::Callback callback;
            ThemeReloadRegistry::Document document;
        };

        // Never destroyed: an owner destroyed at exit after it (a static window) still unregisters.
        // In registration order, which owners without a document keep on a theme switch.
        std::vector<ThemeReloadEntry>& Registry()
        {
            static auto* registry = new std::vector<ThemeReloadEntry>();
            return *registry;
        }

        std::vector<ThemeReloadEntry>::iterator FindThemeReloadEntry(const void* owner)
        {
            auto& registry = Registry();
            return std::find_if(registry.begin(), registry.end(),
                                [owner](const ThemeReloadEntry& entry) { return entry.owner == owner; });
        }

        // Where `document` sits among its context's documents, bottom first; -1 if it has none.
        int StackPosition(const ThemeReloadEntry& entry)
        {
            Rml::ElementDocument* document = entry.document ? entry.document() : nullptr;
            Rml::Context* context = document != nullptr ? document->GetContext() : nullptr;
            if (context == nullptr)
                return -1;
            for (int i = 0; i < context->GetNumDocuments(); ++i)
            {
                if (context->GetDocument(i) == document)
                    return i;
            }
            return -1;
        }

        // The registry, with the owners whose documents are loaded reordered among themselves from
        // the bottom of their stacks up.
        std::vector<ThemeReloadEntry> ReloadOrder()
        {
            std::vector<ThemeReloadEntry> entries = Registry();
            std::vector<size_t> slots;
            std::vector<std::pair<int, size_t>> stacked;
            for (size_t i = 0; i < entries.size(); ++i)
            {
                const int position = StackPosition(entries[i]);
                if (position < 0)
                    continue;
                slots.push_back(i);
                stacked.emplace_back(position, i);
            }
            std::stable_sort(stacked.begin(), stacked.end(),
                             [](const auto& a, const auto& b) { return a.first < b.first; });
            std::vector<ThemeReloadEntry> ordered = entries;
            for (size_t k = 0; k < slots.size(); ++k)
                ordered[slots[k]] = entries[stacked[k].second];
            return ordered;
        }

        struct AsyncReloadState
        {
            std::deque<const void*> pendingOwners;
            std::size_t visiblePendingCount = 0;
            std::size_t registeredCount = 0;
            std::size_t reloadedCount = 0;
            std::size_t visibleCount = 0;
            double maxDocMs = 0.0;
        };

        AsyncReloadState& AsyncReload()
        {
            static auto* state = new AsyncReloadState();
            return *state;
        }

        void BlurFocusedElement()
        {
            if (Rml::Context* context = RmlUiRuntime::Instance().IsCreated()
                    ? RmlUiRuntime::Instance().GetContext()
                    : nullptr)
            {
                if (Rml::Element* focused = context->GetFocusElement())
                    focused->Blur();
            }
        }

        void ReloadSingleThemeEntry(const ThemeReloadEntry& entry, std::size_t& reloadedCount,
                                    std::size_t& visibleCount, double& maxDocMs)
        {
            const auto tDoc = std::chrono::steady_clock::now();
            Rml::ElementDocument* beforeDoc = entry.document ? entry.document() : nullptr;
            const bool wasVisible = beforeDoc != nullptr && beforeDoc->IsVisible();
            if (entry.callback)
                entry.callback();
            const double docMs =
                std::chrono::duration<double, std::milli>(std::chrono::steady_clock::now() - tDoc).count();
            maxDocMs = std::max(maxDocMs, docMs);
            Rml::ElementDocument* afterDoc = entry.document ? entry.document() : nullptr;
            if (afterDoc != nullptr)
            {
                ++reloadedCount;
                if (wasVisible)
                    ++visibleCount;
                if (docMs >= 10.0)
                {
                    mu::log::Get("ui")->info("[AL-11] Reloaded '{}' (visible={}) in {:.1f} ms",
                                             afterDoc->GetTitle().c_str(), wasVisible, docMs);
                }
            }
        }
    }

    void ThemeReloadRegistry::Register(const void* owner, Callback callback, Document document)
    {
        const auto entry = FindThemeReloadEntry(owner);
        if (entry != Registry().end())
        {
            entry->callback = std::move(callback);
            entry->document = std::move(document);
        }
        else
            Registry().push_back({owner, std::move(callback), std::move(document)});
    }

    void ThemeReloadRegistry::Unregister(const void* owner)
    {
        auto& state = AsyncReload();
        auto& pending = state.pendingOwners;
        const std::size_t checkVisible = std::min(state.visiblePendingCount, pending.size());
        for (std::size_t i = 0; i < checkVisible; ++i)
        {
            if (pending[i] == owner)
                --state.visiblePendingCount;
        }
        pending.erase(std::remove(pending.begin(), pending.end(), owner), pending.end());
        const auto entry = FindThemeReloadEntry(owner);
        if (entry != Registry().end())
            Registry().erase(entry);
    }

    void ReloadAllThemedDocuments()
    {
        // Drop the focus before any document is unloaded. RmlUi clears Context::focus directly in
        // both UnloadDocument() and OnElementDetach() without dispatching Blur, so a focused
        // <input> is destroyed without its WidgetTextInput ever calling DeactivateKeyboard() --
        // and RmlUiSystemInterface's text-input latch then stays set with no field left to clear
        // it. CManager::UpdateKeyEvent() reads that latch to decide the whole UI is typing, so it
        // would skip every window from then on: no hotkeys, no Enter-to-chat, until a relaunch.
        // Blurring here goes through Context::Focus(), which does dispatch the event.
        //
        // This is also the right behaviour on its own terms: every document is about to be
        // rebuilt, so nothing should still be holding focus across the swap.
        AsyncReload().pendingOwners.clear();
        AsyncReload().visiblePendingCount = 0;
        BlurFocusedElement();

        // Copy first -- see this function's own header comment (RmlTheme.h) for why.
        // Copy first -- see this function's own header comment (RmlTheme.h) for why.
        // Re-check owner liveness against the live registry before invoking each callback so a
        // reload handler that closes/destroys another owner never triggers a use-after-free.
        const auto ordered = ReloadOrder();
        std::size_t reloadedCount = 0;
        std::size_t visibleCount = 0;
        double maxDocMs = 0.0;
        for (const ThemeReloadEntry& entry : ordered)
        {
            const auto live = FindThemeReloadEntry(entry.owner);
            if (live != Registry().end())
            {
                const ThemeReloadEntry liveCopy = *live;
                ReloadSingleThemeEntry(liveCopy, reloadedCount, visibleCount, maxDocMs);
            }
        }
        mu::log::Get("ui")->info("[AL-11] ReloadAllThemedDocuments: registered={}, reloaded={}, visible={}",
                                 ordered.size(), reloadedCount, visibleCount);
    }

    void BeginAsyncThemeReload()
    {
        BlurFocusedElement();
        const auto ordered = ReloadOrder();
        auto& state = AsyncReload();
        state.pendingOwners.clear();
        state.visiblePendingCount = 0;
        state.registeredCount = ordered.size();
        state.reloadedCount = 0;
        state.visibleCount = 0;
        state.maxDocMs = 0.0;

        // Visible documents go first so the active screen adopts the theme right away while
        // hidden documents rebuild incrementally over subsequent frames.
        for (const ThemeReloadEntry& entry : ordered)
        {
            Rml::ElementDocument* doc = entry.document ? entry.document() : nullptr;
            if (doc != nullptr && doc->IsVisible())
            {
                state.pendingOwners.push_back(entry.owner);
                ++state.visiblePendingCount;
            }
        }
        for (const ThemeReloadEntry& entry : ordered)
        {
            Rml::ElementDocument* doc = entry.document ? entry.document() : nullptr;
            if (doc == nullptr || !doc->IsVisible())
                state.pendingOwners.push_back(entry.owner);
        }
    }

    bool StepPendingThemeReload(double budgetMs)
    {
        auto& state = AsyncReload();
        if (state.pendingOwners.empty())
            return false;

        const auto stepStart = std::chrono::steady_clock::now();
        while (!state.pendingOwners.empty())
        {
            const void* owner = state.pendingOwners.front();
            state.pendingOwners.pop_front();
            if (state.visiblePendingCount > 0)
                --state.visiblePendingCount;
            if (const auto found = FindThemeReloadEntry(owner); found != Registry().end())
            {
                const ThemeReloadEntry entryCopy = *found;
                ReloadSingleThemeEntry(entryCopy, state.reloadedCount, state.visibleCount, state.maxDocMs);
            }
            const double elapsedMs =
                std::chrono::duration<double, std::milli>(std::chrono::steady_clock::now() - stepStart).count();
            if (elapsedMs >= budgetMs)
                break;
        }
        if (state.pendingOwners.empty())
        {
            mu::log::Get("ui")->info(
                "[AL-11] AsyncThemeReload complete: registered={}, reloaded={}, visible={}, max_doc_ms={:.1f} ms",
                state.registeredCount, state.reloadedCount, state.visibleCount, state.maxDocMs);
            return false;
        }
        return true;
    }

    bool HasPendingThemeReload()
    {
        return !AsyncReload().pendingOwners.empty();
    }

    bool HasPendingVisibleThemeReload()
    {
        return AsyncReload().visiblePendingCount > 0;
    }

    void ApplySelectedFontFamily(const std::string& family)
    {
        SetSelectedFontFamily(family);
        Rml::Factory::ClearStyleSheetCache();
        ReloadAllThemedDocuments();
    }
}

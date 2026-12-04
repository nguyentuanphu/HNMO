#include "stdafx.h"
#include "UI/RmlBridge/S9ThemeLayout.h"

#include "GameLogic/SeasonNine/S9FrameLayout.h"
#include "GameLogic/SeasonNine/S9InterfaceImporter.h"
#include "UI/RmlBridge/RmlTheme.h"

#include <RmlUi/Core/Context.h>
#include <RmlUi/Core/Element.h>
#include <RmlUi/Core/ElementDocument.h>
#include <RmlUi/Core/Factory.h>
#include <RmlUi/Core/StyleSheetContainer.h>

#include <algorithm>
#include <cmath>
#include <fstream>
#include <map>
#include <set>
#include <sstream>
#include <unordered_map>

namespace UI::RmlBridge
{
namespace
{
using GameLogic::SeasonNine::S9ArtPiece;
using GameLogic::SeasonNine::S9FrameLayout;
using GameLogic::SeasonNine::S9Rect;

constexpr const char* S9Theme = "s9";

struct BundleCache
{
    bool checked = false;
    std::optional<std::filesystem::path> dir;
    std::string reason;
    std::map<std::string, std::optional<S9FrameLayout>> frames;
};

BundleCache& Cache()
{
    static BundleCache cache;
    return cache;
}

// Each problem once per session: a document reloads on every theme switch.
void ReportOnce(const std::string& message)
{
    static std::set<std::string> reported;
    if (reported.insert(message).second)
        g_ErrorReport.Write(L"> [S9Layout] %hs\r\n", message.c_str());
}

struct DocumentFrame
{
    std::string frame;   // "InventoryFrame"
    std::string root;    // "g_mcInventory"
    std::string element; // "panel"
    bool dp = false;     // lengths in dp (a HUD document) instead of px (a slot-placed #panel)
};

std::optional<std::string> ThemeValue(const std::string& section, const std::string& key)
{
    for (const auto& [name, value] : GetActiveThemeSection(section))
        if (name == key)
            return value;
    return std::nullopt;
}

std::optional<DocumentFrame> FrameFor(const std::string& documentName)
{
    if (GetActiveThemeName() != S9Theme)
        return std::nullopt;
    const auto value = ThemeValue("S9Documents", documentName);
    if (!value)
        return std::nullopt;
    std::istringstream words(*value);
    std::string target, flag;
    DocumentFrame frame;
    words >> target >> frame.element >> flag;
    const size_t colon = target.find(':');
    if (colon == std::string::npos || frame.element.empty())
    {
        ReportOnce("Bad [S9Documents] entry for '" + documentName + "': '" + *value + "'.");
        return std::nullopt;
    }
    frame.frame = target.substr(0, colon);
    frame.root = target.substr(colon + 1);
    frame.dp = flag == "dp";
    return frame;
}

const S9FrameLayout* LoadFrame(const std::string& frameId)
{
    BundleCache& cache = Cache();
    if (const auto found = cache.frames.find(frameId); found != cache.frames.end())
        return found->second ? &*found->second : nullptr;

    std::optional<S9FrameLayout>& slot = cache.frames[frameId];
    std::string reason;
    const auto bundle = ActiveS9BundleDir(&reason);
    if (!bundle)
    {
        ReportOnce("No S9 bundle for frame '" + frameId + "': " + reason + ".");
        return nullptr;
    }
    const auto path = *bundle / "gfx" / (frameId + ".json");
    std::ifstream file(path, std::ios::binary);
    if (!file)
    {
        ReportOnce("The S9 bundle has no " + path.generic_string() + "; using the inherited layout.");
        return nullptr;
    }
    std::ostringstream text;
    text << file.rdbuf();
    std::string error;
    slot = S9FrameLayout::Parse(text.str(), &error);
    if (!slot)
        ReportOnce("Cannot read " + path.generic_string() + " (" + error + "); using the inherited layout.");
    return slot ? &*slot : nullptr;
}

std::string Number(float value)
{
    std::ostringstream out;
    out.precision(6);
    out << std::fixed << value;
    std::string text = out.str();
    while (!text.empty() && text.back() == '0')
        text.pop_back();
    if (!text.empty() && text.back() == '.')
        text.pop_back();
    return text.empty() ? "0" : text;
}

void SetBox(Rml::Element* element, const S9Rect& rect, float originX, float originY, const char* unit, bool size)
{
    element->SetProperty("position", "absolute");
    element->SetProperty("left", Number(rect.x - originX) + unit);
    element->SetProperty("top", Number(rect.y - originY) + unit);
    element->SetProperty("right", "auto");
    element->SetProperty("bottom", "auto");
    element->SetProperty("margin", "0px");
    if (size && rect.hasSize)
    {
        element->SetProperty("width", Number(rect.width) + unit);
        element->SetProperty("height", Number(rect.height) + unit);
    }
}

// The decorator that draws piece `id` (its sprite sheet comes from ArtStyleSheet).
std::string ArtDecorator(const S9ArtPiece& piece, size_t index)
{
    const std::string id = std::to_string(index);
    return piece.nineSlice ? "ninepatch(s9art-o-" + id + ", s9art-i-" + id + ")" : "image(s9art-o-" + id + ")";
}

bool SameRect(const S9Rect& a, const S9Rect& b)
{
    return std::abs(a.x - b.x) < 0.5f && std::abs(a.y - b.y) < 0.5f && std::abs(a.width - b.width) < 0.5f &&
           std::abs(a.height - b.height) < 0.5f;
}

// The art layer's sprites, one sheet per piece, and a class per piece that draws it; `extra` rules after.
std::string ArtStyleSheet(const std::vector<S9ArtPiece>& pieces, float resolution, const std::string& extra = {})
{
    std::ostringstream rcss;
    for (size_t i = 0; i < pieces.size(); ++i)
    {
        const S9ArtPiece& piece = pieces[i];
        const std::string id = std::to_string(i);
        rcss << "@spritesheet s9art-sheet-" << id << " { src: \"s9tex://" << piece.png << "\"; resolution: "
             << Number(resolution) << "x; s9art-o-" << id << ": 0px 0px " << piece.imageWidth << "px "
             << piece.imageHeight << "px; ";
        if (piece.nineSlice)
        {
            const float innerW = std::max(1.f, piece.imageWidth - piece.insetLeft - piece.insetRight);
            const float innerH = std::max(1.f, piece.imageHeight - piece.insetTop - piece.insetBottom);
            rcss << "s9art-i-" << id << ": " << Number(piece.insetLeft) << "px " << Number(piece.insetTop) << "px "
                 << Number(innerW) << "px " << Number(innerH) << "px; ";
        }
        rcss << "}\n.s9art-" << id << " { decorator: " << ArtDecorator(piece, i) << "; }\n";
    }
    rcss << extra;
    return rcss.str();
}

Rml::Element* FindTarget(Rml::Element* frame, const std::string& key)
{
    if (key.empty())
        return nullptr;
    if (key.front() == '.')
        return frame->QuerySelector(key);
    return frame->GetOwnerDocument()->GetElementById(key);
}

} // namespace

std::optional<std::filesystem::path> ActiveS9BundleDir(std::string* reason)
{
    BundleCache& cache = Cache();
    if (!cache.checked)
    {
        cache.checked = true;
        cache.dir = GameLogic::SeasonNine::FindActiveS9BundleDir({}, "s9", &cache.reason);
    }
    if (reason != nullptr)
        *reason = cache.reason;
    return cache.dir;
}

void ResetS9BundleCache()
{
    Cache() = {};
}

bool HasS9Layout(const std::string& documentName)
{
    return FrameFor(documentName).has_value();
}

void ApplyS9Layout(Rml::ElementDocument* document, const std::string& documentName)
{
    if (document == nullptr)
        return;
    const auto config = FrameFor(documentName);
    if (!config)
        return;
    const S9FrameLayout* layout = LoadFrame(config->frame);
    if (layout == nullptr)
        return;
    Rml::Element* frame = document->GetElementById(config->element);
    const auto rootRect = layout->Find(config->root);
    if (frame == nullptr || !rootRect || !rootRect->hasSize)
    {
        ReportOnce("'" + documentName + "': no #" + config->element + " or no frame '" + config->frame + ":" +
                   config->root + "'; using the inherited layout.");
        return;
    }

    const char* unit = config->dp ? "dp" : "px";
    frame->SetClass("s9-frame", true);
    frame->SetProperty("width", Number(rootRect->width) + unit);
    frame->SetProperty("height", Number(rootRect->height) + unit);

    // The anchors, and which of them are buttons: a sprite with "up" and "over"/"down" frames.
    struct Anchor
    {
        Rml::Element* target = nullptr;
        S9Rect rect;
        std::map<std::string, std::vector<S9ArtPiece>> states;
    };
    std::vector<Anchor> anchors;
    std::set<std::string> hidden;
    if (const auto names = ThemeValue("S9Hidden", documentName))
    {
        std::istringstream words(*names);
        for (std::string name; words >> name;)
            hidden.insert(name);
    }
    for (const auto& [key, spec] : GetActiveThemeSection("S9Anchors " + documentName))
    {
        Rml::Element* target = FindTarget(frame, key);
        const auto rect = layout->FindAnchor(config->root, spec);
        if (target == nullptr || !rect)
        {
            ReportOnce("'" + documentName + "': anchor '" + key + "=" + spec + "' has no " +
                       (target == nullptr ? "element" : "frame element") + "; it keeps the inherited place.");
            continue;
        }
        Anchor anchor{target, *rect, {}};
        const std::string leaf = spec.substr(spec.find_last_of('/') + 1);
        if (spec.find('+') == std::string::npos && !leaf.empty() && leaf.front() != '@' && rect->hasSize)
        {
            auto states = layout->States(config->root + "/" + spec, {"up", "over", "down"});
            if (states.count("up") != 0 && !states["up"].empty() && (states.count("over") != 0 || states.count("down") != 0))
            {
                // Missing looks fall back: over to up, down to over.
                if (states.count("over") == 0)
                    states["over"] = states["up"];
                if (states.count("down") == 0)
                    states["down"] = states["over"];
                anchor.states = std::move(states);
                hidden.insert(leaf); // drawn by the button itself, not by the frame's art layer
            }
        }
        anchors.push_back(std::move(anchor));
    }

    // The art: every bitmap of the frame's first frame, behind the document's own elements, then each
    // button's looks. One style sheet numbers them all.
    std::vector<S9ArtPiece> pieces = layout->Art(config->root, hidden);
    const size_t backgroundCount = pieces.size();
    // A button whose every look is one bitmap over its whole box takes its looks as its own decorator
    // (.s9btn-N, under its text); any other draws them as children (.s9-state-*).
    std::string buttonRules;
    std::vector<bool> decorated(anchors.size(), false);
    for (size_t a = 0; a < anchors.size(); ++a)
    {
        const Anchor& anchor = anchors[a];
        std::map<std::string, size_t> first;
        bool fits = !anchor.states.empty();
        for (const auto& [state, looks] : anchor.states)
        {
            first[state] = pieces.size();
            fits = fits && looks.size() == 1 && SameRect(looks.front().rect, anchor.rect);
            pieces.insert(pieces.end(), looks.begin(), looks.end());
        }
        if (!fits)
            continue;
        decorated[a] = true;
        const std::string selector = ".s9-frame .s9-button.s9btn-" + std::to_string(a);
        buttonRules += selector + " { decorator: " + ArtDecorator(pieces[first["up"]], first["up"]) + "; }\n";
        buttonRules += selector + ":hover { decorator: " + ArtDecorator(pieces[first["over"]], first["over"]) + "; }\n";
        buttonRules += selector + ":active { decorator: " + ArtDecorator(pieces[first["down"]], first["down"]) + "; }\n";
    }
    if (!pieces.empty())
    {
        // Nine-slice edges keep one image pixel per layout unit: a px document's units are dp/ratio.
        const float dpRatio = document->GetContext() != nullptr ? document->GetContext()->GetDensityIndependentPixelRatio()
                                                                 : 1.f;
        const float resolution = config->dp ? 1.f : std::max(0.01f, dpRatio);
        if (const auto art = Rml::Factory::InstanceStyleSheetString(ArtStyleSheet(pieces, resolution, buttonRules)))
        {
            const Rml::StyleSheetContainer* own = document->GetStyleSheetContainer();
            document->SetStyleSheetContainer(own != nullptr ? own->CombineStyleSheetContainer(*art) : art);
        }
        Rml::Element* first = frame->GetFirstChild();
        for (size_t i = 0; i < backgroundCount; ++i)
        {
            Rml::ElementPtr piece = document->CreateElement("div");
            piece->SetClassNames("s9-art s9art-" + std::to_string(i));
            SetBox(piece.get(), pieces[i].rect, rootRect->x, rootRect->y, unit, true);
            frame->InsertBefore(std::move(piece), first);
        }
    }

    // The anchors, each relative to its nearest anchored ancestor (or the frame).
    std::unordered_map<Rml::Element*, S9Rect> anchored;
    for (const Anchor& anchor : anchors)
        anchored[anchor.target] = anchor.rect;
    size_t pieceIndex = backgroundCount;
    for (size_t a = 0; a < anchors.size(); ++a)
    {
        const Anchor& anchor = anchors[a];
        S9Rect origin = *rootRect;
        for (Rml::Element* parent = anchor.target->GetParentNode(); parent != nullptr && parent != frame;
             parent = parent->GetParentNode())
        {
            if (const auto it = anchored.find(parent); it != anchored.end())
            {
                origin = it->second;
                break;
            }
        }
        SetBox(anchor.target, anchor.rect, origin.x, origin.y, unit, true);
        anchor.target->SetClass("s9-anchored", true);
        if (anchor.states.empty())
            continue;
        anchor.target->SetClass("s9-button", true);
        if (decorated[a])
        {
            anchor.target->SetClass("s9btn-" + std::to_string(a), true);
            for (const auto& [state, looks] : anchor.states)
                pieceIndex += looks.size();
            continue;
        }
        // The button's looks inside it, behind its own content; s9_frames.rcss shows one per state.
        Rml::Element* first = anchor.target->GetFirstChild();
        for (const auto& [state, looks] : anchor.states)
            for (const S9ArtPiece& look : looks)
            {
                Rml::ElementPtr piece = document->CreateElement("div");
                piece->SetClassNames("s9-art s9-state s9-state-" + state + " s9art-" + std::to_string(pieceIndex++));
                SetBox(piece.get(), look.rect, anchor.rect.x, anchor.rect.y, unit, true);
                anchor.target->InsertBefore(std::move(piece), first);
            }
    }

}

std::optional<UI::Placement::PlacementParticipant::Box> S9SlotBox(std::string_view slot, float screenWidth,
                                                                  float screenHeight)
{
    if (GetActiveThemeName() != S9Theme)
        return std::nullopt;
    const auto documentName = ThemeValue("S9Slots", std::string(slot));
    if (!documentName)
        return std::nullopt;
    const auto config = FrameFor(*documentName);
    const S9FrameLayout* layout = config ? LoadFrame(config->frame) : nullptr;
    const auto rootRect = layout != nullptr ? layout->Find(config->root) : std::nullopt;
    if (!rootRect || !rootRect->hasSize)
        return std::nullopt;
    const auto map = GameLogic::SeasonNine::MapCanvasToScreen(layout->Canvas(), screenWidth, screenHeight);
    const S9Rect screen = GameLogic::SeasonNine::ToScreen(*rootRect, map);
    return UI::Placement::PlacementParticipant::Box{screen.x, screen.y, screen.width, screen.height, map.scale};
}
} // namespace UI::RmlBridge

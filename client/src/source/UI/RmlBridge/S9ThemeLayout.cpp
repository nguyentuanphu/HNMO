#include "stdafx.h"
#include "UI/RmlBridge/S9ThemeLayout.h"

#include "Data/SeasonData/SeasonDataRoot.h"
#include "GameLogic/SeasonNine/S9FrameLayout.h"
#include "GameLogic/SeasonNine/S9InterfaceImporter.h"
#include "UI/RmlBridge/RmlTheme.h"

#include <RmlUi/Core/ComputedValues.h>
#include <RmlUi/Core/Context.h>
#include <RmlUi/Core/Element.h>
#include <RmlUi/Core/ElementDocument.h>
#include <RmlUi/Core/ElementText.h>
#include <RmlUi/Core/ElementUtilities.h>
#include <RmlUi/Core/Factory.h>
#include <RmlUi/Core/StyleSheetContainer.h>

#include <algorithm>
#include <cctype>
#include <cmath>
#include <cstdint>
#include <cstdio>
#include <map>
#include <mutex>
#include <set>
#include <sstream>
#include <unordered_map>
#include <vector>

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

std::mutex& CacheMutex()
{
    static std::mutex mutex;
    return mutex;
}

// Each problem once per session: a document reloads on every theme switch.
void ReportOnce(const std::string& message)
{
    static std::set<std::string> reported;
    if (reported.insert(message).second)
        g_ErrorReport.Write(L"> [S9Layout] %hs\r\n", message.c_str());
}

using DocumentFrame = S9DocumentEntry;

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
    auto frame = ParseS9DocumentEntry(*value);
    if (!frame)
        ReportOnce("Bad [S9Documents] entry for '" + documentName + "': '" + *value + "'.");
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
    std::vector<std::uint8_t> bytes;
    std::string readError;
    if (!Data::SeasonData::ReadPakOrDiskBytes(path.wstring(), bytes, &readError))
    {
        ReportOnce("The S9 bundle has no " + path.generic_string() + "; using the inherited layout.");
        return nullptr;
    }
    std::string error;
    const std::string json(reinterpret_cast<const char*>(bytes.data()), bytes.size());
    slot = S9FrameLayout::Parse(json, &error);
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

// A layout length unit: its name, and how many of it one S9 canvas unit is.
struct Unit
{
    const char* name = "px";
    float scale = 1.f;
};

// `value` S9 canvas units, in the unit.
std::string Length(float value, const Unit& unit)
{
    return Number(value * unit.scale) + unit.name;
}

void SetBox(Rml::Element* element, const S9Rect& rect, float originX, float originY, const Unit& unit, bool size)
{
    using GameLogic::SeasonNine::SnapToHalfPixel;
    element->SetProperty("position", "absolute");
    element->SetProperty("left", Length(SnapToHalfPixel(rect.x - originX), unit));
    element->SetProperty("top", Length(SnapToHalfPixel(rect.y - originY), unit));
    element->SetProperty("right", "auto");
    element->SetProperty("bottom", "auto");
    element->SetProperty("margin", "0px");
    if (size && rect.hasSize)
    {
        element->SetProperty("width", Length(SnapToHalfPixel(rect.width), unit));
        element->SetProperty("height", Length(SnapToHalfPixel(rect.height), unit));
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
             << Number(resolution) << "x; s9art-o-" << id << ": " << piece.imageX << "px " << piece.imageY << "px "
             << piece.imageWidth << "px " << piece.imageHeight << "px; ";
        if (piece.nineSlice)
        {
            const float innerW = std::max(1.f, piece.imageWidth - piece.insetLeft - piece.insetRight);
            const float innerH = std::max(1.f, piece.imageHeight - piece.insetTop - piece.insetBottom);
            rcss << "s9art-i-" << id << ": " << Number(piece.imageX + piece.insetLeft) << "px "
                 << Number(piece.imageY + piece.insetTop) << "px " << Number(innerW) << "px " << Number(innerH) << "px; ";
        }
        rcss << "}\n.s9art-" << id << " { decorator: " << ArtDecorator(piece, i) << "; }\n";
    }
    rcss << extra;
    return rcss.str();
}

// "<id>", ".<class>" (the first under the frame), or "<id> <selector>" (the first match inside #id).
Rml::Element* FindTarget(Rml::Element* frame, const std::string& key)
{
    if (key.empty())
        return nullptr;
    if (key.front() == '.')
        return frame->QuerySelector(key);
    if (const size_t space = key.find(' '); space != std::string::npos)
    {
        Rml::Element* scope = frame->GetOwnerDocument()->GetElementById(key.substr(0, space));
        return scope != nullptr ? scope->QuerySelector(key.substr(space + 1)) : nullptr;
    }
    return frame->GetOwnerDocument()->GetElementById(key);
}

// A one-line text set in an S9 text field, shrunk to the field when wider (FitS9Texts).
struct FitTarget
{
    Rml::ObserverPtr<Rml::Element> element;
    float fieldSize = 0.f; // the field's font size, in S9 canvas units
    std::string unit;
    float scale = 1.f; // `unit`s per S9 canvas unit
    std::string text; // what it was last fitted for
    float room = -1.f;
    // The one-line look a button's words had before they were broken into two lines (BreakIntoTwoLines).
    std::vector<std::pair<Rml::PropertyId, Rml::Property>> oneLine;
};

std::vector<FitTarget>& FitTargets()
{
    static std::vector<FitTarget> targets;
    return targets;
}

// S9 buttons whose words the S9 script wrote at run time ([S9Captions]): they show their tooltip's.
struct CaptionTarget
{
    Rml::ObserverPtr<Rml::Element> element;
    std::string hint; // the tooltip it was last set from
};

std::vector<CaptionTarget>& CaptionTargets()
{
    static std::vector<CaptionTarget> targets;
    return targets;
}

// A caption longer than this doesn't fit a button on one line at a readable size.
constexpr size_t LongestOneLineCaption = 12;

// A tooltip's words as a button's caption: its first line, without the hotkey in brackets at its end.
std::string CaptionFromHint(std::string hint)
{
    if (const size_t line = hint.find('\n'); line != std::string::npos)
        hint.erase(line);
    while (!hint.empty() && (hint.back() == ' ' || hint.back() == '\r'))
        hint.pop_back();
    if (!hint.empty() && (hint.back() == ')' || hint.back() == ']'))
    {
        const char open = hint.back() == ')' ? '(' : '[';
        if (const size_t at = hint.rfind(open); at != std::string::npos && at > 0 && hint.size() - at <= 8)
            hint.erase(at);
    }
    while (!hint.empty() && hint.back() == ' ')
        hint.pop_back();
    // "Open personal store": on the button itself its name is enough, and stays readable.
    for (const std::string_view verb : {"Open ", "M\xE1\xBB\x9F "})
    {
        if (hint.size() <= LongestOneLineCaption || !hint.starts_with(verb))
            continue;
        hint.erase(0, verb.size());
        if (hint.front() >= 'a' && hint.front() <= 'z')
            hint.front() -= 'a' - 'A';
        break;
    }
    // "Warehouse Lock/Unlock" / "Khóa/Mở khóa kho": inside the Vault, the button stays on one line.
    if (hint == "Warehouse Lock/Unlock")
        hint = "Lock/Unlock";
    else if (hint == "Kh\xC3\xB3" "a/M\xE1\xBB\x9F kh\xC3\xB3" "a kho")
        hint = "Kh\xC3\xB3" "a/M\xE1\xBB\x9F kh\xC3\xB3" "a";
    std::string escaped;
    for (const char c : hint)
        escaped += c == '<' ? "&lt;" : c == '>' ? "&gt;" : c == '&' ? "&amp;" : std::string(1, c);
    return escaped;
}

// A long caption's two lines, split at the space nearest to its middle.
std::optional<std::pair<std::string, std::string>> CaptionLines(const std::string& text)
{
    if (text.size() <= LongestOneLineCaption)
        return std::nullopt;
    const size_t middle = text.size() / 2;
    const size_t before = text.rfind(' ', middle);
    const size_t after = text.find(' ', middle);
    if (before == std::string::npos && after == std::string::npos)
        return std::nullopt;
    const bool first = after == std::string::npos || (before != std::string::npos && middle - before <= after - middle);
    const size_t split = first ? before : after;
    return std::pair{text.substr(0, split), text.substr(split + 1)};
}

// Two lines share the button's height, in one size at which the longer one fits its width. Returns whether the
// button could be measured: on its first frames it may have no box or no font yet.
bool SetTwoLineCaption(Rml::Element* button, const std::pair<std::string, std::string>& lines)
{
    const float height = button->GetBox().GetSize(Rml::BoxArea::Padding).y;
    // The field's own side margins were for one line in the middle; two short lines may use the button's width.
    constexpr float SideGap = 0.04f;
    const float buttonWidth = button->GetBox().GetSize(Rml::BoxArea::Padding).x;
    const float room = buttonWidth * (1.f - 2.f * SideGap);
    const float currentPx = button->GetComputedValues().font_size();
    const float width = static_cast<float>(std::max(Rml::ElementUtilities::GetStringWidth(button, lines.first),
                                                    Rml::ElementUtilities::GetStringWidth(button, lines.second)));
    if (height <= 0.f || room <= 0.f || width <= 0.f)
        return false;

    // The field's own top margin was for one line.
    button->SetProperty("box-sizing", "border-box");
    button->SetProperty("height", Number(height) + "px");
    button->SetProperty("padding-top", Number(height * 0.08f) + "px");
    button->SetProperty("padding-bottom", "0px");
    button->SetProperty("padding-left", Number(buttonWidth * SideGap) + "px");
    button->SetProperty("padding-right", Number(buttonWidth * SideGap) + "px");
    button->SetProperty("font-size", Number(std::min(height * 0.38f, currentPx * room / width)) + "px");
    const std::string line = "<span style=\"display: block; white-space: nowrap; line-height: " + Number(height * 0.42f) + "px;\">";
    button->SetInnerRML(line + lines.first + "</span>" + line + lines.second + "</span>");
    return true;
}

// Words are not drawn smaller than this share of their field's size when a second line has room.
constexpr float SmallestOneLineShare = 0.75f;

// Breaks a centred button label which is too long for its field into two lines in the button's height; it keeps its
// own words, so a data binding goes on writing them. Returns whether that gives larger words than `oneLinePx`.
bool BreakIntoTwoLines(Rml::Element* element, FitTarget& target, const std::string& text, float oneLinePx)
{
    const auto lines = CaptionLines(text);
    const auto& values = element->GetComputedValues();
    const Rml::Vector2f box = element->GetBox().GetSize(Rml::BoxArea::Padding);
    if (!lines || values.text_align() != Rml::Style::TextAlign::Center)
        return false;
    constexpr float SideGap = 0.04f;
    const float width = static_cast<float>(std::max(Rml::ElementUtilities::GetStringWidth(element, lines->first),
                                                    Rml::ElementUtilities::GetStringWidth(element, lines->second)));
    const float sizePx = std::min(box.y * 0.38f, values.font_size() * box.x * (1.f - 2.f * SideGap) / std::max(width, 1.f));
    if (sizePx <= oneLinePx * 1.1f)
        return false;

    for (const Rml::PropertyId id : {Rml::PropertyId::Height, Rml::PropertyId::PaddingTop, Rml::PropertyId::PaddingLeft,
                                     Rml::PropertyId::PaddingRight, Rml::PropertyId::LineHeight, Rml::PropertyId::WhiteSpace})
    {
        if (const Rml::Property* own = element->GetLocalProperty(id))
            target.oneLine.emplace_back(id, *own);
    }
    element->SetProperty("height", Number(box.y) + "px");
    element->SetProperty("padding-top", Number(box.y * 0.08f) + "px");
    element->SetProperty("padding-left", Number(box.x * SideGap) + "px");
    element->SetProperty("padding-right", Number(box.x * SideGap) + "px");
    element->SetProperty("line-height", Number(box.y * 0.42f) + "px");
    element->SetProperty("white-space", "normal");
    element->SetProperty("font-size", Number(sizePx) + "px");
    return true;
}

// The Flash player's gap between a text field's box and its words, on each side.
constexpr float TextGutter = 2.f;

// An element anchored on a text field (or a button with one) sets its words as the field does: the
// field's font size, alignment and margins, from the field's own box inside the element's.
void SetTextStyle(Rml::Element* element, const S9Rect& rect, const GameLogic::SeasonNine::S9TextStyle& text,
                  const Unit& unit)
{
    const S9Rect& box = text.box;
    const float top = std::max(0.f, box.y - rect.y) + TextGutter;
    const float left = std::max(0.f, box.x - rect.x) + TextGutter + text.leftMargin;
    const float right = std::max(0.f, rect.x + rect.width - box.x - box.width) + TextGutter + text.rightMargin;
    element->SetClass("s9-text", true);
    element->SetProperty("box-sizing", "border-box");
    element->SetProperty("padding-top", Length(top, unit));
    element->SetProperty("padding-left", Length(left, unit));
    element->SetProperty("padding-right", Length(right, unit));
    element->SetProperty("padding-bottom", "0px");
    if (text.fontHeight > 0.f)
    {
        element->SetProperty("font-size", Length(text.fontHeight, unit));
        // Arial's line in the Flash player: about 1.15 of its size, plus the field's own leading.
        element->SetProperty("line-height", Length(std::round(text.fontHeight * 1.15f + text.leading), unit));
    }
    static constexpr const char* Align[] = {"left", "right", "center", "justify"};
    element->SetProperty("text-align", Align[std::clamp(text.align, 0, 3)]);
    if (!text.multiline)
    {
        element->SetProperty("white-space", "nowrap");
        // HNMO's words can be longer than the S9 script's: FitS9Texts shrinks them to the field.
        if (text.fontHeight > 0.f)
            FitTargets().push_back({element->GetObserverPtr(), text.fontHeight, unit.name, unit.scale, {}, -1.f, {}});
    }
}

// A piece inside a gauge's fill element, held at the gauge's start: its bottom for a vertical fill
// (which shrinks towards the bottom), its left for a horizontal one.
void SetGaugeBox(Rml::Element* element, const S9Rect& rect, const S9Rect& gauge, bool vertical, const Unit& unit)
{
    element->SetProperty("position", "absolute");
    element->SetProperty("left", Length(rect.x - gauge.x, unit));
    element->SetProperty("right", "auto");
    element->SetProperty("margin", "0px");
    element->SetProperty("width", Length(rect.width, unit));
    element->SetProperty("height", Length(rect.height, unit));
    if (vertical)
    {
        element->SetProperty("top", "auto");
        element->SetProperty("bottom", Length(gauge.y + gauge.height - rect.y - rect.height, unit));
    }
    else
    {
        element->SetProperty("top", Length(rect.y - gauge.y, unit));
        element->SetProperty("bottom", "auto");
    }
}
} // namespace

std::optional<S9DocumentEntry> ParseS9DocumentEntry(std::string_view value)
{
    std::istringstream words{std::string(value)};
    std::string target, flag;
    S9DocumentEntry entry;
    words >> target >> entry.element >> flag;
    const size_t colon = target.find(':');
    if (colon == std::string::npos || colon == 0 || colon + 1 == target.size() || entry.element.empty())
        return std::nullopt;
    entry.frame = target.substr(0, colon);
    entry.root = target.substr(colon + 1);
    entry.dp = flag == "dp" || flag == "canvasdp";
    if (flag == "canvasdp")
        entry.scale = 480.f / 768.f;
    return entry;
}

std::string S9Length(float canvasUnits, const S9DocumentEntry& entry)
{
    return Length(canvasUnits, Unit{entry.dp ? "dp" : "px", entry.scale});
}

std::optional<std::filesystem::path> ActiveS9BundleDir(std::string* reason)
{
    std::lock_guard<std::mutex> lock(CacheMutex());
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

void SetValidatedS9BundleDir(std::optional<std::filesystem::path> dir, std::string reason)
{
    std::lock_guard<std::mutex> lock(CacheMutex());
    BundleCache& cache = Cache();
    cache.checked = true;
    cache.dir = std::move(dir);
    cache.reason = std::move(reason);
    cache.frames.clear();
}

void ResetS9BundleCache()
{
    std::lock_guard<std::mutex> lock(CacheMutex());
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

    const Unit unit{config->dp ? "dp" : "px", config->scale};
    // A tooltip's box follows its text (RmlTooltip.cpp sets width from measured lines and leaves
    // height auto), and RmlTooltip indexes #tooltip_panel's children directly against its lines.
    const bool dynamicBox = (documentName == "tooltip.rml");
    frame->SetClass("s9-frame", true);
    frame->SetClass("s9w-" + documentName.substr(0, documentName.find('.')), true);
    // Its text no longer takes the native size ([S9Static] "*="): it is drawn at the frame's scale.
    frame->SetClass("s9-canvas-text", ThemeValue("S9Static " + documentName, "*").has_value());
    if (!dynamicBox)
    {
        frame->SetProperty("width", Length(rootRect->width, unit));
        frame->SetProperty("height", Length(rootRect->height, unit));
    }

    // The anchors, and which of them are buttons: a sprite with "up" and "over"/"down" frames.
    struct Anchor
    {
        Rml::Element* target = nullptr;
        S9Rect rect;
        std::map<std::string, std::vector<S9ArtPiece>> states;
        std::optional<GameLogic::SeasonNine::S9TextStyle> text; // a text field's words, or a button's
    };
    std::vector<Anchor> anchors;
    std::set<std::string> hidden;
    if (const auto names = ThemeValue("S9Hidden", documentName))
    {
        std::istringstream words(*names);
        for (std::string name; words >> name;)
            hidden.insert(name);
    }
    std::optional<std::set<std::string>> keptCssAnchors;
    if (const auto keep = ThemeValue("S9CssOwned", documentName))
    {
        keptCssAnchors.emplace();
        std::istringstream words(*keep);
        for (std::string name; words >> name;)
            keptCssAnchors->insert(name);
    }
    for (const auto& [key, value] : GetActiveThemeSection("S9Anchors " + documentName))
    {
        if (keptCssAnchors && keptCssAnchors->count(key) == 0)
        {
            // Hide single-target GFx buttons/shapes that CSS now draws cleanly.
            if (value.find('+') == std::string::npos)
            {
                const std::string leaf = value.substr(value.find_last_of('/') + 1);
                if (!leaf.empty() && leaf.front() != '@')
                    hidden.insert(leaf);
            }
            continue;
        }
        // "<spec>#<line>/<lines>": one line of a several-line text field, as a box of its own.
        const std::string spec = value.substr(0, value.find('#'));
        int line = -1, lines = 0;
        if (const size_t hash = value.find('#'); hash != std::string::npos &&
            std::sscanf(value.c_str() + hash + 1, "%d/%d", &line, &lines) != 2)
            line = -1;
        Rml::Element* target = FindTarget(frame, key);
        auto rect = layout->FindAnchor(config->root, spec);
        if (target == nullptr || !rect)
        {
            ReportOnce("'" + documentName + "': anchor '" + key + "=" + value + "' has no " +
                       (target == nullptr ? "element" : "frame element") + "; it keeps the inherited place.");
            continue;
        }
        Anchor anchor{target, *rect, {}, std::nullopt};
        // Words set as the (first) text field sets them; over several parts (a label and the box
        // beside it), across them all.
        if (rect->hasSize && !spec.empty())
        {
            anchor.text = layout->TextStyle(S9FrameLayout::AnchorPath(config->root, spec.substr(0, spec.find('+'))));
            if (anchor.text && spec.find('+') != std::string::npos)
                anchor.text->box = *rect;
            if (anchor.text && line >= 0 && line < lines)
            {
                anchor.text = GameLogic::SeasonNine::TextLine(*anchor.text, line, lines, TextGutter);
                anchor.rect = anchor.text->box;
            }
        }
        const std::string leaf = spec.substr(spec.find_last_of('/') + 1);
        if (spec.find('+') == std::string::npos && !leaf.empty() && leaf.front() != '@' && rect->hasSize)
        {
            auto states = layout->States(S9FrameLayout::AnchorPath(config->root, spec),
                                         {"up", "over", "down", "selected_up", "selected_over", "selected_down"});
            if (states.count("up") != 0 && !states["up"].empty() && (states.count("over") != 0 || states.count("down") != 0))
            {
                // Missing looks fall back: over to up, down to over (and the same for the selected looks).
                for (const char* prefix : {"", "selected_"})
                {
                    const std::string up = std::string(prefix) + "up", over = std::string(prefix) + "over",
                                      down = std::string(prefix) + "down";
                    if (states.count(up) == 0 || states[up].empty())
                    {
                        states.erase(over);
                        states.erase(down);
                        states.erase(up);
                        continue;
                    }
                    if (states.count(over) == 0)
                        states[over] = states[up];
                    if (states.count(down) == 0)
                        states[down] = states[over];
                }
                anchor.states = std::move(states);
                hidden.insert(leaf); // drawn by the button itself, not by the frame's art layer
            }
        }
        anchors.push_back(std::move(anchor));
    }

    // The gauges: their fill element (bound to the hero's fraction) clips the full gauge art.
    struct Gauge
    {
        Rml::Element* fill = nullptr;
        S9Rect rect;
        GameLogic::SeasonNine::S9FrameLayout::GaugeArt art;
        bool vertical = true;
        // Fills shown instead while the fill element has a class ("poisoned=pbHPToxic").
        std::vector<std::pair<std::string, std::vector<S9ArtPiece>>> alternates;
    };
    std::vector<Gauge> gauges;
    for (const auto& [key, value] : GetActiveThemeSection("S9Gauges " + documentName))
    {
        std::istringstream words(value);
        std::string spec, direction;
        words >> spec >> direction;
        std::vector<std::pair<std::string, std::vector<S9ArtPiece>>> alternates;
        for (std::string word; words >> word;)
        {
            const size_t equals = word.find('=');
            const auto other = equals == std::string::npos ? std::nullopt
                                                            : layout->Gauge(S9FrameLayout::AnchorPath(config->root, word.substr(equals + 1)));
            if (!other || equals == 0)
            {
                ReportOnce("'" + documentName + "': gauge '" + key + "' has no alternate '" + word + "'.");
                continue;
            }
            alternates.emplace_back(word.substr(0, equals), other->fill);
        }
        Rml::Element* fill = FindTarget(frame, key);
        const std::string path = S9FrameLayout::AnchorPath(config->root, spec);
        const auto rect = layout->Find(path);
        auto art = layout->Gauge(path);
        const std::string leaf = spec.substr(spec.find_last_of('/') + 1);
        if (fill == nullptr || !rect || !rect->hasSize || !art || fill->GetParentNode() == nullptr || leaf.empty() ||
            leaf.front() == '@')
        {
            ReportOnce("'" + documentName + "': gauge '" + key + "=" + value + "' has no " +
                       (fill == nullptr ? "element" : "progress bar in the frame") + "; it keeps the frame's art.");
            continue;
        }
        gauges.push_back({fill, *rect, std::move(*art), direction != "right", std::move(alternates)});
        hidden.insert(leaf); // drawn by the gauge, not by the frame's art layer
    }

    // [S9Art <document>] <element>=<path>: that part of the frame drawn inside an anchored element, as
    // its last children, so it shows and hides with it (the skill list over the main bar) instead of
    // in the frame's art layer. A path starting with '/' may lie beside the root.
    struct Part
    {
        Rml::Element* target = nullptr;
        S9Rect origin;
        std::vector<S9ArtPiece> art;
    };
    std::vector<Part> parts;
    for (const auto& [key, spec] : GetActiveThemeSection("S9Art " + documentName))
    {
        if (keptCssAnchors && keptCssAnchors->count(key) == 0)
            continue;
        Rml::Element* target = FindTarget(frame, key);
        const auto anchor = std::find_if(anchors.begin(), anchors.end(),
                                         [target](const Anchor& a) { return a.target == target; });
        // Several '+'-separated paths: their art together, in that order.
        std::vector<std::string> paths;
        for (size_t start = 0; start <= spec.size();)
        {
            const size_t plus = spec.find('+', start);
            const std::string path = spec.substr(start, plus == std::string::npos ? std::string::npos : plus - start);
            if (!path.empty())
                paths.push_back(path);
            if (plus == std::string::npos)
                break;
            start = plus + 1;
        }
        std::vector<S9ArtPiece> art;
        for (const std::string& path : paths)
        {
            auto pieces = layout->Art(S9FrameLayout::AnchorPath(config->root, path), hidden);
            art.insert(art.end(), pieces.begin(), pieces.end());
        }
        if (target == nullptr || anchor == anchors.end() || art.empty())
        {
            ReportOnce("'" + documentName + "': art '" + key + "=" + spec + "' has no " +
                       (target == nullptr ? "element" : anchor == anchors.end() ? "anchor" : "bitmaps") + ".");
            continue;
        }
        parts.push_back({target, anchor->rect, std::move(art)});
        for (const std::string& path : paths)
            if (path.front() != '/')
                hidden.insert(path); // drawn in the element, not the art layer (Art() takes it as a path)
    }

    // [S9Front <document>] <path>=<element>: a part of the frame the player draws in front of what the
    // element shows (the bar's orb housings over the orbs, the EXP cover over its bar), drawn right after
    // that element instead of in the art layer behind everything.
    struct Front
    {
        Rml::Element* after = nullptr;
        std::vector<S9ArtPiece> art;
        std::string zIndex; // its stacking among the frame's parts, when the elements around it have one
    };
    std::vector<Front> fronts;
    std::set<std::string> frontKeys; // a later child with its own front entry keeps its own place
    for (const auto& [path, value] : GetActiveThemeSection("S9Front " + documentName))
        frontKeys.insert(path);
    for (const auto& [path, value] : GetActiveThemeSection("S9Front " + documentName))
    {
        std::istringstream words(value);
        std::string id, zIndex;
        words >> id >> zIndex;
        Rml::Element* after = FindTarget(frame, id);
        // "<child>+": that child of the root and every one the player draws after it, which lie over it
        // too (the slots' letters, the skill set's marks), less what the document draws itself.
        std::vector<std::string> paths;
        if (!path.empty() && path.back() == '+')
        {
            const std::string first = path.substr(0, path.size() - 1);
            bool from = false;
            for (const std::string& child : layout->ChildPaths(config->root))
            {
                from = from || child == first;
                if (from && hidden.count(child) == 0 && (child == first || frontKeys.count(child) == 0))
                    paths.push_back(child);
            }
        }
        else
            paths.push_back(path);
        std::vector<S9ArtPiece> art;
        for (const std::string& part : paths)
        {
            auto pieces = layout->Art(S9FrameLayout::AnchorPath(config->root, part), hidden);
            art.insert(art.end(), pieces.begin(), pieces.end());
        }
        if (after == nullptr || after->GetParentNode() != frame || art.empty())
        {
            ReportOnce("'" + documentName + "': front '" + path + "=" + value + "' has no " +
                       (after == nullptr || after->GetParentNode() != frame ? "element at the frame's top" : "bitmaps") +
                       ".");
            continue;
        }
        fronts.push_back({after, std::move(art), zIndex});
        for (const std::string& part : paths)
            hidden.insert(part); // drawn after the element, not in the art layer (Art() takes it as a path)
    }

    // The art: every bitmap of the frame's first frame, behind the document's own elements, then each
    // button's looks, each gauge's, each part's and each front's. One style sheet numbers them all.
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
        // By its id too, where it has one: the inherited themes style the close button as #btn_exit, which would win.
        const Rml::String& id = anchor.target->GetId();
        const std::string selector =
            ".s9-frame " + (id.empty() ? std::string() : "#" + id) + ".s9-button.s9btn-" + std::to_string(a);
        buttonRules += selector + " { decorator: " + ArtDecorator(pieces[first["up"]], first["up"]) + "; }\n";
        buttonRules += selector + ":hover { decorator: " + ArtDecorator(pieces[first["over"]], first["over"]) + "; }\n";
        buttonRules += selector + ":active { decorator: " + ArtDecorator(pieces[first["down"]], first["down"]) + "; }\n";
        // A toggle the document marks .on (the chat's lit filter buttons) shows its selected looks.
        if (first.count("selected_up") != 0)
        {
            buttonRules += selector + ".on { decorator: " +
                           ArtDecorator(pieces[first["selected_up"]], first["selected_up"]) + "; }\n";
            buttonRules += selector + ".on:hover { decorator: " +
                           ArtDecorator(pieces[first["selected_over"]], first["selected_over"]) + "; }\n";
            buttonRules += selector + ".on:active { decorator: " +
                           ArtDecorator(pieces[first["selected_down"]], first["selected_down"]) + "; }\n";
        }
    }
    for (const Gauge& gauge : gauges)
    {
        for (const auto* part : {&gauge.art.back, &gauge.art.fill, &gauge.art.front})
            pieces.insert(pieces.end(), part->begin(), part->end());
        for (const auto& [state, fill] : gauge.alternates)
        {
            pieces.insert(pieces.end(), fill.begin(), fill.end());
            // Shown, instead of the gauge's own fill, while the fill element has the class.
            buttonRules += ".s9-frame .s9-gauge .s9-gauge-alt-" + state + " { display: none; }\n";
            buttonRules += ".s9-frame .s9-gauge." + state + " .s9-gauge-main { display: none; }\n";
            buttonRules += ".s9-frame .s9-gauge." + state + " .s9-gauge-alt-" + state + " { display: block; }\n";
        }
    }
    for (const Part& part : parts)
        pieces.insert(pieces.end(), part.art.begin(), part.art.end());
    for (const Front& front : fronts)
        pieces.insert(pieces.end(), front.art.begin(), front.art.end());
    if (!pieces.empty())
    {
        // Nine-slice edges keep one image pixel per layout unit: a px document's units are dp/ratio.
        const float dpRatio = document->GetContext() != nullptr ? document->GetContext()->GetDensityIndependentPixelRatio()
                                                                 : 1.f;
        const float resolution = config->dp ? 1.f / config->scale : std::max(0.01f, dpRatio);
        if (const auto art = Rml::Factory::InstanceStyleSheetString(ArtStyleSheet(pieces, resolution, buttonRules)))
        {
            const Rml::StyleSheetContainer* own = document->GetStyleSheetContainer();
            document->SetStyleSheetContainer(own != nullptr ? own->CombineStyleSheetContainer(*art) : art);
        }
        if (!dynamicBox)
        {
            Rml::Element* first = frame->GetFirstChild();
            for (size_t i = 0; i < backgroundCount; ++i)
            {
                Rml::ElementPtr piece = document->CreateElement("div");
                piece->SetClassNames("s9-art s9art-" + std::to_string(i));
                SetBox(piece.get(), pieces[i].rect, rootRect->x, rootRect->y, unit, true);
                frame->InsertBefore(std::move(piece), first);
            }
        }
    }

    // [S9Captions <document>] <element>=: S9 buttons whose words the S9 script wrote at run time show
    // their tooltip's words (FitS9Texts), instead of modern's glyph.
    for (const auto& [key, unused] : GetActiveThemeSection("S9Captions " + documentName))
    {
        if (Rml::Element* button = FindTarget(frame, key))
        {
            button->SetClass("s9-caption", true);
            CaptionTargets().push_back({button->GetObserverPtr(), {}});
        }
        else
            ReportOnce("'" + documentName + "': caption '" + key + "' has no element.");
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
        if (anchor.text)
            SetTextStyle(anchor.target, anchor.rect, *anchor.text, unit);
        if (anchor.states.empty())
            continue;
        anchor.target->SetClass("s9-button", true);
        anchor.target->SetClass("s9-toggle", anchor.states.count("selected_up") != 0);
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

    // Each gauge: its empty look behind the fill element, the full art inside it, held at the start the
    // fill grows from, and what lies over the fill after it. The fill element's parent is the gauge's
    // anchored box ([S9Anchors] puts it on the same progress bar).
    for (const Gauge& gauge : gauges)
    {
        Rml::Element* box = gauge.fill->GetParentNode();
        Rml::Element* first = box->GetFirstChild();
        auto add = [&](Rml::Element* parent, Rml::Element* before, const S9ArtPiece& look, bool held,
                       const std::string& extra = {}) {
            Rml::ElementPtr piece = document->CreateElement("div");
            piece->SetClassNames("s9-art s9art-" + std::to_string(pieceIndex++) + extra);
            if (held)
                SetGaugeBox(piece.get(), look.rect, gauge.rect, gauge.vertical, unit);
            else
                SetBox(piece.get(), look.rect, gauge.rect.x, gauge.rect.y, unit, true);
            parent->InsertBefore(std::move(piece), before);
        };
        for (const S9ArtPiece& look : gauge.art.back)
            add(box, first, look, false);
        gauge.fill->SetClass("s9-gauge", true);
        gauge.fill->SetClass(gauge.vertical ? "s9-gauge-vertical" : "s9-gauge-horizontal", true);
        Rml::Element* fillFirst = gauge.fill->GetFirstChild();
        for (const S9ArtPiece& look : gauge.art.fill)
            add(gauge.fill, fillFirst, look, true, " s9-gauge-main");
        Rml::Element* afterFill = gauge.fill->GetNextSibling();
        for (const S9ArtPiece& look : gauge.art.front)
            add(box, afterFill, look, false);
        for (const auto& [state, fill] : gauge.alternates)
            for (const S9ArtPiece& look : fill)
                add(gauge.fill, fillFirst, look, true, " s9-gauge-alt-" + state);
    }

    // Each part: its bitmaps as the element's last children, from the element's anchor.
    for (const Part& part : parts)
        for (const S9ArtPiece& look : part.art)
        {
            Rml::ElementPtr piece = document->CreateElement("div");
            piece->SetClassNames("s9-art s9-part s9art-" + std::to_string(pieceIndex++));
            SetBox(piece.get(), look.rect, part.origin.x, part.origin.y, unit, true);
            part.target->AppendChild(std::move(piece));
        }

    // Each front: right after its element, at the frame's top, in the player's back-to-front order.
    for (const Front& front : fronts)
    {
        // After any front already drawn after the same element: the fronts keep their order.
        Rml::Element* before = front.after->GetNextSibling();
        while (before != nullptr && before->IsClassSet("s9-front"))
            before = before->GetNextSibling();
        for (const S9ArtPiece& look : front.art)
        {
            Rml::ElementPtr piece = document->CreateElement("div");
            piece->SetClassNames("s9-art s9-front s9art-" + std::to_string(pieceIndex++));
            SetBox(piece.get(), look.rect, rootRect->x, rootRect->y, unit, true);
            if (!front.zIndex.empty())
                piece->SetProperty("z-index", front.zIndex);
            front.after->GetParentNode()->InsertBefore(std::move(piece), before);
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

namespace UI::RmlBridge
{
bool S9ItemsFitTheirBoxes()
{
    if (GetActiveThemeName() != S9Theme)
        return false;
    const auto value = ThemeValue("S9Items", "fittoboxes"); // keys are read lower-cased
    return value && *value == "1";
}

std::string StripElementAttribute(std::string markup, std::string_view id, std::string_view attribute)
{
    const std::string idText = "id=\"" + std::string(id) + "\"";
    const size_t at = markup.find(idText);
    if (at == std::string::npos)
        return markup;
    const size_t open = markup.rfind('<', at);
    const size_t close = markup.find('>', at);
    if (open == std::string::npos || close == std::string::npos)
        return markup;
    const std::string name = " " + std::string(attribute) + "=\"";
    const size_t start = markup.find(name, open);
    if (start == std::string::npos || start > close)
        return markup;
    const size_t end = markup.find('"', start + name.size());
    if (end == std::string::npos || end > close)
        return markup;
    markup.erase(start, end + 1 - start);
    return markup;
}

std::string StripAttributeEverywhere(std::string markup, std::string_view attribute)
{
    const std::string name = std::string(attribute) + "=\"";
    size_t at = 0;
    while ((at = markup.find(name, at)) != std::string::npos)
    {
        // The whole name only: preceded by white space, inside a tag.
        const size_t open = markup.rfind('<', at);
        const size_t closed = markup.rfind('>', at);
        const bool inTag = open != std::string::npos && (closed == std::string::npos || closed < open);
        const size_t end = markup.find('"', at + name.size());
        if (!inTag || end == std::string::npos || std::isspace(static_cast<unsigned char>(markup[at - 1])) == 0)
        {
            at += name.size();
            continue;
        }
        markup.erase(at, end + 1 - at);
    }
    return markup;
}

std::string PrepareS9Markup(const std::string& documentName, std::string markup)
{
    if (GetActiveThemeName() != S9Theme)
        return markup;
    for (const auto& [id, attributes] : GetActiveThemeSection("S9Static " + documentName))
    {
        std::istringstream words(attributes);
        for (std::string attribute; words >> attribute;)
            markup = id == "*" ? StripAttributeEverywhere(std::move(markup), attribute)
                               : StripElementAttribute(std::move(markup), id, attribute);
    }
    return markup;
}

void FitS9Texts(Rml::Context* context)
{
    // Captions first, so they are fitted in the same pass.
    auto& captions = CaptionTargets();
    captions.erase(std::remove_if(captions.begin(), captions.end(), [](const auto& c) { return !c.element; }),
                   captions.end());
    for (auto& caption : captions)
    {
        Rml::Element* element = caption.element.get();
        if (element->GetContext() != context)
            continue;
        // Only a button whose looks are its own decorator: one with art children keeps them.
        if (element->QuerySelector(".s9-art") != nullptr)
            continue;
        const Rml::String hint = element->GetAttribute<Rml::String>("data-hint", "");
        if (hint == caption.hint)
            continue;
        // A hidden window's button still has the box of its document, not the S9 frame's.
        if (!element->IsVisible(true))
            continue;
        caption.hint = hint;
        const std::string text = CaptionFromHint(hint);
        if (text.empty())
            continue;
        const auto lines = CaptionLines(text);
        const float oneLineShare = element->GetBox().GetSize(Rml::BoxArea::Content).x /
                                   static_cast<float>(std::max(Rml::ElementUtilities::GetStringWidth(element, text), 1));
        if (!lines || (element->GetFontFaceHandle() != 0 && oneLineShare >= SmallestOneLineShare))
            element->SetInnerRML(text);
        else if (!SetTwoLineCaption(element, *lines))
            caption.hint.clear(); // again next frame
    }

    auto& targets = FitTargets();
    if (targets.empty() || context == nullptr)
        return;
    targets.erase(std::remove_if(targets.begin(), targets.end(), [](const FitTarget& t) { return !t.element; }),
                  targets.end());
    const float dpRatio = context->GetDensityIndependentPixelRatio();
    for (FitTarget& target : targets)
    {
        Rml::Element* element = target.element.get();
        if (element->GetContext() != context || !element->IsVisible(true))
            continue;
        // Its words: its text children only (an element holding other elements is not fitted).
        std::string text;
        bool plain = true;
        for (int i = 0; i < element->GetNumChildren(); ++i)
        {
            Rml::Element* child = element->GetChild(i);
            if (auto* words = rmlui_dynamic_cast<Rml::ElementText*>(child))
                text += words->GetText();
            else if (child->IsVisible())
                plain = false;
        }
        const float room = element->GetBox().GetSize(Rml::BoxArea::Content).x;
        if (!plain || text.empty() || room <= 0.f || (text == target.text && std::abs(room - target.room) < 0.5f))
            continue;
        if (!target.oneLine.empty())
        {
            // Two lines are only for the words they were made for: back to one, measured again next frame.
            if (text == target.text)
                continue;
            for (const auto& [id, value] : target.oneLine)
                element->SetProperty(id, value);
            target.oneLine.clear();
            target.text.clear();
            continue;
        }
        target.text = text;
        target.room = room;
        // In the document's own units: a px document (a window) is scaled as a whole, so its 7 px floor
        // is 7 px, while a dp document's lengths grow with the dp ratio.
        const float unitPx = (target.unit == "dp" ? dpRatio : 1.f) * target.scale;
        const float fieldPx = target.fieldSize * unitPx;
        const float currentPx = element->GetComputedValues().font_size();
        const float width = static_cast<float>(Rml::ElementUtilities::GetStringWidth(element, text));
        if (width <= 0.f)
        {
            // No font face yet (its first frame): measure again next frame.
            target.text.clear();
            continue;
        }
        const float fitted = GameLogic::SeasonNine::FitTextFontSize(fieldPx, currentPx, width, room, 7.f * unitPx);
        if (fitted < fieldPx * SmallestOneLineShare && BreakIntoTwoLines(element, target, text, fitted))
            continue;
        if (std::abs(fitted - currentPx) > 0.25f)
            element->SetProperty("font-size", Number(fitted) + "px");
    }
}
} // namespace UI::RmlBridge

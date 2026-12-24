#pragma once

#include "UI/Placement/PlacementParticipant.h"

#include <filesystem>
#include <optional>
#include <string>
#include <string_view>

namespace Rml
{
class Context;
class ElementDocument;
}

// The Season 9 theme's frames, drawn and placed from the imported S9 interface bundle
// (GameLogic/SeasonNine/S9FrameLayout.h). themes/s9/theme.ini says which documents follow which
// frame, as data:
//
//   [S9Documents]  <document>=<Frame>:<root path> <frame element id> [dp|canvasdp]
//   [S9Slots]      <workspace slot>=<document>
//   [S9Anchors <document>]  <element id or .class>=<path under the root>[+<path>...]
//
// A document with a frame gets the frame's first-frame bitmaps as an art layer (.s9-art, behind its
// own elements) and its anchored elements at the frame's rectangles. A slot with a frame is placed
// where the canvas puts the frame on the screen. Anything missing (no bundle, no frame JSON, an
// unknown path) leaves the inherited theme's layout as it is, logged once.
namespace UI::RmlBridge
{
// The active S9 bundle, validated once until ResetS9BundleCache(); `reason` says why there is none.
std::optional<std::filesystem::path> ActiveS9BundleDir(std::string* reason = nullptr);
// Records a bundle directory already validated on a background worker so the render thread does not re-hash it.
void SetValidatedS9BundleDir(std::optional<std::filesystem::path> dir, std::string reason = {});
// Forgets the validated bundle and the frames read from it (a theme switch, a new import).
void ResetS9BundleCache();

// One [S9Documents] value: the frame, the root path in it, the document's frame element, and the unit
// its lengths are set in: px, dp, or "canvasdp" (dp at the S9 windows' size, one canvas unit 480 / 768
// dp, as the S9 canvas is 768 high where the 640 x 480 screen the dp ratio scales is 480).
struct S9DocumentEntry
{
    std::string frame;   // "InventoryFrame"
    std::string root;    // "g_mcInventory"
    std::string element; // "panel"
    bool dp = false;     // lengths in dp (a HUD document) instead of px (a slot-placed #panel)
    float scale = 1.f;   // layout units per S9 canvas unit
};
// `value` read as an [S9Documents] entry; nothing when it has no "Frame:root" or no element.
std::optional<S9DocumentEntry> ParseS9DocumentEntry(std::string_view value);
// `canvasUnits` S9 canvas units as an RCSS length in the entry's unit, e.g. "25dp".
std::string S9Length(float canvasUnits, const S9DocumentEntry& entry);

// Whether the active theme lays `documentName` out from an S9 frame.
bool HasS9Layout(const std::string& documentName);
// Draws and anchors `document` from its S9 frame, if the active theme gives it one.
void ApplyS9Layout(Rml::ElementDocument* document, const std::string& documentName);
// Where the active theme's S9 frame puts the window of workspace slot `slot`, in screen pixels, with
// the canvas-to-screen scale; nothing when the slot has no frame or the frame is unavailable.
std::optional<UI::Placement::PlacementParticipant::Box> S9SlotBox(std::string_view slot, float screenWidth,
                                                                  float screenHeight);
// Shrinks a one-line text set in an S9 text field (ApplyS9Layout) to its field's width when it is wider
// at the field's font size, as the S9 script's short words never were. Call after the context updates.
void FitS9Texts(Rml::Context* context);

// Whether the active theme keeps every item model inside its box, an equipped item in its slot and a grid
// item in its w x h cells, as the S9 interface does ([S9Items] FitToBoxes=1; RenderItem3DInBox).
bool S9ItemsFitTheirBoxes();

// The document's markup before it loads, less what the active theme's [S9Static <document>] takes out:
// <element id>=<attribute> drops that attribute from that element's tag (a binding that would undo the
// S9 look, e.g. modern's crossfade of the class and server names, which S9 shows side by side). "*" for the
// id drops it from every tag: a window whose texts leave the native size and follow the frame's scale.
std::string PrepareS9Markup(const std::string& documentName, std::string markup);
// `markup` with `attribute` (and its quoted value) removed from the tag of the element whose id is `id`.
std::string StripElementAttribute(std::string markup, std::string_view id, std::string_view attribute);
// `markup` with `attribute` (and its quoted value) removed from every tag.
std::string StripAttributeEverywhere(std::string markup, std::string_view attribute);
} // namespace UI::RmlBridge

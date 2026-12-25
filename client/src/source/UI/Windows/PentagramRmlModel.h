#pragma once

#include <RmlUi/Core/Types.h>

#include <vector>

namespace mu::ui::window
{
// One of the five places of the worn pentagram.
struct PentagramPlaceUi
{
    int index = 0;
    bool open = false;     // the pentagram has this place
    bool occupied = false; // an errtel is in it
    int rank = 0;          // how many of its lights are on
    // With an item on the pointer over it: whether the place takes it.
    bool fits = false;
    bool refuses = false;
    Rml::String label;
    Rml::String action; // what a click does
    Rml::String hint;

    bool operator==(const PentagramPlaceUi&) const = default;
};

// An element as the wearer meets it.
struct PentagramElementUi
{
    int element = 0;
    Rml::String name;
    Rml::String attack;
    Rml::String defense;

    bool operator==(const PentagramElementUi&) const = default;
};

// A row of the mixes: an errtel's level up or rank up, or one of the NPC's mixes.
struct PentagramMixUi
{
    Rml::String label;
    int kind = 0; // PentagramCard::Kind
    int slot = 0;
    int index = 0;

    bool operator==(const PentagramMixUi&) const = default;
};

struct PentagramRmlModel
{
    float textPx = 0.f;
    Rml::String title;
    Rml::String statusNote;
    Rml::String exitTooltip;

    // The document's own words, in the player's language.
    Rml::String effectsLabel;
    Rml::String elementsLabel;
    Rml::String mixesLabel;
    Rml::String weakLabel;
    Rml::String ownLabel;
    Rml::String strongLabel;
    Rml::String chooseLabel;

    int tab = 0;
    bool ready = false; // the server's state is there
    bool hasWorn = false;
    bool hasMixes = false; // the server offers mixes at all
    Rml::String wornSummary;
    Rml::String middleAction;
    Rml::String middleHint;
    std::vector<PentagramPlaceUi> places = std::vector<PentagramPlaceUi>(5);
    std::vector<Rml::String> lines;
    std::vector<PentagramElementUi> elements;
    std::vector<PentagramMixUi> mixes;
};
} // namespace mu::ui::window

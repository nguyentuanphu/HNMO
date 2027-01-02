"""Run the rollout-2 diagnostic against real markup and translated resources.

This supplies presentation state without opening networked game windows. Fixed
event, shop notice and MU Helper layouts must pass geometry checks; remaining shop
title defects are reported.
"""

import argparse
import copy
import os
from pathlib import Path
import re
import subprocess
import xml.etree.ElementTree as ET


LOCALES = ("en", "de", "es", "pl", "ru", "vi")
THEMES = ("legacy", "modern", "classic", "s9")
WINDOWS = ("blood_castle_enter", "devil_square_enter", "my_shop",
           "purchase_shop", "mu_helper_config")


def resources(path):
    return {entry.attrib["name"]: entry.findtext("value", "")
            for entry in ET.parse(path).getroot().findall("data")}


def symbol_keys(header):
    return dict(re.findall(r"extern const wchar_t\* (\w+);\s*// ([^\r\n]*)", header))


def source_bindings(source, locale="en"):
    bindings = dict(re.findall(r'c\.Bind\("([\w_]+)", &model\.(\w+)\)', source))
    assignments = dict(re.findall(
        r'model\.(\w+) = [\w:]+\(I18N::Game::(\w+)\)', source))
    result = {name: assignments[member] for name, member in bindings.items()
              if member in assignments}
    for name, symbol in re.findall(
            r'syncWide\([^,]+, "([\w_]+)", I18N::Game::(\w+)\)', source):
        result[name] = symbol
    members = dict(re.findall(
        r'labels.RegisterMember\("([\w_]+)", &MuHelperConfigLabels::(\w+)\)', source))
    values = dict(re.findall(r'l\.(\w+) = Narrow\(I18N::Game::(\w+)\)', source))
    result.update({"labels." + name: values[member] for name, member in members.items()
                   if member in values})
    literal_values = {}
    for member, en_text, vi_text in re.findall(r'l\.(\w+) = Tx\("([^"]*)",\s*"([^"]*)"\)', source):
        literal_values[member] = vi_text if locale == "vi" else en_text
    for member, text in re.findall(r'l\.(\w+) = "([^"]*)"', source):
        literal_values[member] = text
    literals = {"labels." + name: literal_values[member] for name, member in members.items()
                if member in literal_values}
    return result, literals


def translation(symbol, keys, localized):
    key = keys[symbol]
    if key not in localized:
        raise ValueError(f"Missing translation: {key}")
    value = localized[key]
    if not value.strip():
        raise ValueError(f"Empty translation: {key}")
    return value


def event_state(window, source, bands, keys, localized):
    title = "MessengerOfArchangel" if window == "blood_castle_enter" else "DevilSquare"
    lines = re.search(r'const std::vector<std::wstring> lines = \{(.*?)\};', source, re.S)
    symbols = re.findall(r'I18N::Game::(\w+)', lines[1]) if lines else ["YourWillToHelpTheArchangel"]
    description = [translation(symbol, keys, localized) for symbol in symbols]
    blood = window == "blood_castle_enter"
    pattern = "CastleDLevelDD" if blood else "TheDSquareDDLevel"
    master = "CastleNoDMasterLevel" if blood else "SquareNoDMasterLevel"
    table = re.search(r'LevelBand ' + ("castle" if blood else "square") + r'\[\] = \{(.*)\};', bands)
    limits = re.findall(r'\{(\d+), (\d+)\}', table[1])
    count = 8 if blood else 7
    buttons = [translation(pattern, keys, localized) % (i + 1, int(limits[i][0]), int(limits[i][1]))
               for i in range(count - 1)]
    buttons.append(translation(master, keys, localized) % count)
    return {"title_text": translation(title, keys, localized)}, description, buttons


def expand_repeat(root, attribute, texts):
    for parent in root.iter():
        for element in list(parent):
            if element.attrib.get("data-for", "") != attribute:
                continue
            index = list(parent).index(element)
            parent.remove(element)
            for offset, text in enumerate(texts):
                clone = copy.deepcopy(element)
                clone.attrib.pop("data-for")
                target = clone if attribute == "line : lines" else clone.find("span")
                target.text = text
                target.set("data-audit-source", text)
                if attribute == "b, i : buttons" and offset == 1:
                    clone.set("class", clone.attrib.get("class", "") + " enabled")
                parent.insert(index + offset, clone)
            return
    raise ValueError(f"Missing repeated template: {attribute}")


def project_attributes(element):
    for name, value in list(element.attrib.items()):
        if name == "data-class-hidden":
            element.set("data-audit-hidden", value)
        elif name == "data-class-summoner":
            element.set("data-audit-summoner", "true")
        elif name == "data-style---text-px":
            element.set("data-audit-native-root", "true")
        elif name == "data-style-font-size":
            role = "bold" if "bold_text_px" in value else "normal"
            element.set("data-audit-font", role)
        if name.startswith("data-") and not name.startswith("data-audit-"):
            element.attrib.pop(name)


def project_markup(root, state):
    leftovers = {"labels.seconds": "s", "shop_owner_text": "Shop owner",
                 "title": "Personal Store", "c.count": "", "it.name": "",
                 "hunt_range": "0", "pick_range": "0",
                 "skill2_name": "Twisting Slash", "skill3_name": "Death Stab",
                 "status_text": "Stopped", "toggle_helper_label": "Start",
                 "hnmo.afk_summary_desc": "Shows a summary of your session when you return.",
                 "hnmo.anti_pk_desc": "Switches to a safe action when attacked by another player.",
                 "hnmo.auto_join_events_desc": "Enters supported events automatically when open.",
                 "hnmo.auto_reset_desc": "Resets automatically when reaching the target level.",
                 "hnmo.auto_stat_desc": "Splits new level-up points using the shares below.",
                 "hnmo.prefs_save_error": "",
                 "hnmo.stat_exp": "0", "hnmo.stat_kills": "0",
                 "hnmo.stat_time": "00:00:00", "hnmo.stat_trips": "0",
                 "hnmo.stat_zen": "0", "hnmo.target_priority_label": "Nearest",
                 "hnmo.spots_text": "0 / 8", "hnmo.tier_label": "Tier: Free (Standard only)",
                 "policy_flags.buffs_notice": "Buffs follow host server policy."}
    for element in root.iter():
        if element.text and "{{" in element.text:
            def _replace(match):
                key = match[1]
                if key not in state and key not in leftovers:
                    raise ValueError(f"Unpopulated text: {key}")
                return state.get(key, leftovers.get(key))
            element.text = re.sub(r'\{\{([\w.]+)\}\}', _replace, element.text)
            if "{{" in element.text:
                raise ValueError(f"Unrecognised template: {element.text}")
        if "data-value" in element.attrib:
            element.set("value", "10" if element.attrib["data-value"] != "item_name" else "")
        project_attributes(element)


def prepare_document(repo, theme, window, keys, localized, locale="en"):
    assets = repo / "src/bin/Data/Interface/RmlUi"
    themed = assets / "themes" / theme
    legacy = assets / "themes/legacy"
    path = themed / (window + ".rml")
    markup = (path if path.exists() else (legacy / (window + ".rml") if (legacy / (window + ".rml")).exists() else assets / (window + ".rml"))).read_text(encoding="utf-8")
    root = ET.fromstring(re.sub(r'<!--.*?-->', '', markup, flags=re.S))
    sources = {"blood_castle_enter": "Events/BloodCastleEnter.cpp",
               "devil_square_enter": "Events/EnterDevilSquare.cpp",
               "my_shop": "Inventory/MyShopInventory.cpp",
               "purchase_shop": "Inventory/PurchaseShopInventory.cpp",
               "mu_helper_config": "MuHelper/MuHelperConfigWindow.cpp"}
    source = (repo / "src/source/UI" / sources[window]).read_text(encoding="utf-8")
    bindings, literals = source_bindings(source, locale)
    state = {name: translation(symbol, keys, localized)
             for name, symbol in bindings.items()}
    state.update(literals)
    state.setdefault("title", translation("PersonalStore", keys, localized))
    if window.endswith("_enter"):
        bands = (repo / "src/source/GameLogic/Events/EventLevelBands.h").read_text(encoding="utf-8")
        state, description, buttons = event_state(window, source, bands, keys, localized)
        expand_repeat(root, "line : lines", description)
        expand_repeat(root, "b, i : buttons", buttons)
    project_markup(root, state)
    for link in root.findall("./head/link"):
        href = link.attrib["href"]
        p_theme = themed / href
        p_legacy = legacy / href
        resolved = p_theme if p_theme.exists() else (p_legacy if p_legacy.exists() else assets / href)
        link.set("href", resolved.as_posix())
    return ET.tostring(root, encoding="unicode")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--repo", type=Path, required=True)
    parser.add_argument("--generated", type=Path, required=True)
    parser.add_argument("--executable", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    args.repo = args.repo.resolve()
    args.output.mkdir(parents=True, exist_ok=True)
    keys = symbol_keys((args.generated / "I18N/Game.h").read_text(encoding="utf-8"))
    manifest = []
    english = resources(args.repo / "src/Localization/Game.en.resx")
    for locale in LOCALES:
        # ResxGen also falls back to English when a locale omits a resource key.
        localized = english | resources(args.repo / "src/Localization" / f"Game.{locale}.resx")
        for theme in THEMES:
            for window in WINDOWS:
                path = args.output / f"{theme}-{window}-{locale}.rml"
                path.write_text(prepare_document(args.repo, theme, window, keys, localized, locale), encoding="utf-8")
                manifest.append("\t".join((theme, window, locale, str(path.resolve()))))
    (args.output / "manifest.tsv").write_text("\n".join(manifest), encoding="utf-8")
    env = dict(os.environ, MU_RML_TEXT_LAYOUT_CASES=str(args.output.resolve()))
    return subprocess.call([str(args.executable.resolve())], env=env)


if __name__ == "__main__":
    raise SystemExit(main())

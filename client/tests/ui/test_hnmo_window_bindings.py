#!/usr/bin/env python3
"""Every name an HNMO window's document reads is bound by the window's C++ model.

RmlUi leaves a text with an unbound name out (or shows it raw) and only logs it, so a window can lose its title or its
gauge without any test noticing.
"""

import pathlib
import re
import sys
import unittest

ROOT = pathlib.Path(sys.argv.pop(1) if len(sys.argv) > 1 else pathlib.Path(__file__).resolve().parents[2])
DOCUMENTS = ROOT / "src/bin/Data/Interface/RmlUi"
SOURCES = ROOT / "src/source/UI/Hnmo"

# Buttons only the web game shows: the desktop model never sets the flag that reveals them.
WEB_ONLY = {
    "hnmo_community": {"cm_open_discord", "cm_open_zalo", "cm_share"},
}
WORDS = {"true", "false", "it_index"}


def document_names(text: str) -> set[str]:
    body = text[text.index("<body"):]
    expressions = re.findall(r"\{\{(.*?)\}\}", body)
    expressions += re.findall(r'data-(?:if|class-[\w-]+|value|attr-[\w-]+|style-[\w-]+|event-click)="([^"]*)"', body)
    loops = re.findall(r'data-for="(\w+) : ([\w.]+)"', body)
    expressions += [source for _, source in loops]
    names = {"title"} if 'template="hnmo_window"' in body else set()
    for expression in expressions:
        expression = re.sub(r"'[^']*'|&\w+;", " ", expression)
        names |= set(re.findall(r"(?<![\w.])[a-z_]\w*", expression))
    return names - {item for item, _ in loops} - WORDS


def bound_names() -> dict[str, set[str]]:
    """The document's name -> the names its window class binds."""
    result = {}
    for header in SOURCES.glob("*.h"):
        source = header.with_suffix(".cpp")
        if not source.exists():
            continue
        code = source.read_text(encoding="utf-8")
        for body in re.split(r"\nclass ", header.read_text(encoding="utf-8"))[1:]:
            window = re.match(r"\w+", body)[0]
            document = re.search(r"RmlUi/(\w+)\.rml", body)
            bind = re.search(rf"void {window}::BindModel.*?\n}}\n", code, re.S)
            if document and bind:
                result[document[1]] = set(re.findall(r'Bind(?:EventCallback)?\(\s*"(\w+)"', bind[0]))
    return result


class WindowKeys(unittest.TestCase):
    def test_a_letter_with_alt_or_shift_does_not_open_the_plain_letters_window(self):
        code = (ROOT / "src/source/UI/HUD/HotKey.cpp").read_text(encoding="utf-8")
        keys = code[code.index("CHotKey::UpdateKeyEvent()"):]
        bare = [line.strip() for line in keys.splitlines()
                if re.search(r"IsPress\('[A-Z]'\)", line) and "VK_MENU" not in line and "VK_CONTROL" not in line]
        self.assertEqual(bare, [])
        self.assertGreaterEqual(len(re.findall(r"PlainLetterPressed\('[A-Z]'\)", keys)), 15)


class HnmoWindowBindings(unittest.TestCase):
    def test_a_money_field_sends_its_own_name_with_the_typed_text(self):
        for document in ("market_window", "escrow_window"):
            text = (DOCUMENTS / f"{document}.rml").read_text(encoding="utf-8")
            fields = re.findall(r'data-value="(\w+)_input"([^>]*)', text)
            self.assertGreaterEqual(len(fields), 2)
            for name, rest in fields:
                with self.subTest(document=document, field=name):
                    self.assertRegex(rest, rf"data-event-change=\"\w+_typed\('{name}'\)\"")

    def test_a_money_windows_message_does_not_move_its_rows(self):
        for document in ("market_window", "escrow_window", "leftovers_window", "mount_chain_window", "jewel_bank_window"):
            with self.subTest(document=document):
                text = (DOCUMENTS / f"{document}.rml").read_text(encoding="utf-8")
                self.assertGreater(text.index("{{status_text}}"), text.rindex("data-for="))

    def test_every_name_is_bound(self):
        bound = bound_names()
        self.assertGreaterEqual(len(bound), 24)
        for document, names in sorted(bound.items()):
            with self.subTest(document=document):
                used = document_names((DOCUMENTS / f"{document}.rml").read_text(encoding="utf-8"))
                self.assertEqual(set(), used - names - WEB_ONLY.get(document, set()))


if __name__ == "__main__":
    unittest.main()

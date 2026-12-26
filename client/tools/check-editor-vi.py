#!/usr/bin/env python3
"""Validate Vietnamese editor catalogs, formatting tokens and hidden widget IDs."""
from pathlib import Path
import json
import re
import sys
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
CATALOGS = ROOT / 'src/Localization'
FORMAT = re.compile(r'%%|(?<![\d.%])%(?:\d+\$)?[-+ #0]*(?:\d+|\*)?(?:\.(?:\d+|\*))?(?:hh|ll|I(?:32|64)|[hljztL])?[diuoxXfFeEgGaAcCsSpn]|\{[^{}]+\}')
NUMBERS = re.compile(r'(?<![\w\d])[+-]\d+(?:[.,]\d+)?|\d+(?:[.,]\d+)?|%')


def read(path, allow_duplicates=False):
    values = {}
    for entry in ET.parse(path).getroot().findall('data'):
        key = entry.attrib['name']
        value = entry.findtext('value', '')
        if key in values and not allow_duplicates:
            raise ValueError(f'{path.name}: duplicate key {key!r}')
        # Match ResxGen's existing last-entry-wins behavior for neutral catalogs.
        values[key] = value
    return values


def is_format(match, text):
    token = match.group()
    # A sentence such as "100 % of" is a percentage, not a space-flag printf token.
    return token == '%%' or not (token.startswith('%') and re.search(r'\d[\d.,]*\s*$', text[:match.start()]))


def format_tokens(text):
    return [match.group() for match in FORMAT.finditer(text) if is_format(match, text)]


def number_tokens(text):
    masked = FORMAT.sub(lambda match: '' if is_format(match, text) else match.group(), text)
    return NUMBERS.findall(masked)


# The client compares what the player types, and the names in the map list, with these texts themselves.
COMPARED = {'Atlans', 'Icarus', 'Vulcanus'}
COMMAND = re.compile(r'/\w+(?: \w+)*')
# Words the client looks for in what a player types: gestures in a chat line, forbidden character names.
# A translation would switch the English word off.
TYPED_TEXT = [ROOT / 'src/source/UI/Chat/ChatInput.cpp', ROOT / 'src/source/Scenes/SceneCommon.cpp']
SEARCHED = re.compile(r'FindText\([^,()]+, I18N::Game::(\w+)')


def identifier(key):
    """The C++ name of a key (tools/ResxGen/Naming.cs, ToIdentifier)."""
    name = ''.join(word[0].upper() + word[1:] for word in re.findall(r'[A-Za-z0-9]+', key))
    return ('_' + name if name[:1].isdigit() else name)[:64]


# The dialog window (CSQuest::ShowDialogText): rows of this size, some for the text, one for an answer.
DEFINES = ROOT / 'src/source/Core/Globals/_define.h'


def rows(text, size):
    """The rows SeparateTextIntoLines (Core/Text/TextLineWrap.cpp) makes of a text without wide characters."""
    count, line = 1, ''
    for word in text.split(' '):
        if line and len(line) + 1 + len(word) > size:
            count, line = count + 1, word
        else:
            line = f'{line} {word}' if line else word
    return count


def check_dialog_rows(errors):
    source = DEFINES.read_text(encoding='utf-8', errors='ignore')
    row, text_rows, answer_rows = (
        int(re.search(rf'#define {name}\s+\(\s*(\d+)\)', source).group(1))
        for name in ['MAX_LENGTH_CMB', 'NUM_LINE_CMB', 'NUM_LINE_DA'])
    for catalog in sorted(CATALOGS.glob('Dialog.*.resx')):
        vietnamese = catalog.name == 'Dialog.vi.resx'
        for key, text in read(catalog).items():
            answer = key.startswith('Answer_')
            if not answer and not vietnamese:
                continue
            if rows(f'1) {text}' if answer else text, row - 1) > (answer_rows if answer else text_rows):
                errors.append(f'{catalog.name}: too long for the dialog window, its end would be cut: {key}')


def check_game_texts(errors):
    """The game's own texts are translated in part; what is translated must fit its English text."""
    total = 0
    searched = set()
    for source in TYPED_TEXT:
        names = SEARCHED.findall(source.read_text(encoding='utf-8', errors='ignore'))
        if not names:
            errors.append(f'{source.name}: no words found which the client searches for')
        searched.update(names)
    for group in ['Game', 'Dialog']:
        english = read(CATALOGS / f'{group}.en.resx', allow_duplicates=True)
        for key, translated in read(CATALOGS / f'{group}.vi.resx').items():
            total += 1
            if key not in english:
                errors.append(f'{group}: no English text: {key}')
                continue
            original = english[key]
            if format_tokens(original) != format_tokens(translated):
                errors.append(f'{group}: formatting placeholders changed: {key}')
            if (group == 'Game' and identifier(key) in searched or original in COMPARED or COMMAND.fullmatch(original)) and translated != original:
                errors.append(f'{group}: the client compares this text, it must stay as it is: {key}')
    return total


# The texts which stand in the item data: tooltip lines, options. A name without a translation stays English.
ITEMS = ROOT / 'src/bin/Data/Items'
NAME_KEYS = {'name', 'nameLines'}
NAME_LINE = re.compile(r'"nameLines": \[(.*?)\n      \]', re.S)
PLACEHOLDER = re.compile(r'\{\w+\}')


def item_texts(value, path):
    """Every text of the item data which other languages have, with the place where it stands."""
    if isinstance(value, dict):
        if isinstance(value.get('en'), str) and 'de' in value:
            yield path, value
            return
        for key, child in value.items():
            yield from item_texts(child, path + (key,))
    elif isinstance(value, list):
        for index, child in enumerate(value):
            yield from item_texts(child, path + (index,))


def check_item_texts(errors):
    game = {name: read(CATALOGS / f'Game.{name}.resx', allow_duplicates=name == 'en') for name in ('en', 'vi')}
    printed = {}
    for key, translated in game['vi'].items():
        original = game['en'].get(key, '')
        if '%' not in original:
            printed.setdefault(original, set()).add(translated)
    sources = {file: file.read_text(encoding='utf-8-sig') for file in sorted(ITEMS.rglob('*.json'))}
    found = [(file, path, text) for file, source in sources.items() for path, text in item_texts(json.loads(source), ())]
    # A line may repeat an item's name, directly or by its key in the tooltip file.
    names = {text['en'] for _, path, text in found if NAME_KEYS.intersection(path)}
    named = {key for source in sources.values() for lines in NAME_LINE.findall(source) for key in re.findall(r'"@(\w+)"', lines)}
    total = 0
    for file, path, text in found:
        original, translated = text['en'], text.get('vi')
        place = f'{file.name} {"/".join(map(str, path))}: {original}'
        if translated is None:
            is_name = NAME_KEYS.intersection(path) or original in names or named.intersection(path)
            if not is_name and 'levelValues' not in path:
                errors.append(f'Item data: missing Vietnamese: {place}')
            continue
        total += 1
        if sorted(PLACEHOLDER.findall(original)) != sorted(PLACEHOLDER.findall(translated)):
            errors.append(f'Item data: placeholders changed: {place}')
        # The game prints some of these lines from its own texts: a player must not read two versions.
        if not NAME_KEYS.intersection(path) and original in printed and translated not in printed[original]:
            errors.append(f'Item data: differs from the game text: {place}')
    return total


def check():
    errors = []
    total = 0
    for group in ['Editor', 'Metadata']:
        english = read(CATALOGS / f'{group}.en.resx', allow_duplicates=True)
        vietnamese = read(CATALOGS / f'{group}.vi.resx')
        for key in english.keys() ^ vietnamese.keys():
            errors.append(f'{group}: key mismatch: {key}')
        for key, original in english.items():
            translated = vietnamese.get(key, '')
            total += 1
            if original.strip() and not translated.strip():
                errors.append(f'{group}: missing Vietnamese: {key}')
            if format_tokens(original) != format_tokens(translated):
                errors.append(f'{group}: formatting placeholders changed: {key}')
            if number_tokens(original) != number_tokens(translated):
                errors.append(f'{group}: numbers/percentages changed: {key}')
            if '##' in original and original[original.index('##'):] != translated[translated.find('##'):]:
                errors.append(f'{group}: hidden widget ID changed: {key}')
            if 'ZXQ' in translated:
                errors.append(f'{group}: unresolved translation marker: {key}')
    total += check_game_texts(errors)
    total += check_item_texts(errors)
    check_dialog_rows(errors)
    print(f'Checked {total} Vietnamese editor/metadata entries; {len(errors)} errors.')
    for error in errors:
        print(error, file=sys.stderr)
    return bool(errors)


if __name__ == '__main__':
    sys.exit(check())

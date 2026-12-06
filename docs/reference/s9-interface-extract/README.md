# Season 9 interface extract (in the repo since 4 Dec 2026, owner approved)

Source: the owner's Season 9 desktop client, `Data/Interface/GFx/` (981 `.ozd`, 96 `.ozg`).
Made 2 Dec 2026 with the repo's own ModulusCipher (`client/web/src/modulusCipher.ts`, `decryptModulusPayload`):
the whole file is the payload (byte 0 = second-stage algorithm, byte 1 = first-stage, 32-byte key at 2..34, body at 34).
- `.ozd` -> standard DDS (980 x DXT3, 1 x 32-bit RGBA). Convert to `png/` locally (alpha kept; viewers may show it white). The PNGs are not in the repo: images are never committed.
- `.ozg` -> Scaleform `GFX` (version 9) files in `gfx/` (window layouts: SWF-style tags, not parsed yet).
- Window atlases are named `<Window>_I<n>`, e.g. `InventoryFrame_I6`, `MainFrame_I1`, `CharacterFrame_I5`, `NpcShop_I6`.
Tools: `tools/decrypt-all.ts` (esbuild-bundle with modulusCipher.ts, then `node all.cjs <GFx dir> <out dir>`), `tools/dds2png.py` (`python -I dds2png.py <dds dir> <png dir>`).

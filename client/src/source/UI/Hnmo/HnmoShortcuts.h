#pragma once

namespace mu::ui::hnmo
{
// The HNMO windows which have a key of their own, the same one as in the web game.
enum class HnmoShortcut
{
    None,
    GiftBox, // Alt+G
    Vip,     // Alt+U
};

// The window a key asks for. Alt must be down and Ctrl up, so that AltGr writes its letter and a plain G or U stays
// with the guild window and the window menu.
constexpr HnmoShortcut HnmoShortcutOf(char key, bool alt, bool ctrl)
{
    if (!alt || ctrl)
        return HnmoShortcut::None;
    switch (key)
    {
    case 'G':
        return HnmoShortcut::GiftBox;
    case 'U':
        return HnmoShortcut::Vip;
    default:
        return HnmoShortcut::None;
    }
}

// Whether a letter's own window may open. Ctrl stays allowed: players hold it to attack others.
constexpr bool IsPlainLetter(bool alt, bool shift)
{
    return !alt && !shift;
}

// The Arena plays its own characters and answers no window of the home server.
constexpr bool CanOpenGiftBox(bool arena)
{
    return !arena;
}
} // namespace mu::ui::hnmo

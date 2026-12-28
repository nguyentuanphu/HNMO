#include "stdafx.h"

#include <doctest.h>

#include "UI/Dialogs/GenericConfirmDialog.h"
#include "UI/Dialogs/GenericMenuDialog.h"
#include "UI/Dialogs/MessageBox.h"
#include "UI/Social/FriendDialogs.h"

extern int g_iChatInputType;

using mu::ui::window::CGenericConfirmDialog;
using mu::ui::window::GenericDialogConfig;

TEST_CASE("Cancelling a queued dialog preserves unrelated requests [ui][dialog-lifetime]")
{
    CGenericConfirmDialog dialog;
    int callbacks = 0;
    GenericDialogConfig config;
    config.onPrimary = [&] { ++callbacks; };
    config.onCancel = [&] { ++callbacks; };
    const auto first = dialog.Show(config);
    const auto cancelled = dialog.Show(config);
    const auto third = dialog.Show(config);

    dialog.Cancel(cancelled);
    CHECK_FALSE(dialog.IsPending(cancelled));
    CHECK(dialog.IsActive(first));
    CHECK(dialog.IsPending(third));
    dialog.Cancel(first);
    CHECK(dialog.IsActive(third));
    dialog.Cancel(third);
    CHECK_FALSE(dialog.IsVisible());
    CHECK(callbacks == 0);
}

TEST_CASE("Expired queued and active dialogs never run actions [ui][dialog-lifetime]")
{
    CGenericConfirmDialog dialog;
    bool valid = true;
    int callbacks = 0;
    GenericDialogConfig config;
    config.isValid = [&] { return valid; };
    config.onPrimary = [&] { ++callbacks; };
    config.onCancel = [&] { ++callbacks; };
    const auto first = dialog.Show(config);
    const auto second = dialog.Show(config);
    const auto unrelated = dialog.Show({});

    valid = false;
    dialog.Update();
    CHECK_FALSE(dialog.IsPending(first));
    CHECK_FALSE(dialog.IsPending(second));
    CHECK(dialog.IsActive(unrelated));
    CHECK(dialog.Show(config) == 0);
    CHECK(callbacks == 0);
    dialog.Cancel(unrelated);
}

TEST_CASE("Friend session reset dismisses only its own dialogs [ui][dialog-lifetime]")
{
    CGenericConfirmDialog dialog;
    auto* previousDialog = mu::ui::window::g_pGenericConfirmDialog;
    const int previousChatType = g_iChatInputType;
    mu::ui::window::g_pGenericConfirmDialog = &dialog;
    g_iChatInputType = 1;
    {
        UI::Social::FriendDialogs friends;
        friends.Notice(L"Friend notice");
        friends.FriendRequest(L"Incoming request", L"Friend");
        const auto unrelated = dialog.Show({});
        friends.Reset();
        CHECK(dialog.IsActive(unrelated));
        dialog.Cancel(unrelated);
        CHECK_FALSE(dialog.IsVisible());
    }
    mu::ui::window::g_pGenericConfirmDialog = previousDialog;
    g_iChatInputType = previousChatType;
}

TEST_CASE("ClearAll drops active and queued confirm dialogs without callbacks [ui][dialog-lifetime]")
{
    CGenericConfirmDialog dialog;
    int callbacks = 0;
    GenericDialogConfig config;
    config.onPrimary = [&] { ++callbacks; };
    config.onSecondary = [&] { ++callbacks; };
    config.onCancel = [&] { ++callbacks; };

    const auto first = dialog.Show(config);
    const auto second = dialog.Show(config);
    const auto third = dialog.Show(config);
    CHECK(dialog.IsActive(first));
    CHECK(dialog.IsPending(second));
    CHECK(dialog.IsPending(third));

    dialog.ClearAll();
    CHECK_FALSE(dialog.IsVisible());
    CHECK_FALSE(dialog.IsActive(first));
    CHECK_FALSE(dialog.IsPending(first));
    CHECK_FALSE(dialog.IsPending(second));
    CHECK_FALSE(dialog.IsPending(third));

    dialog.Update();
    CHECK_FALSE(dialog.IsVisible());
    CHECK(callbacks == 0);

    const auto next = dialog.Show(config);
    CHECK(dialog.IsVisible());
    CHECK(dialog.IsActive(next));
    dialog.ClearAll();
    CHECK_FALSE(dialog.IsVisible());
    CHECK(callbacks == 0);
}

TEST_CASE("ClearAll drops active and queued menu dialogs without callbacks [ui][dialog-lifetime]")
{
    mu::ui::window::CGenericMenuDialog menu;
    int callbacks = 0;
    mu::ui::window::GenericMenuConfig config;
    config.onCancel = [&] { ++callbacks; };
    mu::ui::window::GenericMenuConfig::MenuButton button;
    button.label = L"Choice";
    button.onClick = [&] { ++callbacks; };
    config.buttons.push_back(std::move(button));

    menu.Show(config);
    menu.Show(config);
    CHECK(menu.IsVisible());

    menu.ClearAll();
    CHECK_FALSE(menu.IsVisible());

    menu.Update();
    CHECK_FALSE(menu.IsVisible());
    CHECK(callbacks == 0);

    menu.Show(config);
    CHECK(menu.IsVisible());
    menu.ClearAll();
    CHECK_FALSE(menu.IsVisible());
    CHECK(callbacks == 0);
}

TEST_CASE("PopAllMessageBoxes also clears queued message box events [ui][dialog-lifetime]")
{
    struct TestMessageBoxMng : mu::ui::window::CMessageBoxMng
    {
        TestMessageBoxMng() = default;
    };

    TestMessageBoxMng manager;
    CHECK(manager.IsEmpty());
    CHECK_FALSE(manager.HasPendingEvents());

    manager.SendEvent(nullptr, 1);
    manager.SendEvent(nullptr, 2);
    CHECK(manager.HasPendingEvents());

    manager.PopAllMessageBoxes();
    CHECK(manager.IsEmpty());
    CHECK_FALSE(manager.HasPendingEvents());
}

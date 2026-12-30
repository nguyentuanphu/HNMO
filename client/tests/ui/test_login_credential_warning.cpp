#include "stdafx.h"

#include <doctest.h>

#include "Data/GameConfig/GameConfig.h"
#include "GameLogic/SeasonNine/RealmDiscovery.h"
#include "I18N/All.h"
#include "I18N/Game.h"
#include "Network/Reconnect/LoginSceneReconnect.h"
#include "Network/Reconnect/ReconnectManager.h"
#include "Network/Server/WSclient.h"
#include "UI/RmlBridge/RmlNativeText.h"
#include "UI/RmlBridge/RmlScaleInputs.h"
#include "UI/RmlBridge/RmlTheme.h"
#include "UI/RmlBridge/ThemeFileInterface.h"
#include "UI/RmlBridge/ThemeFonts.h"
#include "UI/Core/SceneUICoordinator.h"
#include "UI/Scaling/UITransform.h"
#include "UI/Windows/CreditWin.h"
#include "UI/Windows/LoginInputFilter.h"
#include "UI/Windows/LoginWin.h"
#include "UI/Windows/MsgWin.h"
#include "UI/Windows/RememberPasswordPrompt.h"
#include "UI/Windows/SysMenuWin.h"

#include <RmlUi/Core.h>
#include <RmlUi/Core/ComputedValues.h>
#include <RmlUi/Core/Elements/ElementFormControlInput.h>
#include <RmlUi/Core/Input.h>

#include <chrono>
#include <filesystem>
#include <memory>
#include <string>
#include <string_view>

extern int LogIn;
extern const wchar_t* szServerIpAddress;
extern unsigned int WindowWidth;
extern unsigned int WindowHeight;

namespace
{
struct NullRenderer : Rml::RenderInterface
{
    Rml::CompiledGeometryHandle CompileGeometry(Rml::Span<const Rml::Vertex>, Rml::Span<const int>) override
    {
        return 0;
    }
    void RenderGeometry(Rml::CompiledGeometryHandle, Rml::Vector2f, Rml::TextureHandle) override {}
    void ReleaseGeometry(Rml::CompiledGeometryHandle) override {}
    Rml::TextureHandle LoadTexture(Rml::Vector2i&, const Rml::String&) override
    {
        return 0;
    }
    Rml::TextureHandle GenerateTexture(Rml::Span<const Rml::byte>, Rml::Vector2i) override
    {
        return 0;
    }
    void ReleaseTexture(Rml::TextureHandle) override {}
    void EnableScissorRegion(bool) override {}
    void SetScissorRegion(Rml::Rectanglei) override {}
};

struct BoxRect
{
    float left = 0.f;
    float top = 0.f;
    float right = 0.f;
    float bottom = 0.f;

    float Width() const { return right - left; }
    float Height() const { return bottom - top; }
};

BoxRect BoxOf(Rml::Element& element)
{
    const Rml::Vector2f pos = element.GetAbsoluteOffset(Rml::BoxArea::Border);
    const Rml::Vector2f size = element.GetBox().GetSize(Rml::BoxArea::Border);
    return {pos.x, pos.y, pos.x + size.x, pos.y + size.y};
}

bool BoxesOverlap(const BoxRect& a, const BoxRect& b, float tolerance = 0.5f)
{
    if (a.Width() <= 0.f || a.Height() <= 0.f || b.Width() <= 0.f || b.Height() <= 0.f)
        return false;
    return a.right > b.left + tolerance && b.right > a.left + tolerance &&
           a.bottom > b.top + tolerance && b.bottom > a.top + tolerance;
}

Rml::ElementDocument* FindLoginDocument(Rml::Context* context)
{
    for (int i = 0; i < context->GetNumDocuments(); ++i)
    {
        Rml::ElementDocument* doc = context->GetDocument(i);
        if (doc != nullptr && doc->GetTitle() == "Login")
            return doc;
    }
    return nullptr;
}

void ConfigureViewport(Rml::Context* context, CLoginWin& login, int width, int height)
{
    WindowWidth = static_cast<unsigned int>(width);
    WindowHeight = static_cast<unsigned int>(height);
    context->SetDimensions({width, height});
    context->SetDensityIndependentPixelRatio(UI::Scaling::CompanionRatio(width, height));
    UI::RmlBridge::ApplyScaleInputs(context);
    UI::RmlBridge::ApplyNativeTextSize(context);
    login.RefreshLayout();
    constexpr int kLoginVerticalDivisor = 3;
    login.SetPosition((width - login.GetWidth()) / 2,
                      (height - login.GetHeight()) * 2 / kLoginVerticalDivisor);
}

void DriveFrame(CLoginWin& login, Rml::Context* context)
{
    login.Update();
    login.Render();
    context->Update();
    context->Render();
}

void SendText(Rml::Context* context, const char* utf8)
{
    // RmlUi returns false when the focused WidgetTextInput consumes the textinput event.
    REQUIRE_FALSE(context->ProcessTextInput(Rml::String(utf8)));
    context->Update();
}

void PressBackspace(Rml::Context* context)
{
    context->ProcessKeyDown(Rml::Input::KI_BACK, 0);
    context->ProcessKeyUp(Rml::Input::KI_BACK, 0);
    context->Update();
}

void ClearField(Rml::Context* context, Rml::ElementFormControlInput* input)
{
    if (input->GetValue().empty())
        return;
    REQUIRE(input->Focus());
    context->Update();
    input->Select();
    PressBackspace(context);
    REQUIRE(input->GetValue().empty());
}

struct LoginTestFixture
{
    std::filesystem::path root;
    std::filesystem::path previousDirectory;
    std::string previousTheme;
    std::string previousLocale = I18N::GetCurrentLocale() ? I18N::GetCurrentLocale() : "en";
    const wchar_t* previousIp = szServerIpAddress;
    int previousProtocolState = CurrentProtocolState;
    int previousLogIn = LogIn;
    int previousPercent = GameConfig::GetInstance().GetUIScalePercent();
    float previousContentScale = UI::Scaling::GetWindowContentScale();
    unsigned int previousWidth = WindowWidth;
    unsigned int previousHeight = WindowHeight;
    bool previousCreditVisible = g_CreditWin.IsVisible();
    bool previousMsgVisible = g_MsgWin.IsVisible();
    bool previousSysMenuVisible = g_SysMenuWin.IsVisible();
    UI::RmlBridge::ThemeFileInterface files;
    NullRenderer renderer;
    Rml::Context* context = nullptr;

    LoginTestFixture()
    {
        szServerIpAddress = L"";
        CurrentProtocolState = RECEIVE_JOIN_SERVER_SUCCESS;
        LogIn = 0;
        ReconnectManager::Instance().ClearSession();
        LoginSceneReconnect::Instance().Reset();
        g_CreditWin.Show(false);
        g_MsgWin.Show(false);
        g_SysMenuWin.Show(false);
        UI::Login::ClearRememberPasswordChoice();
        GameConfig::GetInstance().SetRememberMe(false);
        GameConfig::GetInstance().SetSavePassword(false);
        GameConfig::GetInstance().ClearCredentials();
        GameConfig::GetInstance().SetUIScalePercent(100);
        UI::Scaling::SetWindowContentScale(1.0f);

        root = std::filesystem::temp_directory_path() /
            ("rml_login_credential_warning_tests_" +
             std::to_string(std::chrono::steady_clock::now().time_since_epoch().count()));
        const std::filesystem::path assets = MU_RMLUI_DIR;
        std::filesystem::create_directories(root / "Data/Interface");
        std::filesystem::copy(assets, root / "Data/Interface/RmlUi", std::filesystem::copy_options::recursive);

        Rml::SetFileInterface(&files);
        Rml::SetRenderInterface(&renderer);
        REQUIRE(Rml::Initialise());
        UI::RmlBridge::ClearThemeFontCache();

        previousDirectory = std::filesystem::current_path();
        previousTheme = UI::RmlBridge::GetActiveThemeName();
        std::filesystem::current_path(root);

        WindowWidth = 1280;
        WindowHeight = 720;
        context = Rml::CreateContext("login-credential-warning", {1280, 720});
        REQUIRE(context != nullptr);
        context->SetDensityIndependentPixelRatio(UI::Scaling::CompanionRatio(1280, 720));
        UI::RmlBridge::SetContextResolver([this](std::string_view) { return context; });

        for (const char* name : {"LiberationSans-Regular.ttf", "LiberationSans-Bold.ttf",
                                 "DejaVuSans.ttf", "DejaVuSans-Bold.ttf"})
        {
            REQUIRE(Rml::LoadFontFace((std::filesystem::path(MU_FONT_DIR) / name).generic_string()));
        }
    }

    ~LoginTestFixture()
    {
        ReconnectManager::Instance().ClearSession();
        LoginSceneReconnect::Instance().Reset();
        g_CreditWin.Show(previousCreditVisible);
        g_MsgWin.Show(previousMsgVisible);
        g_SysMenuWin.Show(previousSysMenuVisible);
        UI::Login::ClearRememberPasswordChoice();
        GameLogic::SeasonNine::RealmSessionCache::Instance().ClearAll();
        GameConfig::GetInstance().SetUIScalePercent(previousPercent);
        UI::Scaling::SetWindowContentScale(previousContentScale);
        WindowWidth = previousWidth;
        WindowHeight = previousHeight;
        LogIn = previousLogIn;
        CurrentProtocolState = previousProtocolState;
        szServerIpAddress = previousIp;
        I18N::SetLocale(previousLocale.c_str());

        UI::RmlBridge::SetContextResolver({});
        if (!previousDirectory.empty())
        {
            std::filesystem::current_path(previousDirectory);
            UI::RmlBridge::SetActiveThemeName(previousTheme);
        }
        Rml::Shutdown();
        UI::RmlBridge::ClearThemeFontCache();
        UI::RmlBridge::SetSelectedFontFamily({});
        Rml::SetFileInterface(nullptr);
        Rml::SetRenderInterface(nullptr);
        std::filesystem::remove_all(root);
    }
};
} // namespace

TEST_CASE("LoginInputFilter validates and filters ASCII account names and passwords [ui][login-warning]")
{
    CHECK(UI::Login::IsAllowedAccountByte('A'));
    CHECK(UI::Login::IsAllowedAccountByte('z'));
    CHECK(UI::Login::IsAllowedAccountByte('0'));
    CHECK_FALSE(UI::Login::IsAllowedAccountByte('_'));
    CHECK_FALSE(UI::Login::IsAllowedAccountByte(' '));
    CHECK_FALSE(UI::Login::IsAllowedAccountByte(0xC3));

    CHECK(UI::Login::IsAllowedPasswordByte(' '));
    CHECK(UI::Login::IsAllowedPasswordByte('~'));
    CHECK(UI::Login::IsAllowedPasswordByte('_'));
    CHECK_FALSE(UI::Login::IsAllowedPasswordByte('\t'));
    CHECK_FALSE(UI::Login::IsAllowedPasswordByte(0x7F));
    CHECK_FALSE(UI::Login::IsAllowedPasswordByte(0xE1));

    CHECK_FALSE(UI::Login::HasDisallowedAccountByte("Hero9"));
    CHECK(UI::Login::HasDisallowedAccountByte("user_01"));
    CHECK(UI::Login::HasDisallowedAccountByte("t\xC3\xA0i"));

    CHECK_FALSE(UI::Login::HasDisallowedPasswordByte("P@ss w0rd!"));
    CHECK(UI::Login::HasDisallowedPasswordByte("m\xE1\xBA\xADt kh\xE1\xBA\xA9u"));
    CHECK(UI::Login::HasDisallowedPasswordByte("pass\n"));

    bool stripped = false;
    CHECK(UI::Login::FilterAccountNameUtf8("t\xC3\xA0i_01ExtraUser", 10, stripped) == "ti01ExtraU");
    CHECK(stripped);

    CHECK(UI::Login::FilterAccountNameUtf8("Hero9", 10, stripped) == "Hero9");
    CHECK_FALSE(stripped);

    CHECK(UI::Login::FilterPasswordUtf8("m\xE1\xBA\xADt kh\xE1\xBA\xA9u!1", 20, stripped) == "mt khu!1");
    CHECK(stripped);

    CHECK_FALSE(UI::Login::ExceedsAccountByteLimit("1234567890"));
    CHECK(UI::Login::ExceedsAccountByteLimit("123456789\xC3\xA1"));
    CHECK(UI::Login::ExceedsAccountByteLimit("t\xC3\xA0i kho\xE1\xBA\xA3n"));

    CHECK_FALSE(UI::Login::ExceedsPasswordByteLimit("12345678901234567890"));
    CHECK(UI::Login::ExceedsPasswordByteLimit("1234567890123456789\xC3\xA1"));
    CHECK(UI::Login::ExceedsPasswordByteLimit("m\xE1\xBA\xADt kh\xE1\xBA\xA9u m\xE1\xBB\x9Bi nh\xE1\xBA\xA5t"));

    CHECK(UI::Login::ClassifyCredentialWarning("Hero9", "Pass1!") == UI::Login::CredentialWarningKind::None);
    CHECK(UI::Login::ClassifyCredentialWarning("user_01", "Pass1!") == UI::Login::CredentialWarningKind::AsciiOnly);
    CHECK(UI::Login::ClassifyCredentialWarning("t\xC3\xA0i kho\xE1\xBA\xA3n", "m\xE1\xBA\xADt kh\xE1\xBA\xA9u m\xE1\xBB\x9Bi nh\xE1\xBA\xA5t")
          == UI::Login::CredentialWarningKind::AccountTooLong);
    CHECK(UI::Login::ClassifyCredentialWarning("Hero9", "m\xE1\xBA\xADt kh\xE1\xBA\xA9u m\xE1\xBB\x9Bi nh\xE1\xBA\xA5t")
          == UI::Login::CredentialWarningKind::PasswordTooLong);
}

TEST_CASE("CLoginWin shows, updates locale, preserves typed text, clears on backspace, and avoids overlap across all 4 themes [ui][login-warning]")
{
    LoginTestFixture fixture;
    auto login = std::make_unique<CLoginWin>();
    struct LoginCleanup
    {
        CLoginWin* login;
        ~LoginCleanup()
        {
            if (login != nullptr)
            {
                login->Release();
                CSceneUICoordinator::Instance().GetNewStyleMng().RemoveUIObj(login);
            }
        }
    } cleanup{login.get()};

    login->Create();
    login->Show(true);

    const std::string expectedEn =
        "Account name uses only A-Z and 0-9; password uses only unaccented characters (turn off Vietnamese typing).";
    const std::string expectedVi =
        "T\xC3\xAAn t\xC3\xA0i kho\xE1\xBA\xA3n ch\xE1\xBB\x89 d\xC3\xB9ng ch\xE1\xBB\xAF A-Z, s\xE1\xBB\x91 0-9; "
        "m\xE1\xBA\xADt kh\xE1\xBA\xA9u ch\xE1\xBB\x89 d\xC3\xB9ng k\xC3\xBD t\xE1\xBB\xB1 kh\xC3\xB4ng d\xE1\xBA\xA5u "
        "(h\xC3\xA3y t\xE1\xBA\xAFt b\xE1\xBB\x99 g\xC3\xB5 ti\xE1\xBA\xBFng Vi\xE1\xBB\x87t).";

    for (const std::string theme : {"legacy", "modern", "classic", "s9"})
    {
        CAPTURE(theme);
        if (theme == "s9")
            GameLogic::SeasonNine::RealmSessionCache::Instance().SwitchRealm(
                GameLogic::SeasonNine::RealmKey::SeasonNine, 44506);
        else
            GameLogic::SeasonNine::RealmSessionCache::Instance().ClearAll();

        UI::RmlBridge::SetActiveThemeName(theme);
        UI::RmlBridge::ReloadAllThemedDocuments();
        ConfigureViewport(fixture.context, *login, 1280, 720);
        login->Show(true);
        I18N::SetLocale("en");
        DriveFrame(*login, fixture.context);

        Rml::ElementDocument* doc = FindLoginDocument(fixture.context);
        REQUIRE(doc != nullptr);

        auto* accountInput = rmlui_dynamic_cast<Rml::ElementFormControlInput*>(doc->GetElementById("input_account"));
        auto* passwordInput = rmlui_dynamic_cast<Rml::ElementFormControlInput*>(doc->GetElementById("input_password"));
        Rml::Element* warning = doc->QuerySelector(".credential-warning");
        Rml::Element* credit = doc->GetElementById("developer_credit");
        REQUIRE(accountInput != nullptr);
        REQUIRE(passwordInput != nullptr);
        REQUIRE(warning != nullptr);
        REQUIRE(credit != nullptr);
        CHECK(warning->GetId() == "credential_warning");

        // Start from clean empty inputs regardless of previous theme iteration.
        ClearField(fixture.context, accountInput);
        ClearField(fixture.context, passwordInput);
        DriveFrame(*login, fixture.context);

        CHECK(warning->GetInnerRML().empty());
        CHECK(warning->GetComputedValues().display() == Rml::Style::Display::None);

        // Pure ASCII username triggers no warning.
        login->FocusUsername();
        fixture.context->Update();
        SendText(fixture.context, "Hero9");
        DriveFrame(*login, fixture.context);
        CHECK(accountInput->GetValue() == "Hero9");
        CHECK(warning->GetInnerRML().empty());
        CHECK(warning->GetComputedValues().display() == Rml::Style::Display::None);

        // Typing an accented UTF-8 character preserves the text and displays the EN warning.
        SendText(fixture.context, "\xC3\xA1");
        DriveFrame(*login, fixture.context);
        CHECK(accountInput->GetValue() == "Hero9\xC3\xA1");
        CHECK(warning->GetComputedValues().display() != Rml::Style::Display::None);
        CHECK(warning->GetInnerRML() == expectedEn);

        // Switching language to Vietnamese updates the visible warning text live.
        I18N::SetLocale("vi");
        DriveFrame(*login, fixture.context);
        CHECK(warning->GetInnerRML() == expectedVi);

        // Layout check at representative desktop resolutions in both locales while warning is visible.
        for (const std::string locale : {"en", "vi"})
        {
            CAPTURE(locale);
            I18N::SetLocale(locale.c_str());
            for (const Rml::Vector2i viewport : {Rml::Vector2i{800, 600}, Rml::Vector2i{1024, 768},
                                                Rml::Vector2i{1280, 720}, Rml::Vector2i{1920, 1080}})
            {
                CAPTURE(viewport.x);
                CAPTURE(viewport.y);
                ConfigureViewport(fixture.context, *login, viewport.x, viewport.y);
                DriveFrame(*login, fixture.context);

                const BoxRect warnBox = BoxOf(*warning);
                const BoxRect creditBox = BoxOf(*credit);
                CHECK(warnBox.Width() > 0.f);
                CHECK(warnBox.Height() > 0.f);
                CHECK(warnBox.left >= 0.f);
                CHECK(warnBox.right <= static_cast<float>(viewport.x) + 1.f);
                CHECK(warnBox.top >= 0.f);
                CHECK(warnBox.bottom <= static_cast<float>(viewport.y) + 1.f);
                CHECK_FALSE(BoxesOverlap(warnBox, creditBox));

                if (theme == "classic")
                {
                    Rml::Element* classicBox = doc->GetElementById("classic_box");
                    Rml::Element* btnOk = doc->QuerySelector(".btn-ok");
                    Rml::Element* btnCancel = doc->QuerySelector(".btn-cancel");
                    REQUIRE(classicBox != nullptr);
                    REQUIRE(btnOk != nullptr);
                    REQUIRE(btnCancel != nullptr);
                    const BoxRect boxRect = BoxOf(*classicBox);
                    const BoxRect okRect = BoxOf(*btnOk);
                    const BoxRect cancelRect = BoxOf(*btnCancel);
                    CHECK_FALSE(BoxesOverlap(warnBox, okRect));
                    CHECK_FALSE(BoxesOverlap(warnBox, cancelRect));
                    CHECK_FALSE(BoxesOverlap(warnBox, boxRect));
                    CHECK(warnBox.bottom <= creditBox.top + 0.5f);
                    CHECK(creditBox.bottom <= boxRect.top + 0.5f);
                }
                else
                {
                    Rml::Element* panel = doc->GetElementById("panel");
                    Rml::Element* trust = doc->QuerySelector(".trust-warning");
                    REQUIRE(panel != nullptr);
                    REQUIRE(trust != nullptr);
                    const BoxRect panelRect = BoxOf(*panel);
                    const BoxRect trustRect = BoxOf(*trust);
                    CHECK_FALSE(BoxesOverlap(warnBox, panelRect));
                    CHECK_FALSE(BoxesOverlap(warnBox, trustRect));
                    CHECK(warnBox.top >= trustRect.bottom - 0.5f);
                    if (UI::RmlBridge::GetActiveThemeName() == "s9")
                    {
                        CHECK(creditBox.bottom <= panelRect.top + 0.5f);
                    }
                    else
                    {
                        CHECK(creditBox.top >= warnBox.bottom - 0.5f);
                        CHECK(creditBox.bottom <= static_cast<float>(viewport.y) + 1.f);
                    }
                }
            }
        }

        ConfigureViewport(fixture.context, *login, 1280, 720);
        I18N::SetLocale("en");
        DriveFrame(*login, fixture.context);

        // Backspacing the accented character clears the warning immediately without losing valid text.
        login->FocusUsername();
        fixture.context->Update();
        PressBackspace(fixture.context);
        DriveFrame(*login, fixture.context);
        CHECK(accountInput->GetValue() == "Hero9");
        CHECK(warning->GetInnerRML().empty());
        CHECK(warning->GetComputedValues().display() == Rml::Style::Display::None);

        // Underscore in account name warns while preserving typed characters, then clears on backspace.
        SendText(fixture.context, "_");
        DriveFrame(*login, fixture.context);
        CHECK(accountInput->GetValue() == "Hero9_");
        CHECK(warning->GetInnerRML() == expectedEn);
        PressBackspace(fixture.context);
        DriveFrame(*login, fixture.context);
        CHECK(warning->GetInnerRML().empty());

        // Password field preserves accented text, shows warning in EN & VI, and clears on backspace.
        login->FocusPassword();
        fixture.context->Update();
        SendText(fixture.context, "Pass1!");
        DriveFrame(*login, fixture.context);
        CHECK(passwordInput->GetValue() == "Pass1!");
        CHECK(warning->GetInnerRML().empty());

        SendText(fixture.context, "\xC3\xA0");
        DriveFrame(*login, fixture.context);
        CHECK(passwordInput->GetValue() == "Pass1!\xC3\xA0");
        CHECK(warning->GetInnerRML() == expectedEn);
        I18N::SetLocale("vi");
        DriveFrame(*login, fixture.context);
        CHECK(warning->GetInnerRML() == expectedVi);

        PressBackspace(fixture.context);
        DriveFrame(*login, fixture.context);
        CHECK(passwordInput->GetValue() == "Pass1!");
        CHECK(warning->GetInnerRML().empty());
        CHECK(warning->GetComputedValues().display() == Rml::Style::Display::None);
    }
}

TEST_CASE("CLoginWin refuses oversized UTF-8 credentials before REQUEST_LOG_IN and shows EN/VI reason at once across all 4 themes [ui][login-warning]")
{
    LoginTestFixture fixture;
    auto login = std::make_unique<CLoginWin>();
    struct LoginCleanup
    {
        CLoginWin* login;
        ~LoginCleanup()
        {
            if (login != nullptr)
            {
                login->Release();
                CSceneUICoordinator::Instance().GetNewStyleMng().RemoveUIObj(login);
            }
        }
    } cleanup{login.get()};

    login->Create();
    login->Show(true);

    const std::string accountTooLongEn =
        "Account name is too long to send (max 10 UTF-8 bytes; turn off accented typing).";
    const std::string accountTooLongVi =
        "T\xC3\xAAn t\xC3\xA0i kho\xE1\xBA\xA3n qu\xC3\xA1 d\xC3\xA0i \xC4\x91\xE1\xBB\x83 g\xE1\xBB\xADi "
        "(t\xE1\xBB\x91i \xC4\x91" "a 10 byte UTF-8; h\xC3\xA3y t\xE1\xBA\xAFt g\xC3\xB5 ch\xE1\xBB\xAF c\xC3\xB3 d\xE1\xBA\xA5u).";
    const std::string passwordTooLongEn =
        "Password is too long to send (max 20 UTF-8 bytes; turn off accented typing).";
    const std::string passwordTooLongVi =
        "M\xE1\xBA\xADt kh\xE1\xBA\xA9u qu\xC3\xA1 d\xC3\xA0i \xC4\x91\xE1\xBB\x83 g\xE1\xBB\xADi "
        "(t\xE1\xBB\x91i \xC4\x91" "a 20 byte UTF-8; h\xC3\xA3y t\xE1\xBA\xAFt g\xC3\xB5 ch\xE1\xBB\xAF c\xC3\xB3 d\xE1\xBA\xA5u).";
    const std::string asciiOnlyEn =
        "Account name uses only A-Z and 0-9; password uses only unaccented characters (turn off Vietnamese typing).";

    // "a" + five 2-byte UTF-8 accented 'á' = 6 chars (within maxlength=10), 11 UTF-8 bytes (> 10).
    const std::string oversizedAccount = "a\xC3\xA1\xC3\xA1\xC3\xA1\xC3\xA1\xC3\xA1";
    const std::string shortenedAccentedAccount = "a\xC3\xA1\xC3\xA1\xC3\xA1\xC3\xA1";
    // "pw" + ten 2-byte UTF-8 accented 'à' = 12 chars (within maxlength=20), 22 UTF-8 bytes (> 20).
    const std::string oversizedPassword =
        "pw\xC3\xA0\xC3\xA0\xC3\xA0\xC3\xA0\xC3\xA0\xC3\xA0\xC3\xA0\xC3\xA0\xC3\xA0\xC3\xA0";

    for (const std::string theme : {"legacy", "modern", "classic", "s9"})
    {
        CAPTURE(theme);
        if (theme == "s9")
            GameLogic::SeasonNine::RealmSessionCache::Instance().SwitchRealm(
                GameLogic::SeasonNine::RealmKey::SeasonNine, 44506);
        else
            GameLogic::SeasonNine::RealmSessionCache::Instance().ClearAll();

        UI::RmlBridge::SetActiveThemeName(theme);
        UI::RmlBridge::ReloadAllThemedDocuments();
        ConfigureViewport(fixture.context, *login, 1280, 720);
        CurrentProtocolState = RECEIVE_JOIN_SERVER_SUCCESS;
        LogIn = 0;
        LoginSceneReconnect::Instance().Reset();
        login->Show(true);
        I18N::SetLocale("en");
        DriveFrame(*login, fixture.context);

        Rml::ElementDocument* doc = FindLoginDocument(fixture.context);
        REQUIRE(doc != nullptr);
        auto* accountInput = rmlui_dynamic_cast<Rml::ElementFormControlInput*>(doc->GetElementById("input_account"));
        auto* passwordInput = rmlui_dynamic_cast<Rml::ElementFormControlInput*>(doc->GetElementById("input_password"));
        Rml::Element* warning = doc->GetElementById("credential_warning");
        REQUIRE(accountInput != nullptr);
        REQUIRE(passwordInput != nullptr);
        REQUIRE(warning != nullptr);

        ClearField(fixture.context, accountInput);
        ClearField(fixture.context, passwordInput);
        DriveFrame(*login, fixture.context);

        // 1. Oversized UTF-8 account + valid password: clicking OK refuses submit, keeps dialog open
        // and active, leaves text untouched, and shows EN/VI reason immediately.
        login->FocusPassword();
        fixture.context->Update();
        SendText(fixture.context, "Pass1!");
        login->FocusUsername();
        fixture.context->Update();
        SendText(fixture.context, oversizedAccount.c_str());
        fixture.context->Update();

        login->RmlClickOk();
        DriveFrame(*login, fixture.context);
        CHECK(login->IsVisible());
        CHECK(login->IsActive());
        CHECK(CurrentProtocolState == RECEIVE_JOIN_SERVER_SUCCESS);
        CHECK(LogIn == 0);
        CHECK_FALSE(LoginSceneReconnect::Instance().IsReconnecting());
        CHECK(accountInput->GetValue() == oversizedAccount);
        CHECK(passwordInput->GetValue() == "Pass1!");
        CHECK(fixture.context->GetFocusElement() == accountInput);
        CHECK(warning->GetComputedValues().display() != Rml::Style::Display::None);
        CHECK(warning->GetInnerRML() == accountTooLongEn);

        I18N::SetLocale("vi");
        DriveFrame(*login, fixture.context);
        CHECK(warning->GetInnerRML() == accountTooLongVi);
        I18N::SetLocale("en");
        DriveFrame(*login, fixture.context);

        // Backspacing one accented character drops to 9 UTF-8 bytes (<= 10) and reverts to ASCII hint.
        login->FocusUsername();
        fixture.context->Update();
        PressBackspace(fixture.context);
        DriveFrame(*login, fixture.context);
        CHECK(accountInput->GetValue() == shortenedAccentedAccount);
        CHECK(warning->GetInnerRML() == asciiOnlyEn);

        // 2. Valid ASCII account + oversized UTF-8 password: clicking OK refuses submit and keeps
        // password untouched while focusing password field.
        ClearField(fixture.context, accountInput);
        SendText(fixture.context, "Hero9");
        ClearField(fixture.context, passwordInput);
        SendText(fixture.context, oversizedPassword.c_str());
        fixture.context->Update();

        login->RmlClickOk();
        DriveFrame(*login, fixture.context);
        CHECK(login->IsVisible());
        CHECK(login->IsActive());
        CHECK(CurrentProtocolState == RECEIVE_JOIN_SERVER_SUCCESS);
        CHECK(LogIn == 0);
        CHECK_FALSE(LoginSceneReconnect::Instance().IsReconnecting());
        CHECK(accountInput->GetValue() == "Hero9");
        CHECK(passwordInput->GetValue() == oversizedPassword);
        CHECK(fixture.context->GetFocusElement() == passwordInput);
        CHECK(warning->GetInnerRML() == passwordTooLongEn);

        I18N::SetLocale("vi");
        DriveFrame(*login, fixture.context);
        CHECK(warning->GetInnerRML() == passwordTooLongVi);
        I18N::SetLocale("en");

        // 3. Direct SubmitCredentials with oversized UTF-8 wide string also refuses submit cleanly.
        ClearField(fixture.context, accountInput);
        ClearField(fixture.context, passwordInput);
        DriveFrame(*login, fixture.context);
        login->SubmitCredentials(L"t\u00e0i kho\u1ea3n", L"Pass1!");
        DriveFrame(*login, fixture.context);
        CHECK(login->IsVisible());
        CHECK(login->IsActive());
        CHECK(CurrentProtocolState == RECEIVE_JOIN_SERVER_SUCCESS);
        CHECK(LogIn == 0);
        CHECK_FALSE(LoginSceneReconnect::Instance().IsReconnecting());
        CHECK(accountInput->GetValue() == "t\xC3\xA0i kho\xE1\xBA\xA3n");
        CHECK(warning->GetInnerRML() == accountTooLongEn);

        // 4. Legacy account containing '_' (<= 10 UTF-8 bytes) is NOT rejected as oversized on submit.
        ClearField(fixture.context, accountInput);
        SendText(fixture.context, "user_01");
        ClearField(fixture.context, passwordInput);
        SendText(fixture.context, "Pass@123");
        DriveFrame(*login, fixture.context);
        CHECK(warning->GetInnerRML() == asciiOnlyEn);

        login->RmlClickOk();
        CHECK_FALSE(login->IsVisible());
        LoginSceneReconnect::Instance().Reset();
        g_MsgWin.Show(false);
        login->Show(true);
    }
}

#include <doctest/doctest.h>

#include "Core/Utilities/SafeFilenameGuard.h"

#include <string>

using Core::Utilities::HasPathTraversal;
using Core::Utilities::IsWindowsReservedDeviceName;
using Core::Utilities::SanitizeSafeFilename;

TEST_CASE("SafeFilenameGuard detects path traversal and rooted paths")
{
    CHECK(HasPathTraversal("../secret.txt"));
    CHECK(HasPathTraversal("..\\Windows\\System32\\cmd.exe"));
    CHECK(HasPathTraversal("logs/../../config.ini"));
    CHECK(HasPathTraversal(std::string("C:") + "\\Users\\player\\file.png"));
    CHECK(HasPathTraversal("/etc/passwd"));
    CHECK_FALSE(HasPathTraversal("screenshots/2026-12-30/shot_01.png"));
    CHECK_FALSE(HasPathTraversal("Chiến_Binh.log"));
}

TEST_CASE("SafeFilenameGuard strips Windows reserved characters and traversal dots")
{
    CHECK(SanitizeSafeFilename("../../evil<file>:name?.png") == "____evil_file__name_.png");
    CHECK(SanitizeSafeFilename("a\\b/c*d|e\"f") == "a_b_c_d_e_f");
    CHECK(SanitizeSafeFilename("trailing...   ") == "trailing");
    CHECK(SanitizeSafeFilename("   ") == "unnamed");
    CHECK(SanitizeSafeFilename("..", "fallback") == "__");
}

TEST_CASE("SafeFilenameGuard neutralizes Windows reserved device names")
{
    CHECK(IsWindowsReservedDeviceName("CON"));
    CHECK(IsWindowsReservedDeviceName("con.txt"));
    CHECK(IsWindowsReservedDeviceName("Prn.log"));
    CHECK(IsWindowsReservedDeviceName("AUX"));
    CHECK(IsWindowsReservedDeviceName("nul.png"));
    CHECK(IsWindowsReservedDeviceName("COM1"));
    CHECK(IsWindowsReservedDeviceName("lpt9.dat"));
    CHECK_FALSE(IsWindowsReservedDeviceName("CONSOLE"));

    CHECK(SanitizeSafeFilename("CON") == "_CON");
    CHECK(SanitizeSafeFilename("nul.png") == "_nul.png");
    CHECK(SanitizeSafeFilename("LPT1.log") == "_LPT1.log");
}

TEST_CASE("SafeFilenameGuard preserves Vietnamese UTF-8 names and truncates at codepoint boundary")
{
    const std::string vi = "Chiến Binh - Ngọc Ước Nguyện.png";
    CHECK(SanitizeSafeFilename(vi) == vi);

    // "Chiến" = C(1) h(1) i(1) ế(3) n(1) = 7 bytes; maxBytes=5 must not split 'ế'.
    CHECK(SanitizeSafeFilename("Chiến", "unnamed", 5) == "Chi");
}

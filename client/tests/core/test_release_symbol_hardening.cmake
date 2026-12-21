cmake_minimum_required(VERSION 3.25)

if(NOT DEFINED MU_CMAKE_SOURCE)
    message(FATAL_ERROR "MU_CMAKE_SOURCE is required")
endif()

file(READ "${MU_CMAKE_SOURCE}" cmake_source)
string(REGEX REPLACE "#[^\r\n]*" "" cmake_code "${cmake_source}")

function(require_match source pattern description)
    string(REGEX MATCH "${pattern}" match "${source}")
    if(NOT match)
        message(FATAL_ERROR "Release symbol hardening contract failed: ${description}")
    endif()
endfunction()

require_match("${cmake_code}"
    "option[ \t\r\n]*\\([ \t\r\n]*MU_RELEASE_DEBUG_SYMBOLS[ \t\r\n]+\"[^\"]*\"[ \t\r\n]+OFF[ \t\r\n]*\\)"
    "MU_RELEASE_DEBUG_SYMBOLS option must exist and default to OFF")

require_match("${cmake_code}"
    "option[ \t\r\n]*\\([ \t\r\n]*MU_RELEASE_SEPARATE_SYMBOLS[ \t\r\n]+\"[^\"]*\"[ \t\r\n]+OFF[ \t\r\n]*\\)"
    "MU_RELEASE_SEPARATE_SYMBOLS option must exist and default to OFF")

require_match("${cmake_code}"
    "if[ \t\r\n]*\\([ \t\r\n]*MSVC[ \t\r\n]+AND[ \t\r\n]+MU_RELEASE_SEPARATE_SYMBOLS[ \t\r\n]+AND[ \t\r\n]+NOT[ \t\r\n]+MU_RELEASE_DEBUG_SYMBOLS[ \t\r\n]*\\)[ \t\r\n]*target_compile_options[ \t\r\n]*\\([ \t\r\n]*MuClient[ \t\r\n]+PRIVATE[ \t\r\n]+\\$<\\$<CONFIG:Release>:/Z7>[ \t\r\n]*\\)[ \t\r\n]*target_link_options[ \t\r\n]*\\([ \t\r\n]*Main[ \t\r\n]+PRIVATE[ \t\r\n]+\\$<\\$<CONFIG:Release>:/DEBUG>[ \t\r\n]+\\$<\\$<CONFIG:Release>:/PDBALTPATH:%_PDB%>[ \t\r\n]+\\$<\\$<CONFIG:Release>:/MAP:\\$<TARGET_FILE_DIR:Main>/Main\\.map>[ \t\r\n]+\\$<\\$<CONFIG:Release>:/OPT:REF>[ \t\r\n]+\\$<\\$<CONFIG:Release>:/OPT:ICF>[ \t\r\n]*\\)[ \t\r\n]*endif[ \t\r\n]*\\([ \t\r\n]*\\)"
    "MU_RELEASE_SEPARATE_SYMBOLS must only apply to MSVC Release builds with /PDBALTPATH:%_PDB%, /OPT:REF, and /OPT:ICF")

# MSVC /Z7 must be gated on MU_RELEASE_DEBUG_SYMBOLS so Release compiles emit no debug info by default.
string(REGEX MATCH
    "if[ \t\r\n]*\\([ \t\r\n]*MSVC[ \t\r\n]*\\)[ \t\r\n]*target_compile_options[ \t\r\n]*\\([ \t\r\n]*MuClient[ \t\r\n]+PRIVATE[ \t\r\n]+/utf-8[ \t\r\n]+/we4828[ \t\r\n]*\\)[ \t\r\n]*if[ \t\r\n]*\\([ \t\r\n]*MU_RELEASE_DEBUG_SYMBOLS[ \t\r\n]*\\)[ \t\r\n]*target_compile_options[ \t\r\n]*\\([ \t\r\n]*MuClient[ \t\r\n]+PRIVATE[ \t\r\n]+\\$<\\$<CONFIG:Release>:/Z7>[ \t\r\n]*\\)[ \t\r\n]*endif[ \t\r\n]*\\([ \t\r\n]*\\)[ \t\r\n]*endif[ \t\r\n]*\\([ \t\r\n]*\\)"
    z7_gated "${cmake_code}")
if(NOT z7_gated)
    message(FATAL_ERROR "Release symbol hardening contract failed: MuClient /Z7 must be gated behind MU_RELEASE_DEBUG_SYMBOLS")
endif()

# MSVC Main /DEBUG and /MAP must be gated on MU_RELEASE_DEBUG_SYMBOLS and strip PDB build paths when enabled.
require_match("${cmake_code}"
    "if[ \t\r\n]*\\([ \t\r\n]*MSVC[ \t\r\n]*\\)[ \t\r\n]*if[ \t\r\n]*\\([ \t\r\n]*MU_RELEASE_DEBUG_SYMBOLS[ \t\r\n]*\\)[ \t\r\n]*target_link_options[ \t\r\n]*\\([ \t\r\n]*Main[ \t\r\n]+PRIVATE[ \t\r\n]+\\$<\\$<CONFIG:Release>:/DEBUG>[ \t\r\n]+\\$<\\$<CONFIG:Release>:/PDBALTPATH:%_PDB%>[ \t\r\n]+\\$<\\$<CONFIG:Release>:/MAP:"
    "Main MSVC Release /DEBUG and /MAP must be gated behind MU_RELEASE_DEBUG_SYMBOLS with /PDBALTPATH:%_PDB%")

# Non-MSVC (macOS / Linux) must exclude Main.map from Release builds by default and strip Release symbols.
require_match("${cmake_code}"
    "\\$<\\$<NOT:\\$<CONFIG:Release>>:-Wl,-map,\\$\\{MU_MAIN_MAP_FILE\\}>"
    "Apple Release builds must omit -Wl,-map by default")
require_match("${cmake_code}"
    "\\$<\\$<CONFIG:Release>:-Wl,-S>"
    "Apple Release builds must strip debug entries (-Wl,-S)")
require_match("${cmake_code}"
    "\\$<\\$<CONFIG:Release>:-Wl,-x>"
    "Apple Release builds must strip local non-global symbols (-Wl,-x)")
require_match("${cmake_code}"
    "\\$<\\$<NOT:\\$<CONFIG:Release>>:-Wl,-Map,\\$\\{MU_MAIN_MAP_FILE\\}>"
    "Linux/MinGW Release builds must omit -Wl,-Map by default")
require_match("${cmake_code}"
    "\\$<\\$<CONFIG:Release>:-Wl,-s>"
    "Linux/MinGW Release builds must strip symbol tables (-Wl,-s)")

# ClientLibrary NativeAOT Release build must suppress debug symbol emission unless MU_RELEASE_DEBUG_SYMBOLS is ON.
require_match("${cmake_code}"
    "-p:DebugType=\\$<IF:\\$<AND:\\$<CONFIG:Release>,\\$<NOT:\\$<BOOL:\\$\\{MU_RELEASE_DEBUG_SYMBOLS\\}>>>,none,portable>"
    "ClientLibrary must set DebugType=none for Release builds when MU_RELEASE_DEBUG_SYMBOLS is OFF")
require_match("${cmake_code}"
    "-p:DebugSymbols=\\$<IF:\\$<AND:\\$<CONFIG:Release>,\\$<NOT:\\$<BOOL:\\$\\{MU_RELEASE_DEBUG_SYMBOLS\\}>>>,false,true>"
    "ClientLibrary must set DebugSymbols=false for Release builds when MU_RELEASE_DEBUG_SYMBOLS is OFF")

message(STATUS "Validated Release symbol hardening contract")

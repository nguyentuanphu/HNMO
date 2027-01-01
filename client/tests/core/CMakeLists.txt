mu_add_test(
    NAME test_mu_timer
    SOURCES
        test_mu_timer.cpp
    LINK_LIBS
        MuClient
)

mu_add_test(
    NAME test_ground_truth
    SOURCES
        test_ground_truth.cpp
    LINK_LIBS
        MuClient
)

mu_add_test(
    NAME test_windows_console
    SOURCES
        test_windows_console.cpp
    LINK_LIBS
        MuClient
)

mu_add_test(
    NAME test_server_port
    SOURCES
        test_server_port.cpp
    LINK_LIBS
        MuClient
)

mu_add_test(
    NAME test_version_files
    SOURCES
        test_version_files.cpp
    LINK_LIBS
        MuClient
)
if(EXISTS "${CMAKE_SOURCE_DIR}/../VERSION")
    target_compile_definitions(test_version_files PRIVATE
        HNMO_TEST_ROOT_VERSION_FILE="${CMAKE_SOURCE_DIR}/../VERSION"
    )
endif()

mu_add_test(
    NAME test_reading_language_log
    SOURCES
        test_reading_language_log.cpp
    LINK_LIBS
        MuClient
)

mu_add_test(
    NAME test_narrow_path
    SOURCES
        test_narrow_path.cpp
    LINK_LIBS
        MuClient
)

mu_add_test(
    NAME test_scene_state
    SOURCES
        test_scene_state.cpp
    LINK_LIBS
        MuClient
)

mu_add_test(
    NAME test_scene_names
    SOURCES
        test_scene_names.cpp
    LINK_LIBS
        MuClient
)

mu_add_test(
    NAME test_audio_playback
    SOURCES
        test_audio_playback.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
    LINK_LIBS
        MuClient
)

mu_add_test(
    NAME test_winmain_hardening
    SOURCES
        test_winmain_hardening.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
    LINK_LIBS
        MuClient
)

mu_add_test(
    NAME test_platform_crypto
    SOURCES
        test_platform_crypto.cpp
    LINK_LIBS
        MuClient
)

mu_add_test(
    NAME test_teardown_stack
    SOURCES
        test_teardown_stack.cpp
)

mu_add_test(
    NAME test_staged_load
    SOURCES
        test_staged_load.cpp
)

mu_add_test(
    NAME test_mu_logger
    SOURCES
        test_mu_logger_static_init.cpp
        test_mu_logger_doctest.cpp
    LINK_LIBS
        MuClient
)

# The local-socket transport exists only in builds with the control socket.
if(ENABLE_CONTROL_SOCKET)
    mu_add_test(
        NAME test_local_socket
        SOURCES
            test_local_socket.cpp
            ${CMAKE_SOURCE_DIR}/src/source/Core/Platform/LocalSocket.cpp
        # The transport and the test's own client side are Winsock calls on
        # Windows; on POSIX they come from libc.
        LINK_LIBS
            $<$<BOOL:${WIN32}>:ws2_32>
    )
endif()

mu_add_test(
    NAME test_automation_ranges
    SOURCES
        test_automation_ranges.cpp
)

# The injected input paths in Winmain exist only in builds with the control
# socket, like the transport above.
if(ENABLE_CONTROL_SOCKET)
    mu_add_test(
        NAME test_synthetic_input
        SOURCES
            test_synthetic_input.cpp
            ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
        LINK_LIBS
            MuClient
    )

    # The tooltip commands' argument checks, which return before they need item data.
    mu_add_test(
        NAME test_control_tooltip_commands
        SOURCES
            test_control_tooltip_commands.cpp
            ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
        LINK_LIBS
            MuClient
    )

    # The item commands' argument checks, which return before they need item data.
    mu_add_test(
        NAME test_control_item_commands
        SOURCES
            test_control_item_commands.cpp
            ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
        LINK_LIBS
            MuClient
    )
endif()

mu_add_test(
    NAME test_frame_profiler
    SOURCES
        test_frame_profiler.cpp
)

mu_add_test(
    NAME test_cpu_usage_math
    SOURCES
        test_cpu_usage_math.cpp
)

mu_add_test(
    NAME gold_amount_tier_tests
    SOURCES
        test_gold_amount_tier.cpp
        ${CMAKE_SOURCE_DIR}/src/source/GameLogic/Items/GoldAmountTier.cpp
)

mu_add_test(
    NAME zen_amount_tests
    SOURCES
        test_zen_amount.cpp
)

mu_add_test(
    NAME number_parse_tests
    SOURCES
        test_number_parse.cpp
        ${CMAKE_SOURCE_DIR}/src/source/Core/Text/NumberParse.cpp
)

mu_add_test(
    NAME brand_shortcut_helper_tests
    SOURCES
        test_brand_shortcut_helper.cpp
        ${CMAKE_SOURCE_DIR}/src/source/Core/Platform/BrandShortcutHelper.cpp
)
if(WIN32)
    target_link_libraries(brand_shortcut_helper_tests PRIVATE ole32 shell32 uuid)
endif()

mu_add_test(
    NAME packet_parser_bounds_tests
    SOURCES
        test_packet_parser_bounds.cpp
        ${CMAKE_SOURCE_DIR}/src/source/Network/Server/PacketParserBounds.cpp
)

mu_add_test(
    NAME utf8_glyph_metrics_tests
    SOURCES
        test_utf8_glyph_metrics.cpp
        ${CMAKE_SOURCE_DIR}/src/source/Core/Text/Utf8GlyphMetrics.cpp
)

mu_add_test(
    NAME game_config_bounds_tests
    SOURCES
        test_game_config_bounds.cpp
        ${CMAKE_SOURCE_DIR}/src/source/Data/GameConfig/GameConfigValidation.cpp
)

mu_add_test(
    NAME utf8_buffer_guard_tests
    SOURCES
        test_utf8_buffer_guard.cpp
        ${CMAKE_SOURCE_DIR}/src/source/Core/Text/Utf8BufferGuard.cpp
)

mu_add_test(
    NAME asset_loader_guard_tests
    SOURCES
        test_asset_loader_guard.cpp
        ${CMAKE_SOURCE_DIR}/src/source/Core/Utilities/AssetLoaderGuard.cpp
)

mu_add_test(
    NAME viewport_and_clipboard_guard_tests
    SOURCES
        test_viewport_and_clipboard_guard.cpp
        ${CMAKE_SOURCE_DIR}/src/source/Core/Utilities/ViewportAndClipboardGuard.cpp
)

mu_add_test(
    NAME bug_report_context_collector_tests
    SOURCES
        test_bug_report_context_collector.cpp
        ${CMAKE_SOURCE_DIR}/src/source/Core/Utilities/BugReportContextCollector.cpp
)

mu_add_test(
    NAME font_glyph_fallback_guard_tests
    SOURCES
        test_font_glyph_fallback_guard.cpp
        ${CMAKE_SOURCE_DIR}/src/source/Core/Text/FontGlyphFallbackGuard.cpp
)

mu_add_test(
    NAME safe_filename_guard_tests
    SOURCES
        test_safe_filename_guard.cpp
        ${CMAKE_SOURCE_DIR}/src/source/Core/Utilities/SafeFilenameGuard.cpp
)

mu_add_test(
    NAME character_stat_format_tests
    SOURCES
        test_character_stat_format.cpp
        ${CMAKE_SOURCE_DIR}/src/source/GameLogic/Character/CharacterStatFormat.cpp
)

mu_add_test(
    NAME numeric_width_guard_tests
    SOURCES
        test_numeric_width_guard.cpp
        ${CMAKE_SOURCE_DIR}/src/source/Core/Utilities/NumericWidthGuard.cpp
)

mu_add_test(
    NAME vi_label_wrap_guard_tests
    SOURCES
        test_vi_label_wrap_guard.cpp
)
target_compile_definitions(vi_label_wrap_guard_tests PRIVATE
    HNMO_TEST_RMLUI_DIR="${CMAKE_SOURCE_DIR}/src/bin/Data/Interface/RmlUi"
)

mu_add_test(
    NAME host_brand_config_validator_tests
    SOURCES
        test_host_brand_config_validator.cpp
        ${CMAKE_SOURCE_DIR}/src/source/Core/Utilities/HostBrandConfigValidator.cpp
)

mu_add_test(
    NAME auto_play_policy_mapper_tests
    SOURCES
        test_auto_play_policy_mapper.cpp
        ${CMAKE_SOURCE_DIR}/src/source/GameLogic/MuHelper/AutoPlayPolicyMapper.cpp
)

mu_add_test(
    NAME pack_asset_preflight_validator_tests
    SOURCES
        test_pack_asset_preflight_validator.cpp
        ${CMAKE_SOURCE_DIR}/src/source/Core/Utilities/PackAssetPreflightValidator.cpp
)

mu_add_test(
    NAME vault_page_and_market_formatter_tests
    SOURCES
        test_vault_page_and_market_formatter.cpp
        ${CMAKE_SOURCE_DIR}/src/source/GameLogic/Items/VaultPageAndMarketFormatter.cpp
)

mu_add_test(
    NAME event_and_siege_hud_formatter_tests
    SOURCES
        test_event_and_siege_hud_formatter.cpp
        ${CMAKE_SOURCE_DIR}/src/source/GameLogic/Events/EventAndSiegeHudFormatter.cpp
)

mu_add_test(
    NAME startup_error_dialogs_tests
    SOURCES
        test_startup_error_dialogs.cpp
        ${CMAKE_SOURCE_DIR}/src/source/Core/Utilities/StartupErrorDialogs.cpp
)

mu_add_test(
    NAME npc_selection_tests
    SOURCES
        test_npc_selection.cpp
)

mu_add_test(
    NAME startup_crash_guard_tests
    SOURCES
        test_startup_crash_guard.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/StartupCrashGuard.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/HangWatchdog.cpp
)

mu_add_test(
    NAME hang_watchdog_tests
    SOURCES
        test_hang_watchdog.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/HangWatchdog.cpp
)

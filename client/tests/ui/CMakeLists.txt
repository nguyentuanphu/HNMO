# RmlLayoutFixture.cpp loads the themes and fonts for the tests that lay out RmlUi documents, here and in
# tests/data: compiled once for all of them.
mu_add_test_objects(NAME mu_test_rml_layout_fixture SOURCES RmlLayoutFixture.cpp LINK_LIBS mu_test_main MuClient)
target_compile_definitions(mu_test_rml_layout_fixture PRIVATE
    MU_RMLUI_DIR="${CMAKE_SOURCE_DIR}/src/bin/Data/Interface/RmlUi"
    MU_FONT_DIR="${CMAKE_SOURCE_DIR}/src/bin/fonts"
)

mu_add_test(
    NAME map_name_tests
    SOURCES
        test_map_name.cpp
        test_map_name_ornament.cpp
        test_text_fit.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
    LINK_LIBS MuClient Freetype::Freetype mu_test_rml_layout_fixture
)

target_compile_definitions(map_name_tests PRIVATE
    MU_RMLUI_DIR="${CMAKE_SOURCE_DIR}/src/bin/Data/Interface/RmlUi"
    MU_FONT_DIR="${CMAKE_SOURCE_DIR}/src/bin/fonts"
    MU_BIN_DIR="${CMAKE_SOURCE_DIR}/src/bin"
)
# GCC 13 reports a -Wstringop-overflow false positive in it with the precompiled header.
mu_allow_gcc13_stringop_overflow(map_name_tests test_map_name.cpp)

mu_add_test(
    NAME cursed_temple_skill_tests
    SOURCES
        test_cursed_temple_skill.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
    LINK_LIBS MuClient mu_test_rml_layout_fixture
)
target_compile_definitions(cursed_temple_skill_tests PRIVATE
    MU_BIN_DIR="${CMAKE_SOURCE_DIR}/src/bin"
)

mu_add_test(
    NAME rml_render_target_lifetime_tests
    SOURCES
        test_rml_render_target_lifetime.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
    LINK_LIBS MuClient
)

mu_add_test(
    NAME rml_image_crop_tests
    SOURCES test_rml_image_crop.cpp
    LINK_LIBS RmlUi::Core
)

mu_add_test(
    NAME guard_guild_lists_tests
    SOURCES
        test_guard_guild_lists.cpp
        ${CMAKE_SOURCE_DIR}/src/source/UI/Combat/GuardGuildLists.cpp
)

mu_add_test(
    NAME jewel_unmix_selection_tests
    SOURCES
        test_jewel_unmix_selection.cpp
        ${CMAKE_SOURCE_DIR}/src/source/GameLogic/Items/JewelUnmixSelection.cpp
)

mu_add_test(
    NAME buy_option_selection_tests
    SOURCES
        test_buy_option_selection.cpp
        ${CMAKE_SOURCE_DIR}/src/source/GameShop/BuyOptionSelection.cpp
)

mu_add_test(
    NAME storage_item_selection_tests
    SOURCES
        test_storage_item_selection.cpp
        ${CMAKE_SOURCE_DIR}/src/source/GameShop/StorageItemSelection.cpp
)

mu_add_test(
    NAME shop_script_list_tests
    SOURCES
        test_shop_script_list.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
    LINK_LIBS MuClient
)
target_compile_definitions(shop_script_list_tests PRIVATE
    MU_TEST_DATA_DIR="${CMAKE_SOURCE_DIR}/src/bin/Data"
)

# The shop's script texts in the player's language, checked against the shipped script files.
mu_add_test(
    NAME shop_script_text_tests
    SOURCES
        test_shop_script_text.cpp
        ${CMAKE_SOURCE_DIR}/src/source/GameShop/ScriptText.cpp
)
target_compile_definitions(shop_script_text_tests PRIVATE
    MU_TEST_DATA_DIR="${CMAKE_SOURCE_DIR}/src/bin/Data"
)

mu_add_test(
    NAME cash_shop_buttons_tests
    SOURCES
        test_cash_shop_buttons.cpp
        ${CMAKE_SOURCE_DIR}/src/source/GameShop/BalanceRefresh.cpp
        ${CMAKE_SOURCE_DIR}/src/source/GameShop/GiftMode.cpp
        ${CMAKE_SOURCE_DIR}/src/source/GameShop/HostWebsite.cpp
)

mu_add_test(
    NAME server_shop_prices_tests
    SOURCES
        test_server_shop_prices.cpp
        ${CMAKE_SOURCE_DIR}/src/source/GameShop/ServerShopPrices.cpp
)
target_compile_definitions(server_shop_prices_tests PRIVATE
    MU_SERVER_ANSWERS_DIR="${CMAKE_CURRENT_SOURCE_DIR}/server-answers"
)

# The host's banner: what its website answers, the request in the background, and the picture in a document.
mu_add_test(
    NAME host_banner_tests
    SOURCES
        test_host_banner.cpp
        ${CMAKE_SOURCE_DIR}/src/source/GameShop/HostBanner.cpp
        ${CMAKE_SOURCE_DIR}/src/source/GameShop/HostBannerRequest.cpp
        ${CMAKE_SOURCE_DIR}/src/source/GameShop/HostWebsite.cpp
        ${CMAKE_SOURCE_DIR}/src/source/UI/RmlBridge/RmlMemoryImage.cpp
    LINK_LIBS RmlUi::Core
)
target_include_directories(host_banner_tests PRIVATE ${CMAKE_SOURCE_DIR}/src/ThirdParty)
target_compile_definitions(host_banner_tests PRIVATE
    MU_TEST_DATA_DIR="${CMAKE_SOURCE_DIR}/src/bin/Data"
)

mu_add_test(
    NAME host_brand_tests
    SOURCES
        test_host_brand.cpp
        ${CMAKE_SOURCE_DIR}/src/source/GameShop/HostBrand.cpp
        ${CMAKE_SOURCE_DIR}/src/source/GameShop/HostBrandRequest.cpp
    LINK_LIBS OpenSSL::Crypto
)
target_include_directories(host_brand_tests PRIVATE ${CMAKE_SOURCE_DIR}/src/ThirdParty)

mu_add_test(
    NAME item_grid_geometry_tests
    SOURCES
        test_item_grid_geometry.cpp
        ${CMAKE_SOURCE_DIR}/src/source/UI/Inventory/ItemGridGeometry.cpp
)

mu_add_test(
    NAME inventory_move_rules_tests
    SOURCES
        test_inventory_move_rules.cpp
)

mu_add_test(
    NAME confirm_dialog_line_split_tests
    SOURCES
        test_confirm_dialog_line_split.cpp
)

mu_add_test(
    NAME ban_notice_store_tests
    SOURCES
        test_ban_notice_store.cpp
)
target_include_directories(ban_notice_store_tests PRIVATE ${CMAKE_SOURCE_DIR}/src/ThirdParty)

mu_add_test(
    NAME picked_stack_rules_tests
    SOURCES
        test_picked_stack_rules.cpp
)

mu_add_test(
    NAME equipment_move_lock_tests
    SOURCES
        test_equipment_move_lock.cpp
)

mu_add_test(
    NAME tooltip_placement_tests
    SOURCES
        test_tooltip_placement.cpp
        ${CMAKE_SOURCE_DIR}/src/source/UI/RmlBridge/RmlTooltipPlacement.cpp
)

mu_add_test(
    NAME socket_list_selection_tests
    SOURCES
        test_mix_server_preview.cpp
        test_socket_list_selection.cpp
        ${CMAKE_SOURCE_DIR}/src/source/UI/Inventory/SocketListSelection.cpp
)

mu_add_test(
    NAME experience_text_tests
    SOURCES test_experience_text.cpp
    LINK_LIBS MuClient
)

mu_add_test(
    NAME quest_skill_reward_tests
    SOURCES
        test_quest_skill_reward.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
    LINK_LIBS MuClient
)
target_compile_definitions(quest_skill_reward_tests PRIVATE
    MU_SERVER_ANSWERS_DIR="${CMAKE_CURRENT_SOURCE_DIR}/server-answers"
)

mu_add_test(
    NAME help_pages_tests
    SOURCES
        test_help_pages.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
    LINK_LIBS MuClient
)

# The options window's tuning rows of the Enhanced look, and their markup in both bundled themes.
mu_add_test(
    NAME tuning_rows_tests
    SOURCES test_tuning_rows.cpp
    LINK_LIBS MuClient
)
target_compile_definitions(tuning_rows_tests PRIVATE
    MU_RMLUI_DIR="${CMAKE_SOURCE_DIR}/src/bin/Data/Interface/RmlUi"
)

mu_add_test(
    NAME guild_mark_palette_tests
    SOURCES
        test_guild_mark_palette.cpp
        ${CMAKE_SOURCE_DIR}/src/source/Guild/GuildMarkPalette.cpp
)

mu_add_test(
    NAME rml_premultiply_tests
    SOURCES
        test_rml_premultiply.cpp
        ${CMAKE_SOURCE_DIR}/src/source/Render/RmlUi/RmlPremultiply.cpp
)

mu_add_test(
    NAME mini_map_layout_tests
    SOURCES
        test_mini_map_layout.cpp
        ${CMAKE_SOURCE_DIR}/src/source/UI/HUD/MiniMapLayout.cpp
)

mu_add_test(
    NAME rml_stacking_order_tests
    SOURCES
        test_rml_stacking_order.cpp
        ${CMAKE_SOURCE_DIR}/src/source/UI/RmlBridge/RmlStackingOrder.cpp
)
target_compile_definitions(rml_stacking_order_tests PRIVATE
    MU_CLIENT_SOURCE_DIR="${CMAKE_SOURCE_DIR}/src/source"
    MU_RMLUI_DIR="${CMAKE_SOURCE_DIR}/src/bin/Data/Interface/RmlUi"
)

# An element's box where it is drawn, transforms included (the S9 skill tooltips' anchor).
mu_add_test(
    NAME projected_box_tests
    SOURCES test_projected_box.cpp
)

mu_add_test(
    NAME character_class_step_tests
    SOURCES test_character_class_step.cpp
)

mu_add_test(
    NAME party_list_layout_tests
    SOURCES
        test_party_list_layout.cpp
        ${CMAKE_SOURCE_DIR}/src/source/UI/Party/PartyListLayout.cpp
)

mu_add_test(
    NAME text_search_tests
    SOURCES
        test_text_search.cpp
        ${CMAKE_SOURCE_DIR}/src/source/UI/Widgets/TextSearch.cpp
)

mu_add_test(
    NAME npc_name_storage_tests
    SOURCES
        test_npc_name_storage.cpp
        ${CMAKE_SOURCE_DIR}/src/source/Core/Text/WideString.cpp
)

mu_add_test(
    NAME monster_health_bar_tests
    SOURCES
        test_monster_health_bar.cpp
        ${CMAKE_SOURCE_DIR}/src/source/UI/Combat/MonsterHealthBar.cpp
)

mu_add_test(
    NAME ui_scaling_tests
    SOURCES
        test_ui_scaling.cpp
        ${CMAKE_SOURCE_DIR}/tests/data/ExecutableConfigFile.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
    LINK_LIBS MuClient
    # Saves the config.ini beside the executable, as theme_file_interface_tests does.
    RESOURCE_LOCK ui_executable_config_ini
)

mu_add_test(
    NAME mu_helper_tests
    SOURCES
        test_mu_helper.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
    LINK_LIBS MuClient mu_test_rml_layout_fixture
)
target_compile_definitions(mu_helper_tests PRIVATE
    MU_BIN_DIR="${CMAKE_SOURCE_DIR}/src/bin"
)

mu_add_test(
    NAME character_name_lifecycle_tests
    SOURCES test_character_name_lifecycle.cpp
    LINK_LIBS MuClient
)

mu_add_test(
    NAME window_geometry_tests
    SOURCES test_window_geometry.cpp
    LINK_LIBS MuClient
)

mu_add_test(
    NAME master_skill_tree_layout_tests
    SOURCES
        test_master_skill_tree_layout.cpp
    LINK_LIBS
        mu_test_master_skill_tree_layout
)

mu_add_test(
    NAME skill_icon_atlas_tests
    SOURCES
        test_skill_icon_atlas.cpp
        ${CMAKE_SOURCE_DIR}/src/source/UI/HUD/Skills/SkillIconAtlas.cpp
    LINK_LIBS
        mu_test_master_skill_tree_layout
)
# The rank 6-9 skills' icons have to name sprites the bundled themes define, Season 9 cells included.
target_compile_definitions(skill_icon_atlas_tests PRIVATE
    MU_RMLUI_DIR="${CMAKE_SOURCE_DIR}/src/bin/Data/Interface/RmlUi"
    MU_BIN_DIR="${CMAKE_SOURCE_DIR}/src/bin"
)

mu_add_test(
    NAME rml_draggable_tests
    SOURCES test_rml_draggable.cpp
    LINK_LIBS MuClient
)

mu_add_test(
    NAME window_placement_layout_tests
    SOURCES test_window_placement_layout.cpp
    LINK_LIBS MuClient
)
target_compile_definitions(window_placement_layout_tests PRIVATE
    MU_RMLUI_DIR="${CMAKE_SOURCE_DIR}/src/bin/Data/Interface/RmlUi")

mu_add_test(
    NAME rml_model_binder_tests
    SOURCES test_rml_model_binder.cpp
    LINK_LIBS MuClient
)

mu_add_test(
    NAME rml_themed_view_tests
    SOURCES
        test_rml_themed_view.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
    LINK_LIBS MuClient
)

mu_add_test(
    NAME world_label_layer_tests
    SOURCES
        test_world_label_layer.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
    LINK_LIBS MuClient
)

mu_add_test(
    NAME rml_counter_scale_tests
    SOURCES
        test_rml_counter_scale.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
    LINK_LIBS MuClient
)

mu_add_test(
    NAME rml_slot_placement_tests
    SOURCES
        test_rml_slot_placement.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
    LINK_LIBS MuClient
)

mu_add_test(
    NAME rml_party_trade_layout_tests
    SOURCES
        test_rml_party_trade_layout.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
    LINK_LIBS MuClient mu_test_rml_layout_fixture
)
target_compile_definitions(rml_party_trade_layout_tests PRIVATE
    MU_LOCALIZATION_DIR="${CMAKE_SOURCE_DIR}/src/Localization"
)

mu_add_test(
    NAME rml_quest_dialog_layout_tests
    SOURCES
        test_rml_quest_dialog_layout.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
    LINK_LIBS MuClient mu_test_rml_layout_fixture
)
target_compile_definitions(rml_quest_dialog_layout_tests PRIVATE
    MU_LOCALIZATION_DIR="${CMAKE_SOURCE_DIR}/src/Localization"
)

mu_add_test(
    NAME item_grid_px_tests
    SOURCES
        test_item_grid_px.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
    LINK_LIBS MuClient
)

mu_add_test(
    NAME rml_scale_inputs_tests
    SOURCES
        test_rml_scale_inputs.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
    LINK_LIBS MuClient
)

mu_add_test(
    NAME rml_runtime_scale_tests
    SOURCES
        test_rml_runtime_scale.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
    LINK_LIBS MuClient
)

mu_add_test(
    NAME theme_file_interface_tests
    SOURCES
        test_theme_file_interface.cpp
        test_theme_inheritance.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
    LINK_LIBS MuClient
    # Choosing a theme saves the config.ini beside the executable, as ui_scaling_tests does.
    RESOURCE_LOCK ui_executable_config_ini
)
target_compile_definitions(theme_file_interface_tests PRIVATE
    MU_FONT_DIR="${CMAKE_SOURCE_DIR}/src/bin/fonts"
    MU_RMLUI_DIR="${CMAKE_SOURCE_DIR}/src/bin/Data/Interface/RmlUi"
    MU_CLIENT_SOURCE_DIR="${CMAKE_SOURCE_DIR}/src/source"
)

mu_add_test(
    NAME rml_friend_window_identity_tests
    SOURCES test_rml_friend_window_identity.cpp
    LINK_LIBS MuClient
)

mu_add_test(
    NAME generic_dialog_lifetime_tests
    SOURCES
        test_generic_dialog_lifetime.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
    LINK_LIBS MuClient
)

mu_add_test(
    NAME rml_document_scene_tests
    SOURCES
        test_rml_document_scene.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
    LINK_LIBS MuClient
)

add_executable(rml_text_layout_tests
    test_rml_text_layout.cpp
    RmlTextLayoutAudit.cpp
)
target_link_libraries(rml_text_layout_tests PRIVATE mu_test_main mu_test_winmain mu_test_rml_layout_fixture)
target_include_directories(rml_text_layout_tests PRIVATE ${CMAKE_SOURCE_DIR}/src/source)
if(MSVC)
    target_compile_options(rml_text_layout_tests PRIVATE /utf-8)
endif()
mu_test_use_pch(rml_text_layout_tests)
add_test(
    NAME rml_text_layout_baseline
    COMMAND "${Python3_EXECUTABLE}" "${CMAKE_CURRENT_SOURCE_DIR}/prepare_rml_text_layout.py"
        --repo "${CMAKE_SOURCE_DIR}"
        --generated "${CMAKE_BINARY_DIR}/Generated"
        --executable "$<TARGET_FILE:rml_text_layout_tests>"
        --output "${CMAKE_BINARY_DIR}/text-layout-baseline"
)

mu_add_test(
    NAME rml_styling_regression_tests
    SOURCES
        test_rml_styling_regressions.cpp
        test_season_nine_character_screen.cpp
        test_hnmo_window_frames.cpp
        test_s9_window_parts.cpp
        test_desktop_style_guard.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
    LINK_LIBS MuClient mu_test_rml_layout_fixture
)
target_compile_definitions(rml_styling_regression_tests PRIVATE
    MU_TEST_S9_PLACES="${CMAKE_SOURCE_DIR}/tests/data/s9_window_places.tsv"
    MU_RMLUI_DIR="${CMAKE_SOURCE_DIR}/src/bin/Data/Interface/RmlUi"
    MU_DATA_DIR="${CMAKE_SOURCE_DIR}/src/bin/Data"
    MU_CLIENT_SOURCE_DIR="${CMAKE_SOURCE_DIR}/src/source"
    MU_FONT_DIR="${CMAKE_SOURCE_DIR}/src/bin/fonts"
)

mu_add_test(
    NAME rml_click_sound_tests
    SOURCES
        test_rml_click_sounds.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
    LINK_LIBS MuClient mu_test_rml_layout_fixture
)

mu_add_test(
    NAME v7_hnmo_windows_tests
    SOURCES
        test_hnmo_gift_box.cpp
        test_hnmo_money_windows.cpp
        test_hnmo_ranking_window.cpp
        test_hnmo_stat_windows.cpp
        test_hnmo_window_answers.cpp
        test_hnmo_window_list.cpp
        test_pentagram_texts.cpp
        test_v7_hnmo_windows.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
    LINK_LIBS MuClient mu_test_rml_layout_fixture
)
target_compile_definitions(v7_hnmo_windows_tests PRIVATE
    MU_SERVER_ANSWERS_DIR="${CMAKE_CURRENT_SOURCE_DIR}/server-answers"
    MU_RMLUI_DIR="${CMAKE_SOURCE_DIR}/src/bin/Data/Interface/RmlUi"
)

mu_add_test(
    NAME login_credential_warning_tests
    SOURCES
        test_login_credential_warning.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
    LINK_LIBS MuClient
    RESOURCE_LOCK ui_executable_config_ini
)
target_compile_definitions(login_credential_warning_tests PRIVATE
    MU_RMLUI_DIR="${CMAKE_SOURCE_DIR}/src/bin/Data/Interface/RmlUi"
    MU_FONT_DIR="${CMAKE_SOURCE_DIR}/src/bin/fonts"
)

mu_add_test(
    NAME items_money_ui_round2_tests
    SOURCES
        test_items_money_ui_round2.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
    LINK_LIBS MuClient mu_test_rml_layout_fixture
)
target_compile_definitions(items_money_ui_round2_tests PRIVATE
    MU_SERVER_ANSWERS_DIR="${CMAKE_CURRENT_SOURCE_DIR}/server-answers"
    MU_RMLUI_DIR="${CMAKE_SOURCE_DIR}/src/bin/Data/Interface/RmlUi"
    MU_BIN_DIR="${CMAKE_SOURCE_DIR}/src/bin"
)

mu_add_test(
    NAME trade_wait_tests
    SOURCES
        test_trade_wait.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
    LINK_LIBS MuClient
)

mu_add_test(
    NAME inspect_and_events_tests
    SOURCES
        test_inspect_and_events.cpp
        ${CMAKE_SOURCE_DIR}/src/source/UI/QoL/EquipmentInspectWindow.cpp
        ${CMAKE_SOURCE_DIR}/src/source/UI/QoL/EventsTimetableWindow.cpp
)
target_include_directories(inspect_and_events_tests PRIVATE ${CMAKE_SOURCE_DIR}/src/ThirdParty)

mu_add_test(
    NAME live_events_3d_tests
    SOURCES
        test_live_events_3d.cpp
        ${CMAKE_SOURCE_DIR}/src/source/UI/QoL/LiveEvents3dState.cpp
)
target_include_directories(live_events_3d_tests PRIVATE ${CMAKE_SOURCE_DIR}/src/ThirdParty)

mu_add_test(
    NAME live_events_watch_process_tests
    SOURCES
        test_live_events_watch_process.cpp
        ${CMAKE_SOURCE_DIR}/src/source/UI/QoL/LiveEventsWatchProcess.cpp
)
target_include_directories(live_events_watch_process_tests PRIVATE ${CMAKE_SOURCE_DIR}/src/ThirdParty)

mu_add_test(
    NAME live_events_watch_window_tests
    SOURCES
        test_live_events_watch_window.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
    LINK_LIBS MuClient
)

mu_add_test(
    NAME ping_display_tests
    SOURCES
        test_ping_display.cpp
        ${CMAKE_SOURCE_DIR}/src/source/UI/HUD/PingDisplay.cpp
)

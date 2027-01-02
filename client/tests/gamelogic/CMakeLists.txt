mu_add_test(
    NAME test_quest_words_translation
    SOURCES
        test_quest_words_translation.cpp
    LINK_LIBS
        MuClient
)

mu_add_test(
    NAME test_boid_steering
    SOURCES
        test_boid_steering.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
    LINK_LIBS
        MuClient
)

mu_add_test(
    NAME test_bird_landing
    SOURCES
        test_bird_landing.cpp
    LINK_LIBS
        MuClient
)

mu_add_test(
    NAME test_head_movement
    SOURCES
        test_head_movement.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
    LINK_LIBS
        MuClient
)

mu_add_test(
    NAME test_earthquake_falloff
    SOURCES
        test_earthquake_falloff.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
    LINK_LIBS
        MuClient
)

mu_add_test(
    NAME test_effect_draw
    SOURCES
        test_effect_draw.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
    LINK_LIBS
        MuClient
)

mu_add_test(
    NAME test_character_effects_phase
    SOURCES
        test_character_effects_phase.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
    LINK_LIBS
        MuClient
)
# The shipped looks, which the item looks that are data draw with (ShippedLooksScope.h).
target_compile_definitions(test_character_effects_phase PRIVATE MU_TEST_DATA_DIR="${CMAKE_SOURCE_DIR}/src/bin/Data")

# The draw guard on the gameplay random sequences: no control socket code, so it builds and runs without the socket.
mu_add_test(
    NAME test_draw_random_guard
    SOURCES
        test_draw_random_guard.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
    LINK_LIBS
        MuClient
)
target_compile_definitions(test_draw_random_guard PRIVATE MU_TEST_DATA_DIR="${CMAKE_SOURCE_DIR}/src/bin/Data")

mu_add_test(
    NAME test_repeated_draws
    SOURCES
        test_repeated_draws.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
    LINK_LIBS
        MuClient
)

mu_add_test(
    NAME test_reference_frame_steps
    SOURCES
        test_reference_frame_steps.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
    LINK_LIBS
        MuClient
)

mu_add_test(
    NAME test_tornado_spin
    SOURCES
        test_tornado_spin.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
    LINK_LIBS
        MuClient
)

mu_add_test(
    NAME test_direction_turning
    SOURCES
        test_direction_turning.cpp
    LINK_LIBS
        MuClient
)

mu_add_test(
    NAME test_personal_shop_currency
    SOURCES
        test_personal_shop_currency.cpp
    LINK_LIBS
        MuClient
)

mu_add_test(
    NAME test_helper_attack_rotation
    SOURCES
        test_helper_attack_rotation.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
    LINK_LIBS MuClient
)
if(WIN32 AND TARGET ClientLibrary)
    target_compile_definitions(test_helper_attack_rotation PRIVATE
        MU_TEST_COMBAT_AOT_TRANSPORT=1
        MU_BIN_DIR="${CMAKE_SOURCE_DIR}/src/bin"
    )
    target_link_libraries(test_helper_attack_rotation PRIVATE ws2_32)
    add_dependencies(test_helper_attack_rotation ClientLibrary)
    add_custom_command(TARGET test_helper_attack_rotation PRE_LINK
        COMMAND ${CMAKE_COMMAND} -E copy_if_different
            "${CMAKE_BINARY_DIR}/src/HNMO.Client.Library.dll"
            "$<TARGET_FILE_DIR:test_helper_attack_rotation>/HNMO.Client.Library.dll"
        COMMENT "Staging ClientLibrary beside the combat test"
        VERBATIM
    )
endif()

mu_add_test(
    NAME test_ancient_set_options
    SOURCES
        test_ancient_set_options.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
    LINK_LIBS
        MuClient
)

mu_add_test(
    NAME test_party_member_skill
    SOURCES
        test_party_member_skill.cpp
    LINK_LIBS
        MuClient
)

# The rank 6-9 active master skills: classes, cast shape, range, and both realms' skill names.
mu_add_test(
    NAME test_master_active_skills
    SOURCES
        test_master_active_skills.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
    LINK_LIBS
        MuClient
)
target_compile_definitions(test_master_active_skills PRIVATE
    MU_TEST_DATA_DIR="${CMAKE_SOURCE_DIR}/src/bin/Data"
)

mu_add_test(
    NAME test_helper_actions
    SOURCES
        test_helper_actions.cpp
        test_skill_list_hotkeys.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
    LINK_LIBS MuClient
)

mu_add_test(
    NAME test_received_attack_target
    SOURCES
        test_received_attack_target.cpp
        test_attack_target_effects.cpp
        ../monsters/MonsterModelRecorder.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
    LINK_LIBS MuClient
)

target_compile_definitions(test_received_attack_target PRIVATE MU_TEST_DATA_DIR="${CMAKE_SOURCE_DIR}/src/bin/Data")

mu_add_test(
    NAME test_skill_hotkey_configuration
    SOURCES
        test_skill_hotkey_configuration.cpp
)

mu_add_test(
    NAME test_skill_mana_cost
    SOURCES
        test_skill_mana_cost.cpp
)

mu_add_test(
    NAME test_skill_data_range
    SOURCES
        test_skill_data_range.cpp
)

mu_add_test(
    NAME test_skill_cooldown_memory
    SOURCES
        test_skill_cooldown_memory.cpp
)

mu_add_test(
    NAME test_move_cost
    SOURCES
        test_move_cost.cpp
    LINK_LIBS
        MuClient
)

mu_add_test(
    NAME test_item_stack_limits
    SOURCES
        test_item_stack_limits.cpp
    LINK_LIBS
        MuClient
)

mu_add_test(
    NAME test_server_character_values
    SOURCES
        test_server_character_values.cpp
)

mu_add_test(
    NAME test_server_skill_requirements
    SOURCES
        test_server_skill_requirements.cpp
)

mu_add_test(
    NAME test_mix_offers
    SOURCES
        test_mix_offers.cpp
)

mu_add_test(
    NAME test_hnmo_skills
    SOURCES
        test_hnmo_skills.cpp
        ${CMAKE_SOURCE_DIR}/src/source/GameLogic/Skills/HnmoSkills.cpp
        ${CMAKE_SOURCE_DIR}/src/source/UI/HUD/Skills/SkillIconAtlas.cpp
        ${CMAKE_SOURCE_DIR}/src/source/UI/HUD/Skills/MasterSkillTreeLayout.cpp
)

# The Season 9 server feature packets (Gremory Case, matching, store search): game-free, with nlohmann/json.
mu_add_test(
    NAME test_s9_server_features
    SOURCES
        test_s9_server_features.cpp
        ${CMAKE_SOURCE_DIR}/src/source/GameLogic/SeasonNine/S9ServerFeatures.cpp
)
target_include_directories(test_s9_server_features PRIVATE ${CMAKE_SOURCE_DIR}/src/ThirdParty)

mu_add_test(
    NAME test_multi_season_class_and_slot_guard
    SOURCES
        test_multi_season_class_and_slot_guard.cpp
        ${CMAKE_SOURCE_DIR}/src/source/GameLogic/SeasonNine/MultiSeasonClassAndSlotGuard.cpp
)

mu_add_test(
    NAME test_hnmo_pak
    SOURCES
        test_hnmo_pak.cpp
    LINK_LIBS
        mu_test_season_data
        mu_test_path_resolve
)

mu_add_test(
    NAME test_event_level_bands
    SOURCES
        test_event_level_bands.cpp
    LINK_LIBS
        MuClient
)

mu_add_test(
    NAME test_trial_quest_texts
    SOURCES
        test_trial_quest_texts.cpp
    LINK_LIBS
        MuClient
)

mu_add_test(
    NAME test_server_numbers
    SOURCES
        test_server_numbers.cpp
    LINK_LIBS
        MuClient
)

mu_add_test(
    NAME test_rider_in_saddle
    SOURCES
        test_rider_in_saddle.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
    LINK_LIBS
        MuClient
)

mu_add_test(
    NAME test_flame_strike_and_skill_parity
    SOURCES
        test_flame_strike_and_skill_parity.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
    LINK_LIBS
        MuClient
)
target_compile_definitions(test_flame_strike_and_skill_parity PRIVATE MU_BIN_DIR="${CMAKE_SOURCE_DIR}/src/bin")

mu_add_test(
    NAME test_items_money_logic_round2
    SOURCES
        test_items_money_logic_round2.cpp
        ${CMAKE_SOURCE_DIR}/src/source/App/Platform/Windows/Winmain.cpp
    LINK_LIBS
        MuClient
)
target_compile_definitions(test_items_money_logic_round2 PRIVATE
    MU_TEST_DATA_DIR="${CMAKE_SOURCE_DIR}/src/bin/Data"
    MU_BIN_DIR="${CMAKE_SOURCE_DIR}/src/bin"
)
if(WIN32)
    target_link_libraries(test_items_money_logic_round2 PRIVATE ws2_32)
endif()
if(TARGET ClientLibraryCodegen)
    if(APPLE)
        set(_mu_round2_dotnet_lib "HNMO.Client.Library.dylib")
    elseif(UNIX)
        set(_mu_round2_dotnet_lib "HNMO.Client.Library.so")
    else()
        set(_mu_round2_dotnet_lib "HNMO.Client.Library.dll")
    endif()
    add_dependencies(test_items_money_logic_round2 ClientLibraryCodegen)
    add_custom_command(TARGET test_items_money_logic_round2 PRE_LINK
        COMMAND ${CMAKE_COMMAND} -E copy_if_different
            "${CMAKE_BINARY_DIR}/src/${_mu_round2_dotnet_lib}"
            "$<TARGET_FILE_DIR:test_items_money_logic_round2>/${_mu_round2_dotnet_lib}"
        COMMENT "Staging ${_mu_round2_dotnet_lib} beside test_items_money_logic_round2"
        VERBATIM
    )
endif()

mu_add_test(
    NAME cross_host_arena_gate_tests
    SOURCES
        test_cross_host_arena_gate.cpp
        ${CMAKE_SOURCE_DIR}/src/source/GameLogic/CrossHost/CrossHostArenaGate.cpp
)
target_include_directories(cross_host_arena_gate_tests PRIVATE ${CMAKE_SOURCE_DIR}/src/ThirdParty)

mu_add_test(
    NAME autoplay_host_policy_tests
    SOURCES
        test_autoplay_host_policy.cpp
        ${CMAKE_SOURCE_DIR}/src/source/GameLogic/Automation/AutoPlayHostPolicy.cpp
)
target_include_directories(autoplay_host_policy_tests PRIVATE ${CMAKE_SOURCE_DIR}/src/ThirdParty)

mu_add_test(
    NAME gear_comparison_and_transmog_tests
    SOURCES
        test_gear_comparison_and_transmog.cpp
        ${CMAKE_SOURCE_DIR}/src/source/GameLogic/Items/GearComparisonAndTransmog.cpp
)

mu_add_test(
    NAME drop_guide_query_model_tests
    SOURCES
        test_drop_guide_query_model.cpp
        ${CMAKE_SOURCE_DIR}/src/source/GameLogic/Items/DropGuideQueryModel.cpp
        ${CMAKE_SOURCE_DIR}/src/source/GameLogic/Items/GearComparisonAndTransmog.cpp
)
target_include_directories(drop_guide_query_model_tests PRIVATE ${CMAKE_SOURCE_DIR}/src/ThirdParty)

mu_add_test(
    NAME dev_qa_bot_studio_tests
    SOURCES
        test_dev_qa_bot_studio.cpp
        ${CMAKE_SOURCE_DIR}/src/source/GameLogic/DevQa/DevQaBotStudio.cpp
        ${CMAKE_SOURCE_DIR}/src/source/GameLogic/DevQa/DevQaScenarios.cpp
    LINK_LIBS
        OpenSSL::Crypto
)
target_include_directories(dev_qa_bot_studio_tests PRIVATE ${CMAKE_SOURCE_DIR}/src/ThirdParty)

mu_add_test(
    NAME account_safety_state_tests
    SOURCES
        test_account_safety_state.cpp
        ${CMAKE_SOURCE_DIR}/src/source/GameLogic/Items/AccountSafetyState.cpp
)
target_include_directories(account_safety_state_tests PRIVATE ${CMAKE_SOURCE_DIR}/src/ThirdParty)

mu_add_test(
    NAME custom_ranks_state_tests
    SOURCES
        test_custom_ranks_state.cpp
        ${CMAKE_SOURCE_DIR}/src/source/Render/Look/CustomRanksState.cpp
        ${CMAKE_SOURCE_DIR}/src/source/Render/Look/CustomVisualsClient.cpp
        ${CMAKE_SOURCE_DIR}/src/source/GameLogic/Items/GearComparisonAndTransmog.cpp
        ${CMAKE_SOURCE_DIR}/src/source/World/MapInfra/MapOverrideClient.cpp
    LINK_LIBS
        OpenSSL::Crypto
)
target_include_directories(custom_ranks_state_tests PRIVATE ${CMAKE_SOURCE_DIR}/src/ThirdParty)

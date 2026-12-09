# Include from hosts/vita/game.cmake after the Vita executable has been declared.
if(NOT RADICAL_VITA_HTTP)
  message(FATAL_ERROR "The Vita Relay adapter uses the shared Vita HTTP networking initialization and TLS libraries.")
endif()

target_sources(radical_vita_game PRIVATE
  "${CMAKE_CURRENT_LIST_DIR}/src/radical_relay_icalls.cpp"
  "${CMAKE_CURRENT_LIST_DIR}/src/relay_worker.cpp"
  "${CMAKE_CURRENT_LIST_DIR}/src/relay_link.cpp"
  "${CMAKE_CURRENT_LIST_DIR}/src/utp_channel.cpp"
  "${CMAKE_CURRENT_LIST_DIR}/src/unity_web_request.cpp")
target_include_directories(radical_vita_game PRIVATE "${CMAKE_SOURCE_DIR}/runtime")
target_compile_definitions(radical_vita_game PRIVATE MBEDTLS_PSK_MAX_LEN=64 CURL_STATICLIB)

# Apply the port's draw allowlist only to the translation units that consume it.
set_property(SOURCE runtime/render/renderer.cpp runtime/render/sprite.cpp APPEND PROPERTY
  COMPILE_DEFINITIONS "RADICAL_VITA_MESH_BATCH_CONFIG=\"${CMAKE_CURRENT_LIST_DIR}/mesh_batch_config.inc\"")

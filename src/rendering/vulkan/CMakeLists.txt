cmake_minimum_required(VERSION 3.16)
project(KoeVertexBindings LANGUAGES CXX)

find_path(VULKAN_HEADERS vulkan/vk_layer.h REQUIRED)
add_library(KoeVertexBindings SHARED KoeVertexBindingsLayer.cpp)
target_include_directories(KoeVertexBindings PRIVATE ${VULKAN_HEADERS})
target_compile_features(KoeVertexBindings PRIVATE cxx_std_17)
set_target_properties(KoeVertexBindings PROPERTIES CXX_VISIBILITY_PRESET hidden)
if(CMAKE_SYSTEM_NAME STREQUAL "Linux")
    set(exports "${CMAKE_CURRENT_SOURCE_DIR}/KoeVertexBindings.map")
    target_link_options(KoeVertexBindings PRIVATE "LINKER:--version-script=${exports},--exclude-libs,ALL")
    set_property(TARGET KoeVertexBindings APPEND PROPERTY LINK_DEPENDS "${exports}")
endif()
if(CMAKE_SYSTEM_NAME STREQUAL "Linux" AND CMAKE_SYSTEM_PROCESSOR MATCHES "^(x86_64|AMD64)$"
   AND CMAKE_CXX_COMPILER_ID STREQUAL "GNU")
    # Keep dynamic TLS for a dlopen'ed layer, with the descriptor fast path when available.
    target_compile_options(KoeVertexBindings PRIVATE -mtls-dialect=gnu2)
endif()
configure_file(VK_LAYER_KOE_vertex_bindings.json VK_LAYER_KOE_vertex_bindings.json COPYONLY)

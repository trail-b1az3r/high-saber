cmake_minimum_required(VERSION 3.21)

file(READ "${CMAKE_CURRENT_LIST_DIR}/qpm2.json" QPM_PACKAGE_JSON)
string(JSON MOD_VERSION GET "${QPM_PACKAGE_JSON}" version)
string(JSON MOD_ID GET "${QPM_PACKAGE_JSON}" id)
set(COMPILE_ID "${MOD_ID}")
set(EXTERN_DIR "${CMAKE_CURRENT_LIST_DIR}/extern")
project(${COMPILE_ID})

function(recurse_files output pattern)
    file(GLOB_RECURSE ${output} CONFIGURE_DEPENDS "${pattern}")
    set(${output} "${${output}}" PARENT_SCOPE)
endfunction()

# export compile commands for significantly better intellisense
set(CMAKE_EXPORT_COMPILE_COMMANDS ON)

# c++ standard
# set by scripts/for-1.45.3.sh, whose packages need C++23
if(BEAT_SABER_1_45_3)
    set(CMAKE_CXX_STANDARD 23)
else()
    set(CMAKE_CXX_STANDARD 20)
endif()
set(CMAKE_CXX_STANDARD_REQUIRED 20)

# define that stores the actual source directory
set(SOURCE_DIR ${CMAKE_CURRENT_SOURCE_DIR}/src)
set(INCLUDE_DIR ${CMAKE_CURRENT_SOURCE_DIR}/include)

# compile options used
add_compile_options(-frtti -fexceptions)
add_compile_options(-O3)

# compile definitions used
add_compile_definitions(VERSION=\"${MOD_VERSION}\")
add_compile_definitions(MOD_ID=\"${MOD_ID}\")
# set by scripts/for-1.40.6.sh
if(BEAT_SABER_1_40_6)
    add_compile_definitions(BEAT_SABER_1_40_6)
endif()
if(BEAT_SABER_1_45_3)
    add_compile_definitions(BEAT_SABER_1_45_3)
endif()

string(LENGTH "${CMAKE_CURRENT_LIST_DIR}/" FOLDER_LENGTH)
add_compile_definitions("PAPER_ROOT_FOLDER_LENGTH=${FOLDER_LENGTH}")

# recursively get all src files
recurse_files(cpp_file_list ${SOURCE_DIR}/*.cpp)
recurse_files(c_file_list ${SOURCE_DIR}/*.c)

recurse_files(inline_hook_c ${EXTERN_DIR}/includes/beatsaber-hook/shared/inline-hook/*.c)
recurse_files(inline_hook_cpp ${EXTERN_DIR}/includes/beatsaber-hook/shared/inline-hook/*.cpp)

# add all src files to compile
add_library(
    ${COMPILE_ID} SHARED ${cpp_file_list} ${c_file_list} ${inline_hook_c} ${inline_hook_cpp}
)

# add include dir as include dir
target_include_directories(${COMPILE_ID} PRIVATE ${INCLUDE_DIR})

target_link_libraries(${COMPILE_ID} PRIVATE -llog -lz)
# libcurl is linked in: kept to ourselves, so it never mixes with the one another mod brings
target_link_options(${COMPILE_ID} PRIVATE -Wl,--exclude-libs,ALL)

# QPM 2 resolves package headers and binaries into extern/ and writes toolchain.json.
include("${CMAKE_CURRENT_LIST_DIR}/cmake/qpm-toolchain.cmake")
qpm_apply_toolchain(${COMPILE_ID})

# include assets
include(extern/includes/metacore/shared/assets.cmake)

add_custom_command(
    TARGET ${COMPILE_ID}
    POST_BUILD
    COMMAND ${CMAKE_STRIP} -d --strip-all "lib${COMPILE_ID}.so" -o "stripped_lib${COMPILE_ID}.so"
    COMMENT "Strip debug symbols done on final binary."
)

add_custom_command(
    TARGET ${COMPILE_ID}
    POST_BUILD
    COMMAND ${CMAKE_COMMAND} -E make_directory debug
    COMMENT "Rename the lib to debug_ since it has debug symbols"
)

add_custom_command(
    TARGET ${COMPILE_ID}
    POST_BUILD
    COMMAND ${CMAKE_COMMAND} -E rename lib${COMPILE_ID}.so debug/lib${COMPILE_ID}.so
    COMMENT "Rename the lib to debug_ since it has debug symbols"
)

add_custom_command(
    TARGET ${COMPILE_ID}
    POST_BUILD
    COMMAND ${CMAKE_COMMAND} -E rename stripped_lib${COMPILE_ID}.so lib${COMPILE_ID}.so
    COMMENT "Rename the stripped lib to regular"
)

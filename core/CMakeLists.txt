cmake_minimum_required(VERSION 3.20)

# LatteCore — injected DLL for Rivals silent aim + magic bullet.
# Built as a stripped, obfuscated x64 DLL designed for manual-map injection (not LoadLibrary).
# Phase 1 scope: minimal bootstrap, PEB-safe entry point, IPC pipe to Latte.exe.
# Phase 2-5 scope (later sessions): Luau VM pattern scan, workspace:Raycast VEH hook, silent-aim + magic-bullet
# logic, evasion engineering.

project(LatteCore CXX)

set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_CXX_EXTENSIONS OFF)

# Static link the CRT so the DLL has zero import dependencies Byfron can scan.
set(CMAKE_MSVC_RUNTIME_LIBRARY "MultiThreaded")

add_library(LatteCore SHARED
    src/dllmain.cpp
    src/ipc.cpp
    src/hook.cpp
    src/pattern.cpp
    src/evasion.cpp
    src/luau.cpp
    src/resolve.cpp
)

target_include_directories(LatteCore PRIVATE include)

# No standard DLL metadata — reduce signature surface for Byfron's PE header scans.
# ManifestOff, no version resource, no icon.
set_target_properties(LatteCore PROPERTIES
    OUTPUT_NAME "LatteCore"
    SUFFIX ".dll"
    PREFIX ""
    LINK_FLAGS "/SUBSYSTEM:WINDOWS /MANIFEST:NO /DEBUG:NONE /ENTRY:DllMain"
)

# Release-only, no debug symbols shipped. Symbols stripped post-build.
target_compile_options(LatteCore PRIVATE
    /O2           # Speed optimization (also helps obfuscate by inlining)
    /GS-          # No security cookie (reduces recognizable stub)
    /Oi           # Intrinsic functions
    /GL           # Whole program optimization
    /Gy           # Function-level linking
    /GR-          # No RTTI
    /EHs-c-       # No exceptions (smaller, no exception tables Byfron can scan)
    /guard:cf-    # No CFG (smaller, fewer imports)
    /Zc:threadSafeInit-
    /DNOMINMAX
    /DWIN32_LEAN_AND_MEAN
    /D_CRT_SECURE_NO_WARNINGS
)

target_link_options(LatteCore PRIVATE
    /LTCG         # Link-time code generation
    /OPT:REF
    /OPT:ICF
)

target_link_libraries(LatteCore PRIVATE ntdll)

# Byfron-evasion build notes:
# - Static CRT only — no msvcrt dependency in imports table
# - /NOENTRY + explicit /ENTRY:DllMain — minimal CRT init runs, DllMain called directly
# - /GUARD:CF- — no Control Flow Guard metadata (smaller fingerprint)
# - /DEBUG:NONE — no PDB reference in DLL
# - No exceptions — no SEH/C++ exception tables that signature scans use to identify compilers
# - Phase 4 will add: VMProtect-style control flow flattening, string encryption via compile-time hashing,
#   dynamic API resolution via PEB walk + export hash matching (no imports at all)

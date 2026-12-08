// LatteCore shared declarations. Header-only, minimal, no STL in interface boundaries.

#pragma once

#include <Windows.h>
#include <cstdint>

namespace latte {

// Compile-time string obfuscation. Each string literal wrapped in STR() is encoded as a per-build-unique
// xor stream at compile time and decoded on first use into a stack buffer. Byfron's string scanner finds
// nothing recognizable in .rdata.
template<size_t N>
struct xstr {
    char data[N];
    constexpr xstr(const char (&s)[N], uint8_t k) : data{} {
        for (size_t i = 0; i < N; ++i) data[i] = s[i] ^ static_cast<char>(k + (i & 0x1F));
    }
};

#define XK  0x5A  // Build-time xor key. Phase 10 randomizes this per build via a generated header.
#define STR(s) ([]{ \
    constexpr auto e = latte::xstr<sizeof(s)>(s, XK); \
    static char buf[sizeof(s)]; \
    for (size_t i = 0; i < sizeof(s); ++i) buf[i] = e.data[i] ^ static_cast<char>(XK + (i & 0x1F)); \
    return (const char*)buf; \
}())

void log(const char* msg);

struct ControlPacket {
    uint32_t version;
    uint32_t flags;            // bit 0 = silent-aim, bit 1 = magic-bullet
    float    target[3];
    float    camera[3];
    uint64_t sequence;
};

struct TelemetryPacket {
    uint32_t version;
    uint32_t hookState;        // 0=uninit, 1=scanning, 2=hooked, 3=failed, 4=armed
    uint64_t raycastCount;
    uint64_t redirectCount;
    uint64_t sequence;
    char     lastError[128];
};

bool ipc_start();
void ipc_stop();
bool ipc_latest(ControlPacket& out);
void ipc_report(const TelemetryPacket& packet);

bool hook_install();
void hook_uninstall();

// Telemetry setters — hook calls these as it runs.
void hook_set_state(uint32_t state);
void hook_set_error(const char* msg);
void hook_increment_raycast();
void hook_increment_redirect();

uintptr_t pattern_scan(const char* pattern, const char* mask);
uintptr_t pattern_scan_region(uintptr_t base, size_t size, const char* pattern, const char* mask);

void evasion_cleanup_peb();
void evasion_hide_thread(HANDLE thread);

// Dynamic API resolution via PEB walk + export hash. Returns 0 on failure. No static imports needed.
uintptr_t resolve_api(const wchar_t* moduleName, uint32_t fnHash);

// Luau VM entry points — scanned at runtime, zeroed if pattern missed.
struct LuauTargets {
    uintptr_t raycastImpl;     // workspace:Raycast C++ implementation entry
    uintptr_t raycastBinding;  // fallback: Luau raycast binding
    uintptr_t weaponFire;      // fallback: weapon fire RemoteEvent dispatcher
    uintptr_t moduleBase;
    uintptr_t moduleSize;
};
bool luau_scan(LuauTargets& out);

// Compile-time FNV-1a 32-bit hash for API resolution and function names.
constexpr uint32_t fnv1a(const char* s, uint32_t h = 2166136261u) {
    return (*s) ? fnv1a(s + 1, (h ^ static_cast<uint8_t>(*s)) * 16777619u) : h;
}
constexpr uint32_t fnv1a_w(const wchar_t* s, uint32_t h = 2166136261u) {
    return (*s) ? fnv1a_w(s + 1, (h ^ static_cast<uint32_t>(*s)) * 16777619u) : h;
}
}

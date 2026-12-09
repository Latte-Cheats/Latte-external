// LatteCore entry point. Called by the manual-mapper's trampoline once the DLL image is resident in
// RobloxPlayerBeta's address space, relocations applied, imports resolved. There is no CRT init — this
// function owns every piece of setup.

#include "../include/latte.h"

namespace latte {
uint32_t hook_get_state();
uint64_t hook_get_raycast_count();
uint64_t hook_get_redirect_count();
const char* hook_get_last_error();
}

namespace {

HANDLE g_worker = nullptr;
volatile LONG g_shouldStop = 0;

void copy_msg(char* dst, size_t cap, const char* src) {
    if (!dst || cap == 0) return;
    size_t i = 0;
    while (i + 1 < cap && src && src[i]) { dst[i] = src[i]; ++i; }
    dst[i] = 0;
}

DWORD WINAPI worker_main(LPVOID) {
    using namespace latte;

    evasion_hide_thread(GetCurrentThread());

    if (!ipc_start()) {
        return 1;
    }

    // Try hook install. It may fail cleanly if no raycast pattern hit — in that case we keep running and
    // reporting telemetry so Latte-side knows and can fall back to v6 silent aim.
    hook_install();

    TelemetryPacket t{};
    t.version = 1;

    ControlPacket c{};
    uint64_t lastSeq = 0;
    int reportEvery = 0;

    while (InterlockedCompareExchange(&g_shouldStop, 0, 0) == 0) {
        bool haveNew = ipc_latest(c) && c.sequence != lastSeq;
        if (haveNew) lastSeq = c.sequence;

        // Report telemetry on each new control packet AND periodically (every ~500ms) even when idle, so the
        // host sees the DLL is alive.
        if (haveNew || (++reportEvery % 10) == 0) {
            t.hookState = hook_get_state();
            t.raycastCount = hook_get_raycast_count();
            t.redirectCount = hook_get_redirect_count();
            t.sequence = lastSeq;
            copy_msg(t.lastError, sizeof(t.lastError), hook_get_last_error());
            ipc_report(t);
        }
        Sleep(50);
    }

    hook_uninstall();
    ipc_stop();
    return 0;
}

}  // namespace

// Scrub the DOS + NT headers of our own mapped image. Memory scans that walk committed regions looking
// for "MZ" / "PE\0\0" no longer see us — code past the headers runs normally since the loader has
// already done relocations and imports. One-shot; irreversible (we don't need headers again).
static void scrub_headers(HINSTANCE hinst) {
    if (!hinst) return;
    auto base = reinterpret_cast<uint8_t*>(hinst);
    auto dos = reinterpret_cast<IMAGE_DOS_HEADER*>(base);
    if (dos->e_magic != IMAGE_DOS_SIGNATURE) return;
    LONG lfanew = dos->e_lfanew;
    auto nt = reinterpret_cast<IMAGE_NT_HEADERS*>(base + lfanew);
    if (nt->Signature != IMAGE_NT_SIGNATURE) return;
    DWORD oldProt = 0;
    size_t wipeLen = static_cast<size_t>(lfanew) + sizeof(IMAGE_NT_HEADERS);
    if (!VirtualProtect(base, wipeLen, PAGE_READWRITE, &oldProt)) return;
    // Volatile pointer + non-constant store prevents MSVC from lowering this to a memset intrinsic
    // (we have no CRT linked — a memset call here would fail to link).
    auto* vp = reinterpret_cast<volatile uint8_t*>(base);
    for (size_t i = 0; i < wipeLen; ++i) vp[i] = static_cast<uint8_t>(i & 0);
    DWORD dummy = 0;
    VirtualProtect(base, wipeLen, oldProt, &dummy);
}

extern "C" BOOL WINAPI DllMain(HINSTANCE hinst, DWORD reason, LPVOID reserved) {
    (void)reserved;

    if (reason == DLL_PROCESS_ATTACH) {
        latte::evasion_cleanup_peb();
        // scrub_headers deliberately NOT called here — Roblox (or its anti-tamper layer) treats a
        // VirtualProtect on the host module's image + a byte wipe inside the headers as tampering and
        // kills the process with "Roblox encountered an unexpected error". The function stays defined
        // for an eventual delayed-scrub experiment, but the synchronous call at DLL_PROCESS_ATTACH is
        // too eager and too visible.
        (void)scrub_headers;
        g_worker = CreateThread(nullptr, 0, worker_main, nullptr, 0, nullptr);
        if (g_worker) latte::evasion_hide_thread(g_worker);
    }
    else if (reason == DLL_PROCESS_DETACH) {
        InterlockedExchange(&g_shouldStop, 1);
        if (g_worker) {
            WaitForSingleObject(g_worker, 500);
            CloseHandle(g_worker);
            g_worker = nullptr;
        }
        latte::hook_uninstall();
    }
    return TRUE;
}

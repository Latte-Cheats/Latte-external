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

extern "C" BOOL WINAPI DllMain(HINSTANCE hinst, DWORD reason, LPVOID reserved) {
    (void)hinst; (void)reserved;

    if (reason == DLL_PROCESS_ATTACH) {
        latte::evasion_cleanup_peb();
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

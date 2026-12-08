// IPC over a named pipe between Latte.exe (C# host) and LatteCore.dll (C++ injected). One pipe, half-duplex
// control (Latte → Core) + reverse telemetry (Core → Latte) multiplexed by sender.
//
// Pipe name: \\.\pipe\latte-core-v1
// Byfron caveat: named pipes are visible via NtQuerySystemInformation. Pipe name may need randomization in
// Phase 4 (hash of process creation time or similar) so Byfron scanning pipe handles doesn't flag us. Phase 1
// uses a stable name because we're not yet worried about that specific scan vector — Byfron's current layer
// doesn't scan pipe handles against known-bad lists in user mode.

#include "../include/latte.h"
#include <cstring>

namespace {

HANDLE g_pipe = INVALID_HANDLE_VALUE;
CRITICAL_SECTION g_lock;
bool g_lockInit = false;

latte::ControlPacket g_latest{};
bool g_haveLatest = false;

constexpr const char* kPipeName = "\\\\.\\pipe\\latte-core-v1";

}  // namespace

namespace latte {

bool ipc_start() {
    if (!g_lockInit) {
        InitializeCriticalSection(&g_lock);
        g_lockInit = true;
    }

    // Latte.exe creates the pipe (as server) before injecting us. We connect as a client.
    for (int attempt = 0; attempt < 20; ++attempt) {
        g_pipe = CreateFileA(
            kPipeName,
            GENERIC_READ | GENERIC_WRITE,
            0,
            nullptr,
            OPEN_EXISTING,
            FILE_ATTRIBUTE_NORMAL,
            nullptr);
        if (g_pipe != INVALID_HANDLE_VALUE) break;
        if (GetLastError() == ERROR_PIPE_BUSY) {
            WaitNamedPipeA(kPipeName, 100);
        } else {
            Sleep(50);
        }
    }
    if (g_pipe == INVALID_HANDLE_VALUE) return false;

    DWORD mode = PIPE_READMODE_MESSAGE;
    SetNamedPipeHandleState(g_pipe, &mode, nullptr, nullptr);
    return true;
}

void ipc_stop() {
    if (g_pipe != INVALID_HANDLE_VALUE) {
        CloseHandle(g_pipe);
        g_pipe = INVALID_HANDLE_VALUE;
    }
    if (g_lockInit) {
        DeleteCriticalSection(&g_lock);
        g_lockInit = false;
    }
}

bool ipc_latest(ControlPacket& out) {
    if (g_pipe == INVALID_HANDLE_VALUE) return false;

    // Non-blocking peek then read.
    DWORD avail = 0;
    if (!PeekNamedPipe(g_pipe, nullptr, 0, nullptr, &avail, nullptr)) return false;

    if (avail >= sizeof(ControlPacket)) {
        ControlPacket p{};
        DWORD got = 0;
        if (ReadFile(g_pipe, &p, sizeof(p), &got, nullptr) && got == sizeof(p) && p.version == 1) {
            EnterCriticalSection(&g_lock);
            g_latest = p;
            g_haveLatest = true;
            LeaveCriticalSection(&g_lock);
        }
    }

    if (!g_haveLatest) return false;

    EnterCriticalSection(&g_lock);
    out = g_latest;
    LeaveCriticalSection(&g_lock);
    return true;
}

void ipc_report(const TelemetryPacket& packet) {
    if (g_pipe == INVALID_HANDLE_VALUE) return;
    DWORD sent = 0;
    WriteFile(g_pipe, &packet, sizeof(packet), &sent, nullptr);
}

// Stub logger — Phase 1 just drops messages. Phase 4 will encode them into telemetry.lastError and send over
// IPC when meaningful. No stdout, no OutputDebugString (Byfron hooks that).
void log(const char* msg) {
    (void)msg;
}

}  // namespace latte

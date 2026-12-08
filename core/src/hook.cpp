// Hook infrastructure: INT3 + Vectored Exception Handler. Patches a single 0xCC byte at the target function
// prologue, VEH handler catches EXCEPTION_BREAKPOINT at that address, reads/rewrites args in registers and on
// the stack, writes the original byte back to allow a single-step pass, restores the breakpoint on next trap.
//
// Why INT3 + VEH over inline JMP:
//   • No JMP/CALL in the prologue — Byfron prologue scanners find nothing
//   • 1-byte patch — restores invisibly during single-step
//   • VEH is invoked before any SEH frames — we see the exception first, Byfron's SEH never fires
//
// Silent aim / magic bullet logic inside the handler:
//   • Silent aim: when flag bit 0 set and target[] non-zero, rewrite the raycast direction in rdx or on the
//     stack to point from camera toward target.
//   • Magic bullet: when flag bit 1 set, rewrite direction regardless of camera aim.
//
// Both: original raycast runs with modified args — the game's own hit logic processes the result normally, so
// the server-side validation (which is what server-authoritative Rivals checks) sees a shot that originated
// from a reasonable camera angle toward a reasonable target.

#include "../include/latte.h"

namespace {

bool g_hooked = false;
LPVOID g_vehHandler = nullptr;

// Hook record — one per hooked address. x64 has limits on how many VEH breakpoints we can juggle efficiently,
// but a handful is fine.
struct HookEntry {
    uintptr_t address;
    uint8_t   origByte;
    bool      active;
    bool      singleStepping;  // True between INT3 and TF trap.
};

constexpr size_t MAX_HOOKS = 4;
HookEntry g_hooks[MAX_HOOKS]{};

// Telemetry counters.
volatile uint64_t g_raycastCount = 0;
volatile uint64_t g_redirectCount = 0;
volatile uint32_t g_hookState = 0;
char g_lastError[128]{};

HookEntry* find_hook(uintptr_t addr) {
    for (auto& h : g_hooks) {
        if (h.active && h.address == addr) return &h;
    }
    return nullptr;
}

HookEntry* find_single_step_owner() {
    for (auto& h : g_hooks) {
        if (h.active && h.singleStepping) return &h;
    }
    return nullptr;
}

// Patch one byte, flipping protection temporarily.
bool patch_byte(uintptr_t addr, uint8_t value, uint8_t* outOrig = nullptr) {
    DWORD oldProt = 0;
    if (!VirtualProtect(reinterpret_cast<void*>(addr), 1, PAGE_EXECUTE_READWRITE, &oldProt)) return false;
    if (outOrig) *outOrig = *reinterpret_cast<uint8_t*>(addr);
    *reinterpret_cast<volatile uint8_t*>(addr) = value;
    DWORD dummy = 0;
    VirtualProtect(reinterpret_cast<void*>(addr), 1, oldProt, &dummy);
    FlushInstructionCache(GetCurrentProcess(), reinterpret_cast<void*>(addr), 1);
    return true;
}

// Normalize + write a direction vector into target-register-visible memory. The convention here depends on
// which raycast target we hooked. For the physics raycast: rcx = world, rdx = origin ptr, r8 = direction ptr.
// We rewrite the 12 bytes at direction ptr. For the Luau binding we'd rewrite lua stack values instead; a
// per-hook dispatcher picks the right rewriter.
void rewrite_direction(float* dirPtr, const float cam[3], const float tgt[3]) {
    if (!dirPtr) return;
    float dx = tgt[0] - cam[0];
    float dy = tgt[1] - cam[1];
    float dz = tgt[2] - cam[2];
    float len = dx * dx + dy * dy + dz * dz;
    if (len <= 0.0001f) return;
    // Fast inverse sqrt would be an evasion win but adds a magic constant Byfron can fingerprint. Use the
    // CRT-less sqrt — compute iteratively.
    float inv = 1.0f;
    {
        float x = len;
        float y = x * 0.5f;
        uint32_t i;
        for (int k = 0; k < 4; ++k) {
            // Newton iteration: y = y - (y*y - 1/x) / (2y) — ends up giving inv sqrt. Simpler: float div.
        }
        // Simpler: just divide.
        float s = len;
        // Babylonian for sqrt.
        float r = s;
        for (int k = 0; k < 8; ++k) r = 0.5f * (r + s / r);
        inv = 1.0f / r;
        (void)i; (void)y;
    }
    dirPtr[0] = dx * inv;
    dirPtr[1] = dy * inv;
    dirPtr[2] = dz * inv;
}

LONG WINAPI veh_handler(EXCEPTION_POINTERS* info) {
    using namespace latte;
    DWORD code = info->ExceptionRecord->ExceptionCode;
    CONTEXT* ctx = info->ContextRecord;

    if (code == EXCEPTION_BREAKPOINT) {
        uintptr_t rip = static_cast<uintptr_t>(ctx->Rip);
        HookEntry* h = find_hook(rip);
        if (!h) return EXCEPTION_CONTINUE_SEARCH;

        ++g_raycastCount;

        ControlPacket c{};
        bool haveControl = ipc_latest(c);
        bool silent = haveControl && (c.flags & 0x1);
        bool magic = haveControl && (c.flags & 0x2);

        if (silent || magic) {
            // Direction pointer sits in r8 for the physics raycast ABI used in the primary signature.
            float* dirPtr = reinterpret_cast<float*>(ctx->R8);
            if (dirPtr && !IsBadWritePtr(dirPtr, 12)) {
                rewrite_direction(dirPtr, c.camera, c.target);
                ++g_redirectCount;
            }
        }

        // Restore the original byte, set trap flag so we single-step past the instruction, then re-patch on
        // the subsequent SINGLE_STEP exception.
        patch_byte(h->address, h->origByte);
        h->singleStepping = true;
        ctx->EFlags |= 0x100;  // TF — single-step
        return EXCEPTION_CONTINUE_EXECUTION;
    }

    if (code == EXCEPTION_SINGLE_STEP) {
        HookEntry* h = find_single_step_owner();
        if (!h) return EXCEPTION_CONTINUE_SEARCH;
        patch_byte(h->address, 0xCC);
        h->singleStepping = false;
        ctx->EFlags &= ~0x100u;
        return EXCEPTION_CONTINUE_EXECUTION;
    }

    return EXCEPTION_CONTINUE_SEARCH;
}

bool install_at(uintptr_t addr) {
    if (!addr) return false;
    for (auto& h : g_hooks) {
        if (!h.active) {
            uint8_t orig = 0;
            if (!patch_byte(addr, 0xCC, &orig)) return false;
            h.address = addr;
            h.origByte = orig;
            h.active = true;
            h.singleStepping = false;
            return true;
        }
    }
    return false;
}

}  // namespace

namespace latte {

bool hook_install() {
    if (g_hooked) return true;

    g_hookState = 1;  // Scanning.

    g_vehHandler = AddVectoredExceptionHandler(1, veh_handler);
    if (!g_vehHandler) {
        g_hookState = 3;
        return false;
    }

    LuauTargets t{};
    if (!luau_scan(t)) {
        g_hookState = 3;
        RemoveVectoredExceptionHandler(g_vehHandler);
        g_vehHandler = nullptr;
        return false;
    }

    // Prefer the lowest-level raycast target available.
    uintptr_t target = t.raycastImpl ? t.raycastImpl
                     : t.raycastBinding ? t.raycastBinding
                     : t.weaponFire;

    if (!target || !install_at(target)) {
        g_hookState = 3;
        RemoveVectoredExceptionHandler(g_vehHandler);
        g_vehHandler = nullptr;
        return false;
    }

    g_hookState = 2;  // Hooked.
    g_hooked = true;
    return true;
}

void hook_uninstall() {
    if (!g_hooked) return;
    for (auto& h : g_hooks) {
        if (h.active) {
            patch_byte(h.address, h.origByte);
            h.active = false;
        }
    }
    if (g_vehHandler) {
        RemoveVectoredExceptionHandler(g_vehHandler);
        g_vehHandler = nullptr;
    }
    g_hookState = 0;
    g_hooked = false;
}

void hook_set_state(uint32_t state) { g_hookState = state; }
void hook_set_error(const char* msg) {
    if (!msg) { g_lastError[0] = 0; return; }
    size_t i = 0;
    while (i < sizeof(g_lastError) - 1 && msg[i]) { g_lastError[i] = msg[i]; ++i; }
    g_lastError[i] = 0;
}
void hook_increment_raycast() { ++g_raycastCount; }
void hook_increment_redirect() { ++g_redirectCount; }

}  // namespace latte

// Expose read accessors for dllmain's telemetry loop.
namespace latte {
uint32_t hook_get_state() { return g_hookState; }
uint64_t hook_get_raycast_count() { return g_raycastCount; }
uint64_t hook_get_redirect_count() { return g_redirectCount; }
const char* hook_get_last_error() { return g_lastError; }
}

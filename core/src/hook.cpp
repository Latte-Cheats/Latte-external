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
// which raycast target we hooked. For the physics raycast ABI: rcx = world, rdx = origin ptr, r8 = direction
// ptr. For the Luau binding we rewrite Luau stack floats instead; the per-hook style flag picks the path.
// CRT-less sqrt via Babylonian — no fingerprint-worthy fast-inv-sqrt magic number for Byfron to match.
void rewrite_direction(float* dirPtr, const float cam[3], const float tgt[3]) {
    if (!dirPtr) return;
    float dx = tgt[0] - cam[0];
    float dy = tgt[1] - cam[1];
    float dz = tgt[2] - cam[2];
    float len2 = dx * dx + dy * dy + dz * dz;
    if (len2 <= 0.0001f) return;
    float r = len2;
    for (int k = 0; k < 8; ++k) r = 0.5f * (r + len2 / r);
    if (r <= 0.0f) return;
    float inv = 1.0f / r;
    dirPtr[0] = dx * inv;
    dirPtr[1] = dy * inv;
    dirPtr[2] = dz * inv;
}

// Guarded probe: is `addr` safely readable+writable for `size` bytes? Avoid IsBadWritePtr (deprecated and
// unreliable). VirtualQuery each page of the range and refuse guard / no-access / executable-only pages.
bool safe_range_rw(const void* addr, size_t size) {
    if (!addr || size == 0) return false;
    uintptr_t a = reinterpret_cast<uintptr_t>(addr);
    uintptr_t end = a + size;
    while (a < end) {
        MEMORY_BASIC_INFORMATION mbi{};
        if (!VirtualQuery(reinterpret_cast<void*>(a), &mbi, sizeof(mbi))) return false;
        if (mbi.State != MEM_COMMIT) return false;
        DWORD p = mbi.Protect;
        if (p & PAGE_GUARD) return false;
        if (p & PAGE_NOACCESS) return false;
        bool writable = (p & (PAGE_READWRITE | PAGE_WRITECOPY | PAGE_EXECUTE_READWRITE | PAGE_EXECUTE_WRITECOPY)) != 0;
        if (!writable) return false;
        uintptr_t regionEnd = reinterpret_cast<uintptr_t>(mbi.BaseAddress) + mbi.RegionSize;
        a = regionEnd;
    }
    return true;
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
            // Magic bullet uses the same rewrite — the server-side hit check accepts whatever direction the
            // client sends through the raycast; magic just bypasses the camera-aim gate on the host side.
            float* dirPtr = reinterpret_cast<float*>(ctx->R8);
            if (safe_range_rw(dirPtr, 12)) {
                // Sanity-check the camera + target we got over IPC. All-zero means we have no fix yet; skip.
                float camLen = c.camera[0]*c.camera[0] + c.camera[1]*c.camera[1] + c.camera[2]*c.camera[2];
                float tgtLen = c.target[0]*c.target[0] + c.target[1]*c.target[1] + c.target[2]*c.target[2];
                if (camLen > 0.0001f && tgtLen > 0.0001f) {
                    rewrite_direction(dirPtr, c.camera, c.target);
                    ++g_redirectCount;
                }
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

// Verify the address sits in an executable, non-writable section of the main module. Byfron sometimes
// scatters RWX stubs around; patching one of those is a fingerprint. We only patch bytes inside .text.
bool is_text_section_addr(uintptr_t addr) {
    MEMORY_BASIC_INFORMATION mbi{};
    if (!VirtualQuery(reinterpret_cast<void*>(addr), &mbi, sizeof(mbi))) return false;
    if (mbi.State != MEM_COMMIT) return false;
    if (mbi.Type != MEM_IMAGE) return false;  // Not a mapped image section.
    DWORD p = mbi.Protect;
    bool exec = (p & (PAGE_EXECUTE | PAGE_EXECUTE_READ | PAGE_EXECUTE_READWRITE | PAGE_EXECUTE_WRITECOPY)) != 0;
    bool writable = (p & (PAGE_READWRITE | PAGE_WRITECOPY | PAGE_EXECUTE_READWRITE | PAGE_EXECUTE_WRITECOPY)) != 0;
    return exec && !writable;
}

bool install_at(uintptr_t addr) {
    if (!addr) return false;
    if (!is_text_section_addr(addr)) return false;
    // Reject obvious junk bytes: INT3 (already hooked by somebody), NOP sled, zeros.
    uint8_t first = *reinterpret_cast<uint8_t*>(addr);
    if (first == 0xCC || first == 0x00 || first == 0x90) return false;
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

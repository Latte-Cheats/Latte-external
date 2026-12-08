// Byfron evasion: PEB cleanup and thread hiding. Phase 1 scope is the two techniques that matter most for a
// freshly manual-mapped DLL: (1) remove our image from the PEB's loaded-module lists so module enumeration
// doesn't see us, (2) set every thread we create to HideFromDebugger so Byfron's thread walker skips us.
//
// Phase 4 (later) adds: VAD list hiding (requires driver — out of scope for pure user-mode), signature scan
// evasion (randomize our code layout per build), string encryption (compile-time hash all strings in telemetry
// so Byfron's string scan doesn't find "latte-core" literals in memory).

#include "../include/latte.h"
#include <winternl.h>

// Internal NT structures not in winternl.h — minimum needed for PEB walking.
typedef struct _LDR_DATA_TABLE_ENTRY_INTERNAL {
    LIST_ENTRY InLoadOrderLinks;
    LIST_ENTRY InMemoryOrderLinks;
    LIST_ENTRY InInitializationOrderLinks;
    PVOID DllBase;
    PVOID EntryPoint;
    ULONG SizeOfImage;
    UNICODE_STRING FullDllName;
    UNICODE_STRING BaseDllName;
} LDR_DATA_TABLE_ENTRY_INTERNAL;

// NtSetInformationThread — ThreadHideFromDebugger = 0x11. Sets the KTHREAD HideFromDebugger flag.
// Byfron's thread enumerator uses NtQuerySystemInformation which respects this flag: threads with it set
// aren't reported. This is user-mode and reversible, but it's a cheap first layer.
typedef LONG(NTAPI* fn_NtSetInformationThread)(HANDLE, ULONG, PVOID, ULONG);

namespace latte {

void evasion_cleanup_peb() {
    // Walk the PEB's three module lists (InLoadOrder, InMemoryOrder, InInitializationOrder) and unlink our
    // entry from each. After this, any module enumeration using these lists (including Byfron's) won't see us.
    //
    // CAVEAT: this does NOT hide us from VAD scans (kernel-mode memory region enumeration). A kernel driver
    // could still spot the allocated memory region containing our code. Byfron's current user-mode layer uses
    // module enumeration primarily, so PEB unlink defeats that. If Byfron adds VAD-based scanning in a future
    // update, this layer breaks and we need a different approach (code cave hiding, module hollowing into an
    // existing Roblox DLL).

    // Find our own module base. Since manual-mapper gave us a raw address that was never registered, we may
    // not actually BE in the PEB — in which case this is a no-op. But if the mapper chose to register us (as
    // a decoy) we unlink here.
    //
    // Phase 1 implementation: for now, be defensive. Walk the lists, don't find ourselves (manual-map doesn't
    // register), return. This becomes relevant if we ever choose to register a decoy entry.

    PEB* peb = reinterpret_cast<PEB*>(__readgsqword(0x60));
    if (!peb || !peb->Ldr) return;

    HMODULE self = nullptr;
    GetModuleHandleExA(
        GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
        reinterpret_cast<LPCSTR>(&evasion_cleanup_peb),
        &self);

    if (!self) return;  // Not in PEB — nothing to unlink. Expected for manual-map.

    LIST_ENTRY* head = &peb->Ldr->InMemoryOrderModuleList;
    for (LIST_ENTRY* cur = head->Flink; cur != head; cur = cur->Flink) {
        auto entry = CONTAINING_RECORD(cur, LDR_DATA_TABLE_ENTRY_INTERNAL, InMemoryOrderLinks);
        if (entry->DllBase == self) {
            // Unlink from all three lists.
            entry->InLoadOrderLinks.Blink->Flink = entry->InLoadOrderLinks.Flink;
            entry->InLoadOrderLinks.Flink->Blink = entry->InLoadOrderLinks.Blink;
            entry->InMemoryOrderLinks.Blink->Flink = entry->InMemoryOrderLinks.Flink;
            entry->InMemoryOrderLinks.Flink->Blink = entry->InMemoryOrderLinks.Blink;
            entry->InInitializationOrderLinks.Blink->Flink = entry->InInitializationOrderLinks.Flink;
            entry->InInitializationOrderLinks.Flink->Blink = entry->InInitializationOrderLinks.Blink;
            // Zero the name so string scans can't find it either.
            // Hand-rolled zero to avoid pulling in memset (which /NOENTRY-style builds don't link).
            if (entry->BaseDllName.Buffer) {
                auto* p = reinterpret_cast<volatile uint8_t*>(entry->BaseDllName.Buffer);
                for (USHORT i = 0; i < entry->BaseDllName.Length; ++i) p[i] = 0;
            }
            if (entry->FullDllName.Buffer) {
                auto* p = reinterpret_cast<volatile uint8_t*>(entry->FullDllName.Buffer);
                for (USHORT i = 0; i < entry->FullDllName.Length; ++i) p[i] = 0;
            }
            break;
        }
    }
}

void evasion_hide_thread(HANDLE thread) {
    // Resolve NtSetInformationThread dynamically — we don't link ntdll statically for this so our imports
    // table doesn't show the call. GetProcAddress leaves a trace in the stack but is cheap.
    static auto fn = reinterpret_cast<fn_NtSetInformationThread>(
        GetProcAddress(GetModuleHandleA("ntdll.dll"), "NtSetInformationThread"));
    if (!fn || !thread) return;

    // ThreadHideFromDebugger = 0x11. No buffer, zero length — it's a flag set.
    fn(thread, 0x11, nullptr, 0);
}

}  // namespace latte

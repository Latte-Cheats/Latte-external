// Pattern scanner over the Roblox main module. Supports arbitrary region scans too (for scanning other
// loaded modules, injected regions, or specific .text segments).

#include "../include/latte.h"

namespace {

bool get_main_module(uintptr_t& base, size_t& size) {
    HMODULE h = GetModuleHandleA(nullptr);
    if (!h) return false;
    base = reinterpret_cast<uintptr_t>(h);
    auto dos = reinterpret_cast<IMAGE_DOS_HEADER*>(base);
    if (dos->e_magic != IMAGE_DOS_SIGNATURE) return false;
    auto nt = reinterpret_cast<IMAGE_NT_HEADERS*>(base + dos->e_lfanew);
    if (nt->Signature != IMAGE_NT_SIGNATURE) return false;
    size = nt->OptionalHeader.SizeOfImage;
    return true;
}

bool byte_match(const uint8_t* mem, const uint8_t* pattern, const char* mask) {
    for (; *mask; ++mem, ++pattern, ++mask) {
        if (*mask == 'x' && *mem != *pattern) return false;
    }
    return true;
}

// Safe read: skip memory regions that would fault. Uses VirtualQuery to walk committed pages.
bool page_readable(uintptr_t addr) {
    MEMORY_BASIC_INFORMATION mbi{};
    if (!VirtualQuery(reinterpret_cast<void*>(addr), &mbi, sizeof(mbi))) return false;
    if (mbi.State != MEM_COMMIT) return false;
    DWORD mask = PAGE_READONLY | PAGE_READWRITE | PAGE_WRITECOPY |
                 PAGE_EXECUTE_READ | PAGE_EXECUTE_READWRITE | PAGE_EXECUTE_WRITECOPY;
    if (!(mbi.Protect & mask)) return false;
    if (mbi.Protect & PAGE_GUARD) return false;
    return true;
}

}  // namespace

namespace latte {

uintptr_t pattern_scan_region(uintptr_t base, size_t size, const char* pattern, const char* mask) {
    size_t maskLen = 0;
    while (mask[maskLen]) ++maskLen;
    if (maskLen == 0 || size < maskLen) return 0;

    auto* pat = reinterpret_cast<const uint8_t*>(pattern);
    uintptr_t end = base + size - maskLen;

    // Walk page by page to skip NOACCESS regions cheaply.
    MEMORY_BASIC_INFORMATION mbi{};
    uintptr_t addr = base;
    while (addr < end) {
        if (!VirtualQuery(reinterpret_cast<void*>(addr), &mbi, sizeof(mbi))) {
            addr += 0x1000;
            continue;
        }
        uintptr_t regionEnd = reinterpret_cast<uintptr_t>(mbi.BaseAddress) + mbi.RegionSize;
        if (regionEnd > end + maskLen) regionEnd = end + maskLen;

        bool readable = (mbi.State == MEM_COMMIT) && !(mbi.Protect & PAGE_GUARD) &&
                        (mbi.Protect & (PAGE_READONLY | PAGE_READWRITE | PAGE_WRITECOPY |
                                        PAGE_EXECUTE_READ | PAGE_EXECUTE_READWRITE | PAGE_EXECUTE_WRITECOPY));
        if (!readable) {
            addr = regionEnd;
            continue;
        }

        uintptr_t scanTo = regionEnd >= maskLen ? regionEnd - maskLen : addr;
        for (uintptr_t i = addr; i < scanTo && i < end; ++i) {
            if (byte_match(reinterpret_cast<const uint8_t*>(i), pat, mask)) return i;
        }
        addr = regionEnd;
    }
    return 0;
}

uintptr_t pattern_scan(const char* pattern, const char* mask) {
    uintptr_t base = 0;
    size_t size = 0;
    if (!get_main_module(base, size)) return 0;
    return pattern_scan_region(base, size, pattern, mask);
}

}  // namespace latte

// Luau VM access — scans the current Roblox binary for the raycast entry points.
// Patterns come from one of two sources, in priority order:
//   1. Shared-memory section `Local\latte-core-patterns-v1` populated by Latte.exe's PatternTuner. These are
//      runtime-extracted from the current Roblox binary via string-xref chasing.
//   2. Hardcoded seed signatures below, used only when the section is absent or empty.

#include "../include/latte.h"

namespace {

constexpr uint32_t PATTERN_MAGIC = 0x3154504C;  // 'LPT1'
constexpr uint32_t PATTERN_VERSION = 1;
constexpr int MAX_PATTERNS = 64;
constexpr int MAX_PATTERN_BYTES = 48;
constexpr int TAG_LEN = 32;
constexpr size_t RECORD_SIZE = 4 + 4 + 4 + 4 + MAX_PATTERN_BYTES + MAX_PATTERN_BYTES + TAG_LEN;  // 144
constexpr size_t HEADER_SIZE = 16;
constexpr size_t TOTAL_SIZE = HEADER_SIZE + MAX_PATTERNS * RECORD_SIZE;

enum class PatternClass : uint32_t {
    RaycastImpl = 0,
    RaycastBinding = 1,
    WeaponFire = 2,
};

struct PatternRecord {
    uint32_t classId;
    uint32_t byteCount;
    int32_t  score;
    uint32_t reserved;
    uint8_t  bytes[MAX_PATTERN_BYTES];
    uint8_t  mask[MAX_PATTERN_BYTES];
    char     tag[TAG_LEN];
};

bool get_main_module_bounds(uintptr_t& base, size_t& size) {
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

bool is_executable_at(uintptr_t addr) {
    MEMORY_BASIC_INFORMATION mbi{};
    if (!VirtualQuery(reinterpret_cast<void*>(addr), &mbi, sizeof(mbi))) return false;
    return (mbi.Protect & (PAGE_EXECUTE | PAGE_EXECUTE_READ | PAGE_EXECUTE_READWRITE | PAGE_EXECUTE_WRITECOPY)) != 0;
}

// Match using explicit byte+mask pair rather than the C-string pattern form.
bool byte_match_masked(const uint8_t* mem, const uint8_t* bytes, const uint8_t* mask, size_t len) {
    for (size_t i = 0; i < len; ++i) {
        if (mask[i] == 'x' && mem[i] != bytes[i]) return false;
    }
    return true;
}

uintptr_t scan_with_mask(uintptr_t base, size_t size, const uint8_t* bytes, const uint8_t* mask, size_t len) {
    if (len == 0 || size < len) return 0;
    MEMORY_BASIC_INFORMATION mbi{};
    uintptr_t addr = base;
    uintptr_t end = base + size - len;
    while (addr < end) {
        if (!VirtualQuery(reinterpret_cast<void*>(addr), &mbi, sizeof(mbi))) { addr += 0x1000; continue; }
        uintptr_t regionEnd = reinterpret_cast<uintptr_t>(mbi.BaseAddress) + mbi.RegionSize;
        if (regionEnd > end + len) regionEnd = end + len;
        bool readable = (mbi.State == MEM_COMMIT) && !(mbi.Protect & PAGE_GUARD) &&
                        (mbi.Protect & (PAGE_READONLY | PAGE_READWRITE | PAGE_WRITECOPY |
                                        PAGE_EXECUTE_READ | PAGE_EXECUTE_READWRITE | PAGE_EXECUTE_WRITECOPY));
        if (!readable) { addr = regionEnd; continue; }
        uintptr_t scanTo = regionEnd >= len ? regionEnd - len : addr;
        for (uintptr_t i = addr; i < scanTo && i < end; ++i) {
            if (byte_match_masked(reinterpret_cast<const uint8_t*>(i), bytes, mask, len)) return i;
        }
        addr = regionEnd;
    }
    return 0;
}

// Returns true if the shared memory section was found + valid. Fills out the records array (callers must
// provide 64 slots) and count.
bool read_shared_patterns(PatternRecord* out, uint32_t& count) {
    count = 0;
    // Open the section. Using A-string variant since name is ASCII.
    HANDLE section = OpenFileMappingA(FILE_MAP_READ, FALSE, "Local\\latte-core-patterns-v1");
    if (!section) return false;

    void* view = MapViewOfFile(section, FILE_MAP_READ, 0, 0, TOTAL_SIZE);
    if (!view) { CloseHandle(section); return false; }

    auto* raw = reinterpret_cast<uint8_t*>(view);
    uint32_t magic = *reinterpret_cast<uint32_t*>(raw + 0);
    uint32_t version = *reinterpret_cast<uint32_t*>(raw + 4);
    uint32_t patternCount = *reinterpret_cast<uint32_t*>(raw + 8);

    if (magic != PATTERN_MAGIC || version != PATTERN_VERSION || patternCount > MAX_PATTERNS) {
        UnmapViewOfFile(view);
        CloseHandle(section);
        return false;
    }

    for (uint32_t i = 0; i < patternCount; ++i) {
        auto* src = reinterpret_cast<uint8_t*>(raw + HEADER_SIZE + i * RECORD_SIZE);
        auto* dst = reinterpret_cast<uint8_t*>(&out[i]);
        for (size_t k = 0; k < sizeof(PatternRecord); ++k) dst[k] = src[k];
    }
    count = patternCount;

    UnmapViewOfFile(view);
    CloseHandle(section);
    return true;
}

// Seed fallback signatures when shared memory is empty.
struct Seed {
    PatternClass cls;
    const char* bytes;
    const char* mask;
    int score;
};

const Seed g_seeds[] = {
    { PatternClass::RaycastImpl,
      "\x40\x55\x53\x56\x57\x41\x54\x41\x55\x41\x56\x41\x57\x48\x81\xEC",
      "xxxxxxxxxxxxxxxx", 50 },
    { PatternClass::RaycastImpl,
      "\x48\x89\x5C\x24\x00\x48\x89\x6C\x24\x00\x48\x89\x74\x24\x00\x57\x48\x81\xEC",
      "xxxx?xxxx?xxxx?xxxx", 45 },
    { PatternClass::RaycastBinding,
      "\x48\x89\x5C\x24\x00\x57\x48\x83\xEC\x30\x48\x8B\xD9",
      "xxxx?xxxxxxxxx", 40 },
};

// Scan a class (impl, binding, weapon-fire) — shared-memory first, seed fallback second. Returns best hit
// or 0. "Best" means highest-score match that also passes executable-section sanity check.
uintptr_t scan_class(uintptr_t base, size_t size, PatternClass want,
                     const PatternRecord* shared, uint32_t sharedCount) {
    uintptr_t bestHit = 0;
    int bestScore = -1;

    for (uint32_t i = 0; i < sharedCount; ++i) {
        if (static_cast<PatternClass>(shared[i].classId) != want) continue;
        uintptr_t hit = scan_with_mask(base, size, shared[i].bytes, shared[i].mask, shared[i].byteCount);
        if (hit && is_executable_at(hit) && shared[i].score > bestScore) {
            bestHit = hit;
            bestScore = shared[i].score;
        }
    }

    if (bestHit) return bestHit;

    for (const auto& s : g_seeds) {
        if (s.cls != want) continue;
        size_t len = 0;
        while (s.mask[len]) ++len;
        uintptr_t hit = scan_with_mask(base, size,
            reinterpret_cast<const uint8_t*>(s.bytes),
            reinterpret_cast<const uint8_t*>(s.mask),
            len);
        if (hit && is_executable_at(hit) && s.score > bestScore) {
            bestHit = hit;
            bestScore = s.score;
        }
    }

    return bestHit;
}

// String-xref anchored scan: find a null-terminated ASCII literal in a readable region of the main module,
// then search executable regions for `lea rax, [rip+disp32]` (opcode 48 8D 05 XX XX XX XX) or
// `lea rcx, [rip+disp32]` (48 8D 0D ...) whose displacement resolves to the string address. From each xref
// walk backwards up to 256 bytes for a function prologue — the first `48 89 5C 24 ??` (mov [rsp+?], rbx),
// `40 55` (push rbp), or `48 83 EC` (sub rsp, imm8) is our candidate. This is Luau-binding-flavored since
// the binding registers call a resolve by string name near the function entry.
//
// Returns 0 on no hit. Does not touch the shared pattern pool — strictly a fallback / augmentation path.
uintptr_t find_string_in_module(uintptr_t base, size_t size, const char* literal) {
    if (!literal) return 0;
    size_t litLen = 0;
    while (literal[litLen]) ++litLen;
    if (litLen == 0 || litLen > 64) return 0;
    MEMORY_BASIC_INFORMATION mbi{};
    uintptr_t addr = base;
    uintptr_t end = base + size;
    while (addr < end) {
        if (!VirtualQuery(reinterpret_cast<void*>(addr), &mbi, sizeof(mbi))) { addr += 0x1000; continue; }
        uintptr_t regionEnd = reinterpret_cast<uintptr_t>(mbi.BaseAddress) + mbi.RegionSize;
        if (regionEnd > end) regionEnd = end;
        // Only search readable, non-executable regions — strings live in .rdata.
        bool readable = (mbi.State == MEM_COMMIT) && !(mbi.Protect & PAGE_GUARD) &&
                        (mbi.Protect & (PAGE_READONLY | PAGE_READWRITE | PAGE_WRITECOPY));
        if (!readable || mbi.Type != MEM_IMAGE) { addr = regionEnd; continue; }
        uintptr_t scanEnd = regionEnd >= litLen + 1 ? regionEnd - (litLen + 1) : addr;
        for (uintptr_t i = addr; i < scanEnd; ++i) {
            auto* p = reinterpret_cast<const char*>(i);
            if (p[0] != literal[0]) continue;
            bool match = true;
            for (size_t k = 1; k < litLen; ++k) { if (p[k] != literal[k]) { match = false; break; } }
            if (match && p[litLen] == 0) return i;
        }
        addr = regionEnd;
    }
    return 0;
}

uintptr_t walk_prologue_back(uintptr_t xref, uintptr_t base, uintptr_t end) {
    // Scan backwards up to 256 bytes for a plausible function head.
    uintptr_t lo = xref > 256 ? xref - 256 : base;
    if (lo < base) lo = base;
    for (uintptr_t a = xref; a > lo; --a) {
        if (a + 4 >= end) continue;
        auto* b = reinterpret_cast<const uint8_t*>(a);
        // 48 89 5C 24 ??  mov [rsp+?], rbx — classic MSVC prologue
        if (b[0] == 0x48 && b[1] == 0x89 && b[2] == 0x5C && b[3] == 0x24) return a;
        // 40 55  push rbp
        if (b[0] == 0x40 && b[1] == 0x55) return a;
        // 48 83 EC XX  sub rsp, imm8 (also commonly the first real instruction)
        if (b[0] == 0x48 && b[1] == 0x83 && b[2] == 0xEC) return a;
    }
    return 0;
}

uintptr_t scan_xref_anchored(uintptr_t base, size_t size, const char* anchorString) {
    uintptr_t strAddr = find_string_in_module(base, size, anchorString);
    if (!strAddr) return 0;
    uintptr_t end = base + size;
    MEMORY_BASIC_INFORMATION mbi{};
    uintptr_t addr = base;
    while (addr < end) {
        if (!VirtualQuery(reinterpret_cast<void*>(addr), &mbi, sizeof(mbi))) { addr += 0x1000; continue; }
        uintptr_t regionEnd = reinterpret_cast<uintptr_t>(mbi.BaseAddress) + mbi.RegionSize;
        if (regionEnd > end) regionEnd = end;
        bool exec = (mbi.State == MEM_COMMIT) && !(mbi.Protect & PAGE_GUARD) &&
                    (mbi.Protect & (PAGE_EXECUTE_READ | PAGE_EXECUTE_READWRITE | PAGE_EXECUTE_WRITECOPY));
        if (!exec || mbi.Type != MEM_IMAGE) { addr = regionEnd; continue; }
        uintptr_t scanEnd = regionEnd >= 7 ? regionEnd - 7 : addr;
        for (uintptr_t i = addr; i < scanEnd; ++i) {
            auto* b = reinterpret_cast<const uint8_t*>(i);
            // 48 8D 05 XX XX XX XX  lea rax, [rip+disp32]
            // 48 8D 0D XX XX XX XX  lea rcx, [rip+disp32]
            // 48 8D 15 XX XX XX XX  lea rdx, [rip+disp32]
            if (b[0] == 0x48 && b[1] == 0x8D && (b[2] == 0x05 || b[2] == 0x0D || b[2] == 0x15)) {
                int32_t disp = *reinterpret_cast<const int32_t*>(b + 3);
                uintptr_t target = i + 7 + static_cast<intptr_t>(disp);
                if (target == strAddr) {
                    uintptr_t prologue = walk_prologue_back(i, base, end);
                    if (prologue) return prologue;
                }
            }
        }
        addr = regionEnd;
    }
    return 0;
}

}  // namespace

namespace latte {

bool luau_scan(LuauTargets& out) {
    uintptr_t base = 0;
    size_t size = 0;
    if (!get_main_module_bounds(base, size)) return false;

    out.moduleBase = base;
    out.moduleSize = size;

    PatternRecord shared[MAX_PATTERNS];
    // Hand-zero to avoid CRT memset dependency.
    {
        auto* p = reinterpret_cast<volatile uint8_t*>(shared);
        for (size_t i = 0; i < sizeof(shared); ++i) p[i] = 0;
    }
    uint32_t sharedCount = 0;
    read_shared_patterns(shared, sharedCount);

    out.raycastImpl    = scan_class(base, size, PatternClass::RaycastImpl,    shared, sharedCount);
    out.raycastBinding = scan_class(base, size, PatternClass::RaycastBinding, shared, sharedCount);
    out.weaponFire     = scan_class(base, size, PatternClass::WeaponFire,     shared, sharedCount);

    // Augment with string-xref anchored hits. If a byte-pattern scan missed, chase a Luau binding string the
    // registration code almost certainly references by name. This survives most minor Roblox updates because
    // it anchors on the literal, not on opcode bytes that drift with compiler versions.
    if (!out.raycastBinding) out.raycastBinding = scan_xref_anchored(base, size, "Raycast");
    if (!out.raycastImpl)    out.raycastImpl    = scan_xref_anchored(base, size, "WorldRoot");
    if (!out.weaponFire)     out.weaponFire     = scan_xref_anchored(base, size, "FireServer");

    return out.raycastImpl != 0 || out.raycastBinding != 0 || out.weaponFire != 0;
}

}  // namespace latte

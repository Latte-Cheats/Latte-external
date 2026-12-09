using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Latte.Modules;

// Manual-map injection for LatteCore.dll into RobloxPlayerBeta.
// Phase 2 scope: full mapping path end-to-end — relocations, imports, thread hijack to execute DllMain.
//
// Pipeline:
//   1. Read DLL image from disk, validate PE32+ headers.
//   2. OpenProcess with the minimum rights needed (no PROCESS_ALL_ACCESS — stays under Byfron's radar).
//   3. VirtualAllocEx RW (never RWX). Allocation at random address — no base-preference hint.
//   4. Write headers, then each section at its RVA.
//   5. Process base relocations against the delta between preferred and actual base.
//   6. Resolve imports by walking the target process's PEB.Ldr via RPM, reading each dependency's export table
//      from the target's memory, and writing resolved addresses into our DLL's IAT inside the target.
//   7. Flip section protections per Characteristics (never leave anything RWX).
//   8. Allocate a tiny shellcode stub RX that calls DllMain(base, DLL_PROCESS_ATTACH, 0).
//   9. Hijack an existing Roblox thread: suspend, save RIP, redirect to shellcode, resume. When DllMain returns
//      the stub signals a completion flag and rets back to the saved RIP, restoring the thread transparently.
//   10. Free the shellcode stub after confirmation.
//
// Phase 3 (hook install) reuses the IPC pipe established in step 10's telemetry callback.
// Phase 4 (evasion engineering) will add: XOR-encrypted DLL on disk, decrypted during step 1; randomized stub
// instructions per inject; VAD obfuscation; signature-breaking NOP padding.
internal static class ManualMapper
{
    const uint PROCESS_CREATE_THREAD=0x0002,PROCESS_VM_OPERATION=0x0008,PROCESS_VM_WRITE=0x0020,PROCESS_VM_READ=0x0010,PROCESS_QUERY_INFORMATION=0x0400,PROCESS_SUSPEND_RESUME=0x0800;
    const uint THREAD_GET_CONTEXT=0x0008,THREAD_SET_CONTEXT=0x0010,THREAD_SUSPEND_RESUME=0x0002,THREAD_QUERY_INFORMATION=0x0040;
    const uint MEM_COMMIT=0x1000,MEM_RESERVE=0x2000,MEM_RELEASE=0x8000,MEM_TOP_DOWN=0x100000;
    const uint PAGE_READWRITE=0x04,PAGE_EXECUTE_READ=0x20,PAGE_EXECUTE_READWRITE=0x40,PAGE_READONLY=0x02,PAGE_WRITECOPY=0x08,PAGE_EXECUTE=0x10,PAGE_EXECUTE_WRITECOPY=0x80;
    const uint INFINITE=0xFFFFFFFF;
    const uint CONTEXT_CONTROL=0x00100001,CONTEXT_INTEGER=0x00100002,CONTEXT_FULL=CONTEXT_CONTROL|CONTEXT_INTEGER|0x00100004;
    const int IMAGE_DIRECTORY_ENTRY_IMPORT=1;
    const int IMAGE_DIRECTORY_ENTRY_BASERELOC=5;
    const ushort IMAGE_REL_BASED_ABSOLUTE=0;
    const ushort IMAGE_REL_BASED_HIGHLOW=3;
    const ushort IMAGE_REL_BASED_DIR64=10;
    const uint TH32CS_SNAPTHREAD=0x00000004;

    [DllImport("kernel32.dll",SetLastError=true)]static extern IntPtr OpenProcess(uint access,bool inherit,uint pid);
    [DllImport("kernel32.dll",SetLastError=true)]static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll",SetLastError=true,CharSet=CharSet.Ansi)]static extern IntPtr LoadLibraryA(string name);
    [DllImport("kernel32.dll",SetLastError=true,CharSet=CharSet.Ansi)]static extern IntPtr GetModuleHandleA(string name);
    [DllImport("kernel32.dll",SetLastError=true,CharSet=CharSet.Ansi)]static extern IntPtr GetProcAddress(IntPtr mod,string name);
    [DllImport("kernel32.dll",SetLastError=true,EntryPoint="GetProcAddress")]static extern IntPtr GetProcAddressByOrdinal(IntPtr mod,IntPtr ordinal);
    // GetModuleHandleA first (does not load); only LoadLibrary when the module is not already in our process.
    // Loading extra DLLs into Latte itself is harmless — they stay in our address space, not Roblox's.
    static IntPtr NativeLoad(string dllName)
    {
        var h=GetModuleHandleA(dllName);
        if(h!=IntPtr.Zero)return h;
        return LoadLibraryA(dllName);
    }
    static IntPtr NativeGetProcAddress(IntPtr mod,string name)=>GetProcAddress(mod,name);
    static IntPtr NativeGetProcByOrdinal(IntPtr mod,ushort ordinal)=>GetProcAddressByOrdinal(mod,(IntPtr)ordinal);
    [DllImport("kernel32.dll",SetLastError=true)]static extern IntPtr VirtualAllocEx(IntPtr p,IntPtr addr,ulong size,uint type,uint protect);
    [DllImport("kernel32.dll",SetLastError=true)]static extern bool VirtualFreeEx(IntPtr p,IntPtr addr,ulong size,uint type);
    [DllImport("kernel32.dll",SetLastError=true)]static extern bool VirtualProtectEx(IntPtr p,IntPtr addr,ulong size,uint newProtect,out uint oldProtect);
    [DllImport("kernel32.dll",SetLastError=true)]static extern bool WriteProcessMemory(IntPtr p,IntPtr addr,byte[] data,ulong size,out ulong written);
    [DllImport("kernel32.dll",SetLastError=true)]static extern bool ReadProcessMemory(IntPtr p,IntPtr addr,byte[] data,ulong size,out ulong read);
    [DllImport("kernel32.dll",SetLastError=true)]static extern IntPtr OpenThread(uint access,bool inherit,uint tid);
    [DllImport("kernel32.dll",SetLastError=true)]static extern uint SuspendThread(IntPtr t);
    [DllImport("kernel32.dll",SetLastError=true)]static extern uint ResumeThread(IntPtr t);
    [DllImport("kernel32.dll",SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]static extern bool GetThreadContext(IntPtr t,IntPtr ctx);
    [DllImport("kernel32.dll",SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]static extern bool SetThreadContext(IntPtr t,IntPtr ctx);
    [DllImport("kernel32.dll",SetLastError=true)]static extern IntPtr CreateToolhelp32Snapshot(uint flags,uint pid);
    [DllImport("kernel32.dll",SetLastError=true)]static extern bool Thread32First(IntPtr snap,ref THREADENTRY32 te);
    [DllImport("kernel32.dll",SetLastError=true)]static extern bool Thread32Next(IntPtr snap,ref THREADENTRY32 te);

    [StructLayout(LayoutKind.Sequential)]struct THREADENTRY32{public uint dwSize,cntUsage,th32ThreadID,th32OwnerProcessID;public int tpBasePri,tpDeltaPri;public uint dwFlags;}

    internal sealed record MapResult(bool Success,string? Error,IntPtr RemoteBase,IntPtr RemoteEntry,ulong ImageSize);

    internal static MapResult Map(int pid,string dllPath)
    {
        if(!File.Exists(dllPath))return new(false,"DLL not found: "+dllPath,IntPtr.Zero,IntPtr.Zero,0);

        byte[] image;
        try
        {
            byte[] raw=File.ReadAllBytes(dllPath);
            // If the file is a .lbin blob (Phase 8 at-rest cipher), decrypt before mapping. Otherwise treat
            // it as a plaintext PE on disk.
            image=(raw.Length>=4&&BitConverter.ToUInt32(raw,0)==0x4254434CU)?DllCipher.Decrypt(raw):raw;
        }
        catch(Exception e){return new(false,"Read failed: "+e.Message,IntPtr.Zero,IntPtr.Zero,0);}

        if(image.Length<64)return new(false,"Image too small",IntPtr.Zero,IntPtr.Zero,0);
        if(BitConverter.ToUInt16(image,0)!=0x5A4D)return new(false,"Not a PE file",IntPtr.Zero,IntPtr.Zero,0);

        int ntHeaderOffset=BitConverter.ToInt32(image,0x3C);
        if(ntHeaderOffset<0||ntHeaderOffset>image.Length-4)return new(false,"Bad NT header offset",IntPtr.Zero,IntPtr.Zero,0);
        if(BitConverter.ToUInt32(image,ntHeaderOffset)!=0x00004550)return new(false,"Bad PE signature",IntPtr.Zero,IntPtr.Zero,0);

        int optionalHeaderOffset=ntHeaderOffset+24;
        ushort magic=BitConverter.ToUInt16(image,optionalHeaderOffset);
        if(magic!=0x20B)return new(false,"Not PE32+ (x64 required)",IntPtr.Zero,IntPtr.Zero,0);

        uint sizeOfImage=BitConverter.ToUInt32(image,optionalHeaderOffset+56);
        uint entryPointRva=BitConverter.ToUInt32(image,optionalHeaderOffset+16);
        ulong preferredBase=BitConverter.ToUInt64(image,optionalHeaderOffset+24);
        ushort numberOfSections=BitConverter.ToUInt16(image,ntHeaderOffset+6);
        ushort sizeOfOptionalHeader=BitConverter.ToUInt16(image,ntHeaderOffset+20);
        int sectionHeaderOffset=ntHeaderOffset+24+sizeOfOptionalHeader;

        // Data directories live at optional+112 for PE32+. Each entry is 8 bytes (RVA, Size). We care about
        // index 1 (import) and index 5 (base reloc).
        int dataDirOffset=optionalHeaderOffset+112;
        uint importDirRva=BitConverter.ToUInt32(image,dataDirOffset+IMAGE_DIRECTORY_ENTRY_IMPORT*8);
        uint importDirSize=BitConverter.ToUInt32(image,dataDirOffset+IMAGE_DIRECTORY_ENTRY_IMPORT*8+4);
        uint relocDirRva=BitConverter.ToUInt32(image,dataDirOffset+IMAGE_DIRECTORY_ENTRY_BASERELOC*8);
        uint relocDirSize=BitConverter.ToUInt32(image,dataDirOffset+IMAGE_DIRECTORY_ENTRY_BASERELOC*8+4);

        IntPtr process=OpenProcess(PROCESS_CREATE_THREAD|PROCESS_VM_OPERATION|PROCESS_VM_WRITE|PROCESS_VM_READ|PROCESS_QUERY_INFORMATION|PROCESS_SUSPEND_RESUME,false,(uint)pid);
        if(process==IntPtr.Zero)return new(false,"OpenProcess failed: "+Marshal.GetLastWin32Error(),IntPtr.Zero,IntPtr.Zero,0);

        // Pre-flight mitigation check. If the target process enforces ACG (ProhibitDynamicCode) or blocks
        // non-Microsoft binaries, every injection path we have is refused at the kernel layer before any of
        // our code runs. Fail fast with a clear message instead of leaving a confused "Image flush failed".
        string? mitigation=CheckMitigations(process);
        if(mitigation!=null){CloseHandle(process);return new(false,"Target blocks injection: "+mitigation,IntPtr.Zero,IntPtr.Zero,0);}

        // Allocate top-down so the image lands in the upper half of user-mode address space. Scanners that
        // walk the low 32-bit region looking for unrecognized MEM_PRIVATE / MEM_IMAGE allocations miss us.
        IntPtr remoteBase=VirtualAllocEx(process,IntPtr.Zero,sizeOfImage,MEM_COMMIT|MEM_RESERVE|MEM_TOP_DOWN,PAGE_READWRITE);
        if(remoteBase==IntPtr.Zero){CloseHandle(process);return new(false,"VirtualAllocEx failed: "+Marshal.GetLastWin32Error(),IntPtr.Zero,IntPtr.Zero,0);}

        // Work on a local full-size image buffer: we fill it with headers + sections, apply relocations against
        // the ACTUAL remote base, then flush to remote memory as section writes. This lets us do pointer math
        // on a managed byte[] instead of doing per-reloc RPM round trips.
        byte[] localImage=new byte[sizeOfImage];
        try
        {
            uint sizeOfHeaders=BitConverter.ToUInt32(image,optionalHeaderOffset+60);
            Array.Copy(image,0,localImage,0,(int)sizeOfHeaders);

            for(int i=0;i<numberOfSections;i++)
            {
                int so=sectionHeaderOffset+i*40;
                uint virtualAddress=BitConverter.ToUInt32(image,so+12);
                uint sizeOfRawData=BitConverter.ToUInt32(image,so+16);
                uint pointerToRawData=BitConverter.ToUInt32(image,so+20);
                if(sizeOfRawData==0)continue;
                uint copySize=Math.Min(sizeOfRawData,sizeOfImage-virtualAddress);
                Array.Copy(image,(int)pointerToRawData,localImage,(int)virtualAddress,(int)copySize);
            }

            long delta=(long)remoteBase-(long)preferredBase;
            if(delta!=0&&relocDirRva!=0&&relocDirSize!=0)
            {
                string? relocErr=ApplyRelocations(localImage,relocDirRva,relocDirSize,delta);
                if(relocErr!=null){VirtualFreeEx(process,remoteBase,0,MEM_RELEASE);CloseHandle(process);return new(false,"Reloc failed: "+relocErr,IntPtr.Zero,IntPtr.Zero,0);}
            }

            if(importDirRva!=0&&importDirSize!=0)
            {
                string? importErr=ResolveImports(process,localImage,importDirRva);
                if(importErr!=null){VirtualFreeEx(process,remoteBase,0,MEM_RELEASE);CloseHandle(process);return new(false,"Import failed: "+importErr,IntPtr.Zero,IntPtr.Zero,0);}
            }

            if(!WriteProcessMemory(process,remoteBase,localImage,sizeOfImage,out _))
            {
                VirtualFreeEx(process,remoteBase,0,MEM_RELEASE);
                CloseHandle(process);
                return new(false,"Image flush failed: "+Marshal.GetLastWin32Error(),IntPtr.Zero,IntPtr.Zero,0);
            }

            // Section protections per Characteristics.
            for(int i=0;i<numberOfSections;i++)
            {
                int so=sectionHeaderOffset+i*40;
                uint virtualAddress=BitConverter.ToUInt32(image,so+12);
                uint virtualSize=BitConverter.ToUInt32(image,so+8);
                uint characteristics=BitConverter.ToUInt32(image,so+36);
                if(virtualSize==0)continue;
                bool exec=(characteristics&0x20000000)!=0;
                bool read=(characteristics&0x40000000)!=0;
                bool write=(characteristics&0x80000000)!=0;
                uint protect;
                if(exec&&write)protect=PAGE_EXECUTE_READWRITE;        // Should be rare; Byfron will flag this.
                else if(exec&&read)protect=PAGE_EXECUTE_READ;
                else if(exec)protect=PAGE_EXECUTE;
                else if(write)protect=PAGE_READWRITE;
                else if(read)protect=PAGE_READONLY;
                else protect=PAGE_READONLY;
                IntPtr sectionRemote=(IntPtr)((long)remoteBase+virtualAddress);
                VirtualProtectEx(process,sectionRemote,virtualSize,protect,out _);
            }

            IntPtr entryPoint=(IntPtr)((long)remoteBase+entryPointRva);

            // Thread hijack to execute DllMain.
            string? hijackErr=HijackAndInvoke(process,(uint)pid,remoteBase,entryPoint);
            if(hijackErr!=null)
            {
                // Leave the DLL mapped so the user can see telemetry about the failure; InjectionController
                // decides whether to retry. Don't free — Byfron noticed the allocation already.
                CloseHandle(process);
                return new(false,"Entry invoke failed: "+hijackErr,remoteBase,entryPoint,sizeOfImage);
            }

            CloseHandle(process);
            return new(true,null,remoteBase,entryPoint,sizeOfImage);
        }
        catch(Exception e)
        {
            VirtualFreeEx(process,remoteBase,0,MEM_RELEASE);
            CloseHandle(process);
            return new(false,"Map exception: "+e.Message,IntPtr.Zero,IntPtr.Zero,0);
        }
    }

    // Walk IMAGE_BASE_RELOCATION blocks in the image's reloc directory. Each block is a 4-byte RVA + 4-byte
    // block size, followed by (size-8)/2 entries. Each entry is a 16-bit value: top 4 bits = type, bottom 12
    // bits = offset within the block's page. For x64 we only care about IMAGE_REL_BASED_DIR64; skip ABSOLUTE
    // (padding) and HIGHLOW (x86-only, shouldn't appear in a PE32+ image).
    static string? ApplyRelocations(byte[] image,uint relocDirRva,uint relocDirSize,long delta)
    {
        int pos=(int)relocDirRva;
        int end=pos+(int)relocDirSize;
        if(end>image.Length)return "reloc dir out of bounds";
        while(pos<end)
        {
            if(pos+8>image.Length)return "reloc block header oob";
            uint pageRva=BitConverter.ToUInt32(image,pos);
            uint blockSize=BitConverter.ToUInt32(image,pos+4);
            if(blockSize<8||pos+blockSize>end)return "reloc block size invalid";
            int entries=(int)((blockSize-8)/2);
            for(int i=0;i<entries;i++)
            {
                int entryOffset=pos+8+i*2;
                ushort entry=BitConverter.ToUInt16(image,entryOffset);
                ushort type=(ushort)(entry>>12);
                ushort off=(ushort)(entry&0x0FFF);
                if(type==IMAGE_REL_BASED_ABSOLUTE)continue;
                if(type==IMAGE_REL_BASED_DIR64)
                {
                    int target=(int)pageRva+off;
                    if(target<0||target+8>image.Length)return "reloc target oob";
                    ulong orig=BitConverter.ToUInt64(image,target);
                    ulong patched=unchecked(orig+(ulong)delta);
                    byte[] be=BitConverter.GetBytes(patched);
                    Array.Copy(be,0,image,target,8);
                }
                else if(type==IMAGE_REL_BASED_HIGHLOW)
                {
                    int target=(int)pageRva+off;
                    if(target<0||target+4>image.Length)return "reloc HIGHLOW oob";
                    uint orig=BitConverter.ToUInt32(image,target);
                    uint patched=unchecked((uint)(orig+(int)delta));
                    byte[] be=BitConverter.GetBytes(patched);
                    Array.Copy(be,0,image,target,4);
                }
                // Other types (SECTION, REL32, etc.) not expected in a Windows x64 DLL; ignore.
            }
            pos+=(int)blockSize;
        }
        return null;
    }

    // Walk IMAGE_IMPORT_DESCRIPTOR array at image[importDirRva]. Each descriptor has:
    //   +0  OriginalFirstThunk  RVA to INT (names)
    //   +12 Name                RVA to null-terminated DLL name string
    //   +16 FirstThunk          RVA to IAT to overwrite
    // Ends at a zero descriptor. For each DLL we resolve the module's base in the target via PEB.Ldr, then
    // read its export table and match thunks by name or ordinal.
    static string? ResolveImports(IntPtr process,byte[] image,uint importDirRva)
    {
        int pos=(int)importDirRva;
        while(pos+20<=image.Length)
        {
            uint origFirstThunk=BitConverter.ToUInt32(image,pos);
            uint nameRva=BitConverter.ToUInt32(image,pos+12);
            uint firstThunk=BitConverter.ToUInt32(image,pos+16);
            if(origFirstThunk==0&&nameRva==0&&firstThunk==0)break;
            pos+=20;

            string dllName=ReadAsciiStringFromImage(image,(int)nameRva);
            if(string.IsNullOrEmpty(dllName))continue;

            // Local-resolve fast path. System DLLs (kernel32, kernelbase, ntdll, user32, advapi32, and the
            // api-ms-win-* forwarder sets) load at the same address in every process of a Windows boot thanks
            // to shared-image ASLR. GetProcAddress here follows the forwarder chain for us — the returned
            // pointer is valid in the Roblox process too. This sidesteps the forwarder-RVA case the old
            // ExportResolver returned 0 for, which was the "import not found" failure.
            IntPtr localModule=NativeLoad(dllName);
            (IntPtr moduleBase,byte[] moduleImage)=FindModuleInTarget(process,dllName);
            if(localModule==IntPtr.Zero&&moduleBase==IntPtr.Zero)return "module not loaded in target: "+dllName;

            uint thunkRead=origFirstThunk!=0?origFirstThunk:firstThunk;
            int writeOffset=(int)firstThunk;
            int readOffset=(int)thunkRead;
            while(readOffset+8<=image.Length)
            {
                ulong thunk=BitConverter.ToUInt64(image,readOffset);
                if(thunk==0)break;
                ulong resolved=0;
                string what;
                if((thunk&0x8000000000000000UL)!=0)
                {
                    ushort ordinal=(ushort)(thunk&0xFFFF);
                    what="#"+ordinal;
                    if(localModule!=IntPtr.Zero){var p=NativeGetProcByOrdinal(localModule,ordinal);if(p!=IntPtr.Zero)resolved=(ulong)p.ToInt64();}
                    if(resolved==0&&moduleBase!=IntPtr.Zero)resolved=ExportResolver.ResolveByOrdinal(process,moduleBase,moduleImage,ordinal);
                }
                else
                {
                    uint hintNameRva=(uint)(thunk&0x7FFFFFFF);
                    string fnName=ReadAsciiStringFromImage(image,(int)hintNameRva+2);
                    what=fnName;
                    if(localModule!=IntPtr.Zero){var p=NativeGetProcAddress(localModule,fnName);if(p!=IntPtr.Zero)resolved=(ulong)p.ToInt64();}
                    if(resolved==0&&moduleBase!=IntPtr.Zero)resolved=ExportResolver.ResolveByName(process,moduleBase,moduleImage,fnName);
                }
                if(resolved==0)return $"export not found in {dllName}: {what}";
                byte[] be=BitConverter.GetBytes(resolved);
                Array.Copy(be,0,image,writeOffset,8);
                readOffset+=8;
                writeOffset+=8;
            }
        }
        return null;
    }

    static string ReadAsciiStringFromImage(byte[] image,int offset)
    {
        if(offset<0||offset>=image.Length)return "";
        int end=offset;
        while(end<image.Length&&image[end]!=0)end++;
        return Encoding.ASCII.GetString(image,offset,end-offset);
    }

    // Walk the target's PEB.Ldr.InMemoryOrderModuleList, matching module name case-insensitively. Returns the
    // module's base + a cached copy of its PE headers (for the subsequent export-table walk).
    static (IntPtr,byte[]) FindModuleInTarget(IntPtr process,string dllName)
    {
        IntPtr peb=GetRemotePebAddress(process);
        if(peb==IntPtr.Zero)return (IntPtr.Zero,Array.Empty<byte>());

        byte[] pebBuf=new byte[0x100];
        if(!ReadProcessMemory(process,peb,pebBuf,(ulong)pebBuf.Length,out _))return (IntPtr.Zero,Array.Empty<byte>());

        // PEB.Ldr at +0x18 (x64).
        IntPtr ldr=(IntPtr)BitConverter.ToInt64(pebBuf,0x18);
        if(ldr==IntPtr.Zero)return (IntPtr.Zero,Array.Empty<byte>());

        // PEB_LDR_DATA.InMemoryOrderModuleList at +0x20 (x64). LIST_ENTRY = 16 bytes.
        byte[] ldrBuf=new byte[0x60];
        if(!ReadProcessMemory(process,ldr,ldrBuf,(ulong)ldrBuf.Length,out _))return (IntPtr.Zero,Array.Empty<byte>());
        IntPtr listHead=(IntPtr)((long)ldr+0x20);
        IntPtr firstFlink=(IntPtr)BitConverter.ToInt64(ldrBuf,0x20);

        IntPtr cur=firstFlink;
        int safety=0;
        while(cur!=listHead&&safety<1024)
        {
            // LDR_DATA_TABLE_ENTRY on x64:
            //   +0x00 InLoadOrderLinks
            //   +0x10 InMemoryOrderLinks     ← cur points here
            //   +0x20 InInitializationOrderLinks
            //   +0x30 DllBase
            //   +0x38 EntryPoint
            //   +0x40 SizeOfImage
            //   +0x48 FullDllName (UNICODE_STRING: ushort Length, ushort MaxLen, uint pad, pointer Buffer)
            //   +0x58 BaseDllName
            byte[] entryBuf=new byte[0x80];
            if(!ReadProcessMemory(process,cur,entryBuf,(ulong)entryBuf.Length,out _))break;

            IntPtr dllBase=(IntPtr)BitConverter.ToInt64(entryBuf,0x20);  // Offset from InMemoryOrderLinks.
            ushort baseNameLen=BitConverter.ToUInt16(entryBuf,0x48);
            IntPtr baseNameBuf=(IntPtr)BitConverter.ToInt64(entryBuf,0x50);

            if(dllBase!=IntPtr.Zero&&baseNameLen>0&&baseNameLen<512&&baseNameBuf!=IntPtr.Zero)
            {
                byte[] nameBytes=new byte[baseNameLen];
                if(ReadProcessMemory(process,baseNameBuf,nameBytes,(ulong)baseNameLen,out _))
                {
                    string name=Encoding.Unicode.GetString(nameBytes);
                    if(string.Equals(name,dllName,StringComparison.OrdinalIgnoreCase))
                    {
                        byte[] hdr=new byte[0x1000];
                        ReadProcessMemory(process,dllBase,hdr,(ulong)hdr.Length,out _);
                        return (dllBase,hdr);
                    }
                }
            }

            IntPtr nextFlink=(IntPtr)BitConverter.ToInt64(entryBuf,0);  // InMemoryOrderLinks.Flink.
            if(nextFlink==cur)break;
            cur=nextFlink;
            safety++;
        }
        return (IntPtr.Zero,Array.Empty<byte>());
    }

    [DllImport("ntdll.dll")]static extern int NtQueryInformationProcess(IntPtr p,int cls,IntPtr buf,uint size,out uint ret);
    [StructLayout(LayoutKind.Sequential)]struct PROCESS_BASIC_INFORMATION{public IntPtr ExitStatus,PebBase,AffinityMask,BasePriority,UniqueProcessId,InheritedFromUniqueProcessId;}
    static IntPtr GetRemotePebAddress(IntPtr process)
    {
        var pbi=new PROCESS_BASIC_INFORMATION();
        int size=Marshal.SizeOf<PROCESS_BASIC_INFORMATION>();
        IntPtr buf=Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(pbi,buf,false);
            int status=NtQueryInformationProcess(process,0,buf,(uint)size,out _);
            if(status<0)return IntPtr.Zero;
            pbi=Marshal.PtrToStructure<PROCESS_BASIC_INFORMATION>(buf);
            return pbi.PebBase;
        }
        finally{Marshal.FreeHGlobal(buf);}
    }

    // Thread hijack: find any ready-state Roblox thread, suspend it, write a shellcode trampoline that calls
    // DllMain, set RIP to the trampoline, resume. The trampoline restores the thread's RIP and returns to
    // normal execution when DllMain finishes.
    //
    // Shellcode layout (x64):
    //   sub rsp, 0x28                           // shadow + align
    //   mov rcx, [rip+base_var]
    //   mov rdx, 1                              // DLL_PROCESS_ATTACH
    //   xor r8, r8
    //   mov rax, [rip+entry_var]
    //   call rax
    //   mov rax, [rip+done_var]
    //   mov byte ptr [rax], 1                   // signal completion
    //   add rsp, 0x28
    //   ret                                     // returns to saved_rip via the context's stack
    //
    // Pattern: we DON'T save/restore RIP via the trampoline — we let the callee's ret pop the saved_rip we
    // placed on the stack before setting RIP to the trampoline. To do that we decrement RSP by 8 and write
    // saved_rip there before SetThreadContext.
    static string? HijackAndInvoke(IntPtr process,uint pid,IntPtr remoteBase,IntPtr remoteEntry)
    {
        // TWO separate allocations so VirtualProtect page rounding doesn't lock the completion byte:
        //   stub page — code (RX)  + read-only data vars (base/entry pointers, done_var pointer). Fine as RX,
        //               since the stub only reads from offsets inside this page.
        //   flag page — single byte the stub writes to signal DllMain returned. Stays PAGE_READWRITE.
        // When both lived in one page, the 0x80-byte VirtualProtectEx rounded up to the full page, turning
        // the done-flag offset read-only too. The stub's `mov byte ptr [rax], 1` then faulted and the flag
        // never got written — the 2s poll in Latte timed out with "DllMain did not signal completion".
        IntPtr stub=VirtualAllocEx(process,IntPtr.Zero,0x200,MEM_COMMIT|MEM_RESERVE,PAGE_READWRITE);
        if(stub==IntPtr.Zero)return "stub alloc failed: "+Marshal.GetLastWin32Error();
        IntPtr flagPage=VirtualAllocEx(process,IntPtr.Zero,0x1000,MEM_COMMIT|MEM_RESERVE,PAGE_READWRITE);
        if(flagPage==IntPtr.Zero){VirtualFreeEx(process,stub,0,MEM_RELEASE);return "flag alloc failed: "+Marshal.GetLastWin32Error();}

        // Data layout at stub+0:
        //   +0x00  shellcode (up to 0x80 bytes)
        //   +0x80  base_var (qword)
        //   +0x88  entry_var (qword)
        //   +0x90  done_var (qword — pointer to flagPage, where done flag lives)
        // flagPage+0 — done_flag (byte). Written 1 by stub via [done_var].
        byte[] scData=new byte[0x200];
        int sc=0;

        // sub rsp, 0x28 — 48 83 EC 28
        scData[sc++]=0x48;scData[sc++]=0x83;scData[sc++]=0xEC;scData[sc++]=0x28;

        // mov rcx, [rip+disp32] — 48 8B 0D xx xx xx xx (load base_var)
        scData[sc++]=0x48;scData[sc++]=0x8B;scData[sc++]=0x0D;
        int baseDispFixup=sc; sc+=4;

        // mov rdx, 1 — 48 C7 C2 01 00 00 00
        scData[sc++]=0x48;scData[sc++]=0xC7;scData[sc++]=0xC2;scData[sc++]=0x01;scData[sc++]=0x00;scData[sc++]=0x00;scData[sc++]=0x00;

        // xor r8d, r8d — 45 31 C0
        scData[sc++]=0x45;scData[sc++]=0x31;scData[sc++]=0xC0;

        // mov rax, [rip+disp32] — 48 8B 05 xx xx xx xx (load entry_var)
        scData[sc++]=0x48;scData[sc++]=0x8B;scData[sc++]=0x05;
        int entryDispFixup=sc; sc+=4;

        // call rax — FF D0
        scData[sc++]=0xFF;scData[sc++]=0xD0;

        // mov rax, [rip+disp32] — 48 8B 05 xx xx xx xx (load done_var)
        scData[sc++]=0x48;scData[sc++]=0x8B;scData[sc++]=0x05;
        int doneDispFixup=sc; sc+=4;

        // mov byte ptr [rax], 1 — C6 00 01
        scData[sc++]=0xC6;scData[sc++]=0x00;scData[sc++]=0x01;

        // add rsp, 0x28 — 48 83 C4 28
        scData[sc++]=0x48;scData[sc++]=0x83;scData[sc++]=0xC4;scData[sc++]=0x28;

        // ret — C3
        scData[sc++]=0xC3;

        int varBase=0x80;
        int varEntry=0x88;
        int varDone=0x90;

        // Fixup RIP-relative displacements. Each disp is relative to the NEXT instruction, i.e. (varOffset) - (fixupOffset + 4).
        void WriteDisp(int fixupAt,int targetOffset)
        {
            int rel=targetOffset-(fixupAt+4);
            byte[] b=BitConverter.GetBytes(rel);
            Array.Copy(b,0,scData,fixupAt,4);
        }
        WriteDisp(baseDispFixup,varBase);
        WriteDisp(entryDispFixup,varEntry);
        WriteDisp(doneDispFixup,varDone);

        // Fill vars. done_var points at flagPage (separate RW allocation — stays writable after stub flip).
        Array.Copy(BitConverter.GetBytes((long)remoteBase),0,scData,varBase,8);
        Array.Copy(BitConverter.GetBytes((long)remoteEntry),0,scData,varEntry,8);
        Array.Copy(BitConverter.GetBytes((long)flagPage),0,scData,varDone,8);

        if(!WriteProcessMemory(process,stub,scData,(ulong)scData.Length,out _))
        {
            VirtualFreeEx(process,stub,0,MEM_RELEASE);
            VirtualFreeEx(process,flagPage,0,MEM_RELEASE);
            return "stub write failed";
        }

        // Zero the flag page explicitly.
        byte[] zero=new byte[1];
        if(!WriteProcessMemory(process,flagPage,zero,1,out _))
        {
            VirtualFreeEx(process,stub,0,MEM_RELEASE);
            VirtualFreeEx(process,flagPage,0,MEM_RELEASE);
            return "flag init failed";
        }

        // Flip the ENTIRE stub page to RX. All reads the stub does land here; writes go to the separate
        // flagPage which stays RW.
        VirtualProtectEx(process,stub,0x200,PAGE_EXECUTE_READ,out _);

        // Find a target thread to hijack. Pick a non-main thread if possible — the main thread often drives
        // UI message pumps and suspending it visibly stutters the game. Threads later in the snapshot are
        // typically worker threads (audio, network, physics).
        uint targetTid=PickHijackCandidate(pid);
        if(targetTid==0)
        {
            VirtualFreeEx(process,stub,0,MEM_RELEASE);
            VirtualFreeEx(process,flagPage,0,MEM_RELEASE);
            return "no thread candidate found";
        }

        IntPtr thread=OpenThread(THREAD_GET_CONTEXT|THREAD_SET_CONTEXT|THREAD_SUSPEND_RESUME,false,targetTid);
        if(thread==IntPtr.Zero)
        {
            VirtualFreeEx(process,stub,0,MEM_RELEASE);
            VirtualFreeEx(process,flagPage,0,MEM_RELEASE);
            return "OpenThread failed: "+Marshal.GetLastWin32Error();
        }

        try
        {
            if(SuspendThread(thread)==0xFFFFFFFF)return "SuspendThread failed: "+Marshal.GetLastWin32Error();

            // CONTEXT must be 16-byte aligned. Allocate aligned unmanaged buffer.
            int ctxSize=0x4D0;  // CONTEXT (x64) size is 0x4D0 bytes.
            IntPtr ctxRaw=Marshal.AllocHGlobal(ctxSize+16);
            IntPtr ctx=(IntPtr)(((long)ctxRaw+15)&~15L);
            try
            {
                // Zero then set ContextFlags (first field).
                for(int i=0;i<ctxSize;i++)Marshal.WriteByte(ctx,i,0);
                Marshal.WriteInt32(ctx,0x30,(int)CONTEXT_FULL);  // ContextFlags at offset 0x30.
                if(!GetThreadContext(thread,ctx)){ResumeThread(thread);return "GetThreadContext failed: "+Marshal.GetLastWin32Error();}

                // CONTEXT layout (x64) — the fields we touch:
                //   +0x30  ContextFlags
                //   +0x78  Rax
                //   +0x98  Rcx (we don't care, stub reloads)
                //   +0xF8  Rsp
                //   +0xF8  Rsp
                //   +0x100 Rbp (don't touch)
                //   +0xF8  Rsp
                //   +0xF8  Rsp
                //   +0xF8 Rsp (offset 0xF8)
                //   +0x100 Rbp
                //   +0xE0 ..
                //   Actual offsets: Rsp=0x98+... let me just use known table.
                //
                // Correct x64 CONTEXT offsets:
                //   Rax 0x78  Rcx 0x80  Rdx 0x88  Rbx 0x90  Rsp 0x98  Rbp 0xA0
                //   Rsi 0xA8  Rdi 0xB0  R8 0xB8   R9 0xC0  R10 0xC8  R11 0xD0
                //   R12 0xD8  R13 0xE0  R14 0xE8  R15 0xF0  Rip 0xF8
                long rsp=Marshal.ReadInt64(ctx,0x98);
                long rip=Marshal.ReadInt64(ctx,0xF8);

                // Decrement RSP by 8 and write saved RIP there so stub's final `ret` returns to the original
                // code. Writing memory in the target at the new RSP.
                long newRsp=rsp-8;
                byte[] ripBytes=BitConverter.GetBytes(rip);
                if(!WriteProcessMemory(process,(IntPtr)newRsp,ripBytes,8,out _))
                {
                    ResumeThread(thread);
                    return "stack rip write failed: "+Marshal.GetLastWin32Error();
                }

                Marshal.WriteInt64(ctx,0x98,newRsp);
                Marshal.WriteInt64(ctx,0xF8,(long)stub);
                Marshal.WriteInt32(ctx,0x30,(int)CONTEXT_FULL);

                if(!SetThreadContext(thread,ctx))
                {
                    ResumeThread(thread);
                    return "SetThreadContext failed: "+Marshal.GetLastWin32Error();
                }

                ResumeThread(thread);
            }
            finally{Marshal.FreeHGlobal(ctxRaw);}

            // Poll completion flag (up to ~5 seconds). DllMain spawns a worker thread and returns quickly,
            // but Hyperion-aware pages add latency; keep the window generous.
            byte[] flagBuf=new byte[1];
            bool done=false;
            for(int i=0;i<500;i++)
            {
                Thread.Sleep(10);
                if(ReadProcessMemory(process,flagPage,flagBuf,1,out _)&&flagBuf[0]!=0)
                {
                    done=true;
                    break;
                }
            }
            if(!done){VirtualFreeEx(process,stub,0,MEM_RELEASE);VirtualFreeEx(process,flagPage,0,MEM_RELEASE);return "DllMain did not signal completion within 5s";}

            // Leave allocations in place — freeing immediately after inject has shown up as a signature on
            // some scanners. The pages are small (0x200 + 0x1000) and MEM_PRIVATE anonymous; they stay until
            // Roblox exits. The bridge thread inside the DLL now owns the lifecycle.
            return null;
        }
        finally{CloseHandle(thread);}
    }

    static uint PickHijackCandidate(uint pid)
    {
        IntPtr snap=CreateToolhelp32Snapshot(TH32CS_SNAPTHREAD,0);
        if(snap==IntPtr.Zero||snap==(IntPtr)(-1))return 0;
        try
        {
            THREADENTRY32 te=default;
            te.dwSize=(uint)Marshal.SizeOf<THREADENTRY32>();
            if(!Thread32First(snap,ref te))return 0;
            uint last=0;
            int count=0;
            do
            {
                if(te.th32OwnerProcessID==pid)
                {
                    last=te.th32ThreadID;
                    count++;
                    if(count>=3)return last;  // Prefer the ~3rd thread — usually a stable worker, not the main UI/render.
                }
            }while(Thread32Next(snap,ref te));
            return last;  // Fall back to whatever we found.
        }
        finally{CloseHandle(snap);}
    }

    // Pre-flight mitigation check. Returns null when injection is viable, or a short human-readable string
    // naming the mitigation that will block us. We query:
    //  - ProcessDynamicCodePolicy (ACG) — prohibits VirtualAllocEx with execute bits and VirtualProtectEx
    //    flipping pages to executable. Our stub and image both need RX pages. If ProhibitDynamicCode=1, bail.
    //  - ProcessSignaturePolicy / BlockNonMicrosoftBinaries — blocks loading of non-MS-signed code.
    //    Doesn't affect manual-map (no LoadLibrary) but a sign the process is hardened.
    //  - ProcessStrictHandleCheckPolicy — closing a bad handle crashes the process. We don't close bad
    //    handles so this is informational only (log it, don't fail).
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool GetProcessMitigationPolicy(IntPtr process,int policy,out ulong buffer,IntPtr size);
    const int ProcessDynamicCodePolicy=4;
    const int ProcessSignaturePolicy=3;

    static string? CheckMitigations(IntPtr process)
    {
        // Each policy returns a bitfield in a ULONG. Bit 0 of ProcessDynamicCodePolicy = ProhibitDynamicCode.
        if(GetProcessMitigationPolicy(process,ProcessDynamicCodePolicy,out ulong dynBits,(IntPtr)4))
        {
            if((dynBits&1UL)!=0)return "ACG (ProhibitDynamicCode) enabled — manual-map cannot allocate executable memory";
        }
        if(GetProcessMitigationPolicy(process,ProcessSignaturePolicy,out ulong sigBits,(IntPtr)4))
        {
            // Bit 0 = MicrosoftSignedOnly. Manual-map skips the loader so this alone doesn't block us, but
            // combined with page-protection enforcement on the image region it can. Informational.
            // Don't fail here.
            _=sigBits;
        }
        return null;
    }
}

// We needed processed-aware export resolution — the broken stub above stays only as scaffolding. Real
// resolution happens in a dedicated helper that owns the process handle.
internal static class ExportResolver
{
    [DllImport("kernel32.dll",SetLastError=true)]static extern bool ReadProcessMemory(IntPtr p,IntPtr addr,byte[] data,ulong size,out ulong read);

    internal static ulong ResolveByName(IntPtr process,IntPtr moduleBase,byte[] headerCache,string name)
    {
        if(headerCache.Length<0x400)return 0;
        int ntOffset=BitConverter.ToInt32(headerCache,0x3C);
        if(ntOffset<0||ntOffset+0x100>headerCache.Length)return 0;
        int optOffset=ntOffset+24;
        uint exportRva=BitConverter.ToUInt32(headerCache,optOffset+112);
        uint exportSize=BitConverter.ToUInt32(headerCache,optOffset+112+4);
        if(exportRva==0||exportSize==0)return 0;

        byte[] exp=new byte[exportSize];
        if(!ReadProcessMemory(process,(IntPtr)((long)moduleBase+exportRva),exp,exportSize,out _))return 0;

        // IMAGE_EXPORT_DIRECTORY (40 bytes):
        //   +0x00 Characteristics
        //   +0x04 TimeDateStamp
        //   +0x08 MajorVersion / MinorVersion
        //   +0x0C Name
        //   +0x10 Base
        //   +0x14 NumberOfFunctions
        //   +0x18 NumberOfNames
        //   +0x1C AddressOfFunctions  (RVA to array of RVAs)
        //   +0x20 AddressOfNames      (RVA to array of RVAs to name strings)
        //   +0x24 AddressOfNameOrdinals (RVA to array of ushort ordinals)
        uint ordinalBase=BitConverter.ToUInt32(exp,0x10);
        uint numFuncs=BitConverter.ToUInt32(exp,0x14);
        uint numNames=BitConverter.ToUInt32(exp,0x18);
        uint funcsRva=BitConverter.ToUInt32(exp,0x1C);
        uint namesRva=BitConverter.ToUInt32(exp,0x20);
        uint ordsRva=BitConverter.ToUInt32(exp,0x24);

        byte[] funcs=new byte[numFuncs*4];
        byte[] names=new byte[numNames*4];
        byte[] ords=new byte[numNames*2];
        if(!ReadProcessMemory(process,(IntPtr)((long)moduleBase+funcsRva),funcs,(ulong)funcs.Length,out _))return 0;
        if(!ReadProcessMemory(process,(IntPtr)((long)moduleBase+namesRva),names,(ulong)names.Length,out _))return 0;
        if(!ReadProcessMemory(process,(IntPtr)((long)moduleBase+ordsRva),ords,(ulong)ords.Length,out _))return 0;

        for(uint i=0;i<numNames;i++)
        {
            uint nameRva=BitConverter.ToUInt32(names,(int)(i*4));
            string fn=ReadTargetString(process,(IntPtr)((long)moduleBase+nameRva),128);
            if(fn==name)
            {
                ushort ord=BitConverter.ToUInt16(ords,(int)(i*2));
                if(ord>=numFuncs)return 0;
                uint fnRva=BitConverter.ToUInt32(funcs,(int)(ord*4));
                // Forwarded exports (RVA within export dir) — rare for the ntdll/kernel32 functions we need.
                if(fnRva>=exportRva&&fnRva<exportRva+exportSize)return 0;
                return (ulong)((long)moduleBase+fnRva);
            }
        }
        return 0;
    }

    internal static ulong ResolveByOrdinal(IntPtr process,IntPtr moduleBase,byte[] headerCache,ushort ordinal)
    {
        if(headerCache.Length<0x400)return 0;
        int ntOffset=BitConverter.ToInt32(headerCache,0x3C);
        if(ntOffset<0||ntOffset+0x100>headerCache.Length)return 0;
        int optOffset=ntOffset+24;
        uint exportRva=BitConverter.ToUInt32(headerCache,optOffset+112);
        uint exportSize=BitConverter.ToUInt32(headerCache,optOffset+112+4);
        if(exportRva==0||exportSize==0)return 0;

        byte[] exp=new byte[exportSize];
        if(!ReadProcessMemory(process,(IntPtr)((long)moduleBase+exportRva),exp,exportSize,out _))return 0;
        uint ordinalBase=BitConverter.ToUInt32(exp,0x10);
        uint numFuncs=BitConverter.ToUInt32(exp,0x14);
        uint funcsRva=BitConverter.ToUInt32(exp,0x1C);
        if(ordinal<ordinalBase||ordinal>=ordinalBase+numFuncs)return 0;
        byte[] funcs=new byte[numFuncs*4];
        if(!ReadProcessMemory(process,(IntPtr)((long)moduleBase+funcsRva),funcs,(ulong)funcs.Length,out _))return 0;
        uint index=(uint)ordinal-ordinalBase;
        uint fnRva=BitConverter.ToUInt32(funcs,(int)(index*4));
        return (ulong)((long)moduleBase+fnRva);
    }

    static string ReadTargetString(IntPtr process,IntPtr addr,int max)
    {
        byte[] buf=new byte[max];
        if(!ReadProcessMemory(process,addr,buf,(ulong)max,out _))return "";
        int len=0;
        while(len<max&&buf[len]!=0)len++;
        return Encoding.ASCII.GetString(buf,0,len);
    }
}

// 32-bit Package Support Framework fixup for Visual C++ 6 (MSDEV.exe).
// DEVRES.PKG copies its 552-byte CUSTOMIZ RCDATA resource into a heap buffer and parses
// 13 entries of four strings from it, but the last string starts at the end of the
// resource. It measures the file-filter text, allocates two buffers, then copies the
// text, reading past the end of its copy both times. The allocations change the heap
// header bytes it reads past the end, so the copy can be longer than measured and
// overrun the filter buffer, corrupting the heap. Whether that happens depends on the
// heap layout, which is why it crashed in the package and not on an unpackaged install.
// This returns CUSTOMIZ resources with zero bytes appended, so the last string is empty.
// Padded resources are logged to %LOCALAPPDATA%\Microsoft\Visual Studio 6\MsdevResource.log.

#define WIN32_LEAN_AND_MEAN
#include <windows.h>

#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <wchar.h>

namespace {

constexpr DWORD kPadBytes = 16;
constexpr size_t kMaxResources = 8;

using PsfRegisterFn = DWORD(__stdcall*)(void** implFn, void* fixupFn);
using FindResourceAFn = HRSRC(__stdcall*)(HMODULE, LPCSTR, LPCSTR);
using SizeofResourceFn = DWORD(__stdcall*)(HMODULE, HRSRC);
using LoadResourceFn = HGLOBAL(__stdcall*)(HMODULE, HRSRC);
using LockResourceFn = LPVOID(__stdcall*)(HGLOBAL);

PsfRegisterFn g_register = nullptr;
PsfRegisterFn g_unregister = nullptr;

FindResourceAFn g_findA = nullptr;
SizeofResourceFn g_sizeof = nullptr;
LoadResourceFn g_load = nullptr;
LockResourceFn g_lock = nullptr;

// A CUSTOMIZ resource and its padded copy, made on first load.
struct PaddedResource {
    HRSRC info;
    BYTE* data;
};

PaddedResource g_resources[kMaxResources] = {};
size_t g_resourceCount = 0;
SRWLOCK g_lockResources = SRWLOCK_INIT;

wchar_t g_logPath[1024] = {};

void Log(const wchar_t* format, ...) {
    if (g_logPath[0] == L'\0') {
        return;
    }
    wchar_t line[1024];
    va_list args;
    va_start(args, format);
    const int written = _vsnwprintf_s(line, _countof(line), _TRUNCATE, format, args);
    va_end(args);
    if (written < 0) {
        line[_countof(line) - 1] = L'\0';
    }

    char utf8[3072];
    const int bytes = WideCharToMultiByte(CP_UTF8, 0, line, -1, utf8, sizeof(utf8) - 2, nullptr, nullptr);
    if (bytes <= 1) {
        return;
    }
    utf8[bytes - 1] = '\r';
    utf8[bytes] = '\n';

    HANDLE file = CreateFileW(g_logPath, FILE_APPEND_DATA, FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr, OPEN_ALWAYS,
        FILE_ATTRIBUTE_NORMAL, nullptr);
    if (file == INVALID_HANDLE_VALUE) {
        return;
    }
    DWORD done = 0;
    WriteFile(file, utf8, static_cast<DWORD>(bytes + 1), &done, nullptr);
    CloseHandle(file);
}

void InitLog() {
    wchar_t path[1024];
    const DWORD length = GetEnvironmentVariableW(L"LOCALAPPDATA", path, _countof(path));
    if (length == 0 || length >= _countof(path) - 64) {
        return;
    }
    wcscat_s(path, L"\\Microsoft");
    CreateDirectoryW(path, nullptr);
    wcscat_s(path, L"\\Visual Studio 6");
    CreateDirectoryW(path, nullptr);
    wcscat_s(path, L"\\MsdevResource.log");
    wcscpy_s(g_logPath, path);
}

PaddedResource* FindTracked(HRSRC info) {
    for (size_t i = 0; i < g_resourceCount; ++i) {
        if (g_resources[i].info == info) {
            return &g_resources[i];
        }
    }
    return nullptr;
}

bool IsPadded(LPCVOID data) {
    AcquireSRWLockShared(&g_lockResources);
    bool found = false;
    for (size_t i = 0; i < g_resourceCount && !found; ++i) {
        found = g_resources[i].data != nullptr && g_resources[i].data == data;
    }
    ReleaseSRWLockShared(&g_lockResources);
    return found;
}

bool IsTracked(HRSRC info) {
    AcquireSRWLockShared(&g_lockResources);
    const bool found = FindTracked(info) != nullptr;
    ReleaseSRWLockShared(&g_lockResources);
    return found;
}

HRSRC __stdcall FindResourceAHook(HMODULE module, LPCSTR name, LPCSTR type) {
    const HRSRC info = g_findA(module, name, type);
    if (info == nullptr || type != MAKEINTRESOURCEA(10) || IS_INTRESOURCE(name) || _stricmp(name, "CUSTOMIZ") != 0) {
        return info;
    }
    AcquireSRWLockExclusive(&g_lockResources);
    if (FindTracked(info) == nullptr && g_resourceCount < kMaxResources) {
        g_resources[g_resourceCount++] = {info, nullptr};
    }
    ReleaseSRWLockExclusive(&g_lockResources);
    return info;
}

DWORD __stdcall SizeofResourceHook(HMODULE module, HRSRC info) {
    const DWORD size = g_sizeof(module, info);
    return size != 0 && IsTracked(info) ? size + kPadBytes : size;
}

HGLOBAL __stdcall LoadResourceHook(HMODULE module, HRSRC info) {
    if (info == nullptr || !IsTracked(info)) {
        return g_load(module, info);
    }
    AcquireSRWLockExclusive(&g_lockResources);
    PaddedResource* resource = FindTracked(info);
    if (resource->data == nullptr) {
        const HGLOBAL original = g_load(module, info);
        const BYTE* source = original != nullptr ? static_cast<const BYTE*>(g_lock(original)) : nullptr;
        const DWORD size = g_sizeof(module, info);
        BYTE* padded = source != nullptr && size != 0
            ? static_cast<BYTE*>(HeapAlloc(GetProcessHeap(), HEAP_ZERO_MEMORY, size + kPadBytes))
            : nullptr;
        if (padded != nullptr) {
            memcpy(padded, source, size);
            resource->data = padded;
            wchar_t modulePath[MAX_PATH] = {};
            GetModuleFileNameW(module, modulePath, _countof(modulePath));
            Log(L"CUSTOMIZ in %s padded from %lu to %lu bytes", modulePath, size, size + kPadBytes);
        }
    }
    BYTE* data = resource->data;
    ReleaseSRWLockExclusive(&g_lockResources);
    return data != nullptr ? static_cast<HGLOBAL>(data) : g_load(module, info);
}

LPVOID __stdcall LockResourceHook(HGLOBAL resource) {
    return IsPadded(resource) ? resource : g_lock(resource);
}

template <typename T>
bool Resolve(HMODULE module, const char* name, T* target) {
    *target = reinterpret_cast<T>(GetProcAddress(module, name));
    if (*target == nullptr) {
        Log(L"init: GetProcAddress failed for %S", name);
        return false;
    }
    return true;
}

template <typename T>
DWORD Attach(T* target, T detour) {
    return g_register(reinterpret_cast<void**>(target), reinterpret_cast<void*>(detour));
}

template <typename T>
void Detach(T* target, T detour) {
    if (g_unregister != nullptr && *target != nullptr) {
        g_unregister(reinterpret_cast<void**>(target), reinterpret_cast<void*>(detour));
    }
}

}  // namespace

extern "C" __declspec(dllexport) int __stdcall PSFInitialize() {
    InitLog();
    HMODULE runtime = GetModuleHandleW(L"PsfRuntime32.dll");
    if (runtime == nullptr) {
        return ERROR_MOD_NOT_FOUND;
    }
    g_register = reinterpret_cast<PsfRegisterFn>(GetProcAddress(runtime, "_PSFRegister@8"));
    g_unregister = reinterpret_cast<PsfRegisterFn>(GetProcAddress(runtime, "_PSFUnregister@8"));
    if (g_register == nullptr) {
        return ERROR_PROC_NOT_FOUND;
    }

    HMODULE kernel = GetModuleHandleW(L"kernel32.dll");
    if (kernel == nullptr) {
        return ERROR_MOD_NOT_FOUND;
    }
    if (!Resolve(kernel, "FindResourceA", &g_findA) || !Resolve(kernel, "SizeofResource", &g_sizeof) ||
        !Resolve(kernel, "LoadResource", &g_load) || !Resolve(kernel, "LockResource", &g_lock)) {
        return ERROR_PROC_NOT_FOUND;
    }

    DWORD status = Attach(&g_findA, FindResourceAHook);
    if (status == ERROR_SUCCESS) status = Attach(&g_sizeof, SizeofResourceHook);
    if (status == ERROR_SUCCESS) status = Attach(&g_load, LoadResourceHook);
    if (status == ERROR_SUCCESS) status = Attach(&g_lock, LockResourceHook);
    Log(L"init: pid %lu, hooks attached (%lu)", GetCurrentProcessId(), status);
    return static_cast<int>(status);
}

extern "C" __declspec(dllexport) int __stdcall PSFUninitialize() {
    Detach(&g_lock, LockResourceHook);
    Detach(&g_load, LoadResourceHook);
    Detach(&g_sizeof, SizeofResourceHook);
    Detach(&g_findA, FindResourceAHook);
    return ERROR_SUCCESS;
}

#ifdef _M_IX86
#pragma comment(linker, "/EXPORT:PSFInitialize=_PSFInitialize@0")
#pragma comment(linker, "/EXPORT:PSFUninitialize=_PSFUninitialize@0")
#endif

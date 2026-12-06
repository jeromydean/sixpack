// 32-bit Package Support Framework fixup for Visual Basic 6 Data View.
// RegLegacyFixups cannot change a request that is already only MAXIMUM_ALLOWED.
// On the six HKCR keys Procmon showed denied, this turns that request into KEY_READ
// and opens the key instead of creating it. Read/write opens and creates of a few
// package keys, including the Visual Component Manager add-in's HKLM key, become
// read-only opens.
// It also serves C:\Windows\VBADDIN.INI from a per-user copy, so VB6 can save add-in
// settings, for CreateFile and for the private profile functions VB6 uses.

#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <winternl.h>

#include <string.h>

namespace {

constexpr DWORD kMaximumAllowed = 0x02000000;
constexpr REGSAM kWow64View = KEY_WOW64_32KEY | KEY_WOW64_64KEY;

using PsfRegisterFn = DWORD(__stdcall*)(void** implFn, void* fixupFn);

using RegCreateKeyExWFn = LSTATUS(__stdcall*)(
    HKEY, LPCWSTR, DWORD, LPWSTR, DWORD, REGSAM, LPSECURITY_ATTRIBUTES, PHKEY, LPDWORD);
using RegCreateKeyExAFn = LSTATUS(__stdcall*)(
    HKEY, LPCSTR, DWORD, LPSTR, DWORD, REGSAM, LPSECURITY_ATTRIBUTES, PHKEY, LPDWORD);
using RegOpenKeyExWFn = LSTATUS(__stdcall*)(HKEY, LPCWSTR, DWORD, REGSAM, PHKEY);
using RegOpenKeyExAFn = LSTATUS(__stdcall*)(HKEY, LPCSTR, DWORD, REGSAM, PHKEY);
using RegCreateKeyWFn = LSTATUS(__stdcall*)(HKEY, LPCWSTR, PHKEY);
using RegCreateKeyAFn = LSTATUS(__stdcall*)(HKEY, LPCSTR, PHKEY);
using RegSetValueWFn = LSTATUS(__stdcall*)(HKEY, LPCWSTR, DWORD, LPCWSTR, DWORD);
using RegSetValueAFn = LSTATUS(__stdcall*)(HKEY, LPCSTR, DWORD, LPCSTR, DWORD);
using RegSetValueExWFn = LSTATUS(__stdcall*)(HKEY, LPCWSTR, DWORD, DWORD, const BYTE*, DWORD);
using RegSetValueExAFn = LSTATUS(__stdcall*)(HKEY, LPCSTR, DWORD, DWORD, const BYTE*, DWORD);
using NtQueryKeyFn = NTSTATUS(__stdcall*)(HANDLE, int, PVOID, ULONG, PULONG);
using CreateFileWFn = HANDLE(__stdcall*)(LPCWSTR, DWORD, DWORD, LPSECURITY_ATTRIBUTES, DWORD, DWORD, HANDLE);
using CreateFileAFn = HANDLE(__stdcall*)(LPCSTR, DWORD, DWORD, LPSECURITY_ATTRIBUTES, DWORD, DWORD, HANDLE);
using GetPrivateProfileStringAFn = DWORD(__stdcall*)(LPCSTR, LPCSTR, LPCSTR, LPSTR, DWORD, LPCSTR);
using GetPrivateProfileIntAFn = UINT(__stdcall*)(LPCSTR, LPCSTR, INT, LPCSTR);
using WritePrivateProfileStringAFn = BOOL(__stdcall*)(LPCSTR, LPCSTR, LPCSTR, LPCSTR);
using PackageRootFn = const wchar_t*(__stdcall*)();

PsfRegisterFn g_register = nullptr;
PsfRegisterFn g_unregister = nullptr;

RegCreateKeyExWFn g_createW = nullptr;
RegCreateKeyExAFn g_createA = nullptr;
RegOpenKeyExWFn g_openW = nullptr;
RegOpenKeyExAFn g_openA = nullptr;
RegCreateKeyWFn g_createSimpleW = nullptr;
RegCreateKeyAFn g_createSimpleA = nullptr;
RegSetValueWFn g_setValueW = nullptr;
RegSetValueAFn g_setValueA = nullptr;
RegSetValueExWFn g_setValueExW = nullptr;
RegSetValueExAFn g_setValueExA = nullptr;
CreateFileWFn g_createFileW = nullptr;
CreateFileAFn g_createFileA = nullptr;
GetPrivateProfileStringAFn g_profileStringA = nullptr;
GetPrivateProfileIntAFn g_profileIntA = nullptr;
WritePrivateProfileStringAFn g_writeProfileStringA = nullptr;
PackageRootFn g_packageRoot = nullptr;
thread_local bool g_passthrough = false;

bool EndsWithI(const wchar_t* path, const wchar_t* suffix) {
    const size_t pathLen = wcslen(path);
    const size_t suffixLen = wcslen(suffix);
    if (pathLen < suffixLen) {
        return false;
    }
    return _wcsnicmp(path + (pathLen - suffixLen), suffix, suffixLen) == 0;
}

bool ContainsSegment(const wchar_t* path, const wchar_t* segment) {
    const size_t segmentLen = wcslen(segment);
    const size_t pathLen = wcslen(path);
    for (size_t index = 0; index + segmentLen <= pathLen; ++index) {
        if (_wcsnicmp(path + index, segment, segmentLen) != 0) {
            continue;
        }
        const bool starts = index == 0 || path[index - 1] == L'\\';
        const wchar_t after = path[index + segmentLen];
        const bool ends = after == L'\0' || after == L'\\';
        if (starts && ends) {
            return true;
        }
    }
    return false;
}

bool HasTail(const wchar_t* path, const wchar_t* tailWithSlash) {
    if (EndsWithI(path, tailWithSlash)) {
        return true;
    }
    return _wcsicmp(path, tailWithSlash + 1) == 0;
}

enum class KeyClass {
    None,
    MaximumAllowed,
    ReadOnly,
};

KeyClass ClassifyPath(const wchar_t* path) {
    if (path == nullptr || path[0] == L'\0') {
        return KeyClass::None;
    }
    if (_wcsicmp(path, L"Office.SharedMemory.1") == 0 || EndsWithI(path, L"\\Office.SharedMemory.1")) {
        return KeyClass::MaximumAllowed;
    }
    // MSVM opens these with KEY_ALL_ACCESS. RegLegacyFixups does not see the
    // package HKCU path, so the open stays denied and Virtual Path Map is never read.
    if (ContainsSegment(path, L"Microsoft\\Visual Modeler") ||
        ContainsSegment(path, L"BasicScript Program Settings")) {
        return KeyClass::ReadOnly;
    }

    static const wchar_t* kMaximumAllowedTails[] = {
        L"\\WOW6432Node\\CLSID\\{000c0114-0000-0000-c000-000000000046}",
        L"\\WOW6432Node\\Interface\\{000c0114-0000-0000-c000-000000000046}",
        L"\\WOW6432Node\\Interface\\{000c0119-0000-0000-c000-000000000046}",
        L"\\WOW6432Node\\Interface\\{000c0503-0000-0000-c000-000000000046}",
        L"\\WOW6432Node\\Interface\\{000c0507-0000-0000-c000-000000000046}",
    };
    for (const wchar_t* tail : kMaximumAllowedTails) {
        if (HasTail(path, tail)) {
            return KeyClass::MaximumAllowed;
        }
    }

    static const wchar_t* kReadOnlyTails[] = {
        L"\\Licenses\\74872841-703A-11d1-A3AF-00A0C90F26FA",
        L"\\Licenses\\74872840-703A-11d1-A3AF-00A0C90F26FA",
        L"\\VBSDIDB.vbSQLDebugger\\CLSID",
        L"\\Microsoft\\Visual Component Manager",
    };
    for (const wchar_t* tail : kReadOnlyTails) {
        if (HasTail(path, tail)) {
            return KeyClass::ReadOnly;
        }
    }
    return KeyClass::None;
}

bool QueryKeyPath(HKEY key, wchar_t* buffer, DWORD bufferChars) {
    static NtQueryKeyFn query = reinterpret_cast<NtQueryKeyFn>(
        GetProcAddress(GetModuleHandleW(L"ntdll.dll"), "NtQueryKey"));
    if (query == nullptr || bufferChars < 2) {
        return false;
    }

    BYTE raw[1024];
    ULONG needed = 0;
    const NTSTATUS status = query(key, 3, raw, sizeof(raw), &needed);
    if (status < 0) {
        return false;
    }

    const ULONG nameBytes = *reinterpret_cast<ULONG*>(raw);
    const wchar_t* name = reinterpret_cast<wchar_t*>(raw + sizeof(ULONG));
    ULONG nameChars = nameBytes / sizeof(wchar_t);
    if (nameChars >= bufferChars) {
        nameChars = bufferChars - 1;
    }
    memcpy(buffer, name, nameChars * sizeof(wchar_t));
    buffer[nameChars] = L'\0';
    return true;
}

KeyClass ClassifyKey(HKEY key, const wchar_t* subKey) {
    if (subKey != nullptr) {
        const KeyClass direct = ClassifyPath(subKey);
        if (direct != KeyClass::None) {
            return direct;
        }
    }

    wchar_t parent[512];
    if (!QueryKeyPath(key, parent, 512)) {
        return KeyClass::None;
    }
    if (subKey == nullptr || subKey[0] == L'\0') {
        return ClassifyPath(parent);
    }

    wchar_t combined[700];
    const size_t parentLen = wcslen(parent);
    const size_t subLen = wcslen(subKey);
    if (parentLen + 1 + subLen >= 700) {
        return KeyClass::None;
    }
    memcpy(combined, parent, parentLen * sizeof(wchar_t));
    combined[parentLen] = L'\\';
    memcpy(combined + parentLen + 1, subKey, (subLen + 1) * sizeof(wchar_t));
    return ClassifyPath(combined);
}

REGSAM ReadAccess(REGSAM requested) {
    return KEY_READ | (requested & kWow64View);
}

bool ShouldDowngrade(HKEY key, const wchar_t* subKey, REGSAM requested) {
    constexpr REGSAM kWriteBits =
        KEY_SET_VALUE | KEY_CREATE_SUB_KEY | KEY_CREATE_LINK | DELETE | WRITE_DAC | WRITE_OWNER | kMaximumAllowed;
    const KeyClass kind = ClassifyKey(key, subKey);
    if (kind == KeyClass::MaximumAllowed) {
        return (requested & kMaximumAllowed) != 0;
    }
    if (kind == KeyClass::ReadOnly) {
        return (requested & kWriteBits) != 0;
    }
    return false;
}

bool IsMsvm() {
    static int cached = -1;
    if (cached < 0) {
        wchar_t path[MAX_PATH];
        const DWORD length = GetModuleFileNameW(nullptr, path, MAX_PATH);
        cached = length > 0 && length < MAX_PATH && EndsWithI(path, L"\\MSVM.EXE") ? 1 : 0;
    }
    return cached == 1;
}

bool IsRoseOrClsidPath(const wchar_t* path) {
    if (path == nullptr || path[0] == L'\0') {
        return false;
    }
    const wchar_t* scan = path;
    while (*scan != L'\0') {
        const wchar_t* start = scan;
        while (*scan != L'\0' && *scan != L'\\') {
            ++scan;
        }
        const size_t length = static_cast<size_t>(scan - start);
        if ((length == 5 && _wcsnicmp(start, L"CLSID", 5) == 0) ||
            (length >= 5 && _wcsnicmp(start, L"Rose.", 5) == 0)) {
            return true;
        }
        if (*scan == L'\\') {
            ++scan;
        }
    }
    return false;
}

bool CombineKeyPath(HKEY key, const wchar_t* subKey, wchar_t* combined, size_t combinedChars) {
    if (subKey != nullptr && IsRoseOrClsidPath(subKey)) {
        if (wcslen(subKey) >= combinedChars) {
            return false;
        }
        wcscpy_s(combined, combinedChars, subKey);
        return true;
    }
    wchar_t parent[512];
    if (!QueryKeyPath(key, parent, 512)) {
        return false;
    }
    if (subKey == nullptr || subKey[0] == L'\0') {
        if (wcslen(parent) >= combinedChars) {
            return false;
        }
        wcscpy_s(combined, combinedChars, parent);
        return true;
    }
    if (wcslen(parent) + 1 + wcslen(subKey) >= combinedChars) {
        return false;
    }
    wcscpy_s(combined, combinedChars, parent);
    wcscat_s(combined, combinedChars, L"\\");
    wcscat_s(combined, combinedChars, subKey);
    return true;
}

// MSVM re-registers Rose.* and those CLSID keys on every start. The package hive
// already has them, and the write is what makes MFC show the REGEDIT dialog.
bool IsModelerRegistration(HKEY key, const wchar_t* subKey) {
    if (!IsMsvm()) {
        return false;
    }
    wchar_t combined[700];
    return CombineKeyPath(key, subKey, combined, 700) && IsRoseOrClsidPath(combined);
}

LSTATUS __stdcall CreateW(HKEY key, LPCWSTR subKey, DWORD reserved, LPWSTR className, DWORD options, REGSAM sam,
    LPSECURITY_ATTRIBUTES security, PHKEY result, LPDWORD disposition) {
    if (IsModelerRegistration(key, subKey)) {
        const LSTATUS opened = g_openW(key, subKey, options, ReadAccess(sam), result);
        if (opened == ERROR_SUCCESS) {
            if (disposition != nullptr) {
                *disposition = REG_OPENED_EXISTING_KEY;
            }
            return ERROR_SUCCESS;
        }
    }
    if (ShouldDowngrade(key, subKey, sam)) {
        const REGSAM read = ReadAccess(sam);
        const LSTATUS opened = g_openW(key, subKey, options, read, result);
        if (opened == ERROR_SUCCESS) {
            if (disposition != nullptr) {
                *disposition = REG_OPENED_EXISTING_KEY;
            }
            return ERROR_SUCCESS;
        }
        return g_createW(key, subKey, reserved, className, options, read, security, result, disposition);
    }
    return g_createW(key, subKey, reserved, className, options, sam, security, result, disposition);
}

LSTATUS __stdcall OpenW(HKEY key, LPCWSTR subKey, DWORD options, REGSAM sam, PHKEY result) {
    if (ShouldDowngrade(key, subKey, sam)) {
        return g_openW(key, subKey, options, ReadAccess(sam), result);
    }
    return g_openW(key, subKey, options, sam, result);
}

LSTATUS __stdcall CreateA(HKEY key, LPCSTR subKey, DWORD reserved, LPSTR className, DWORD options, REGSAM sam,
    LPSECURITY_ATTRIBUTES security, PHKEY result, LPDWORD disposition) {
    wchar_t wide[700];
    wchar_t* wideSub = nullptr;
    if (subKey != nullptr) {
        MultiByteToWideChar(CP_ACP, 0, subKey, -1, wide, 700);
        wideSub = wide;
    }
    if (IsModelerRegistration(key, wideSub)) {
        const LSTATUS opened = g_openA(key, subKey, options, ReadAccess(sam), result);
        if (opened == ERROR_SUCCESS) {
            if (disposition != nullptr) {
                *disposition = REG_OPENED_EXISTING_KEY;
            }
            return ERROR_SUCCESS;
        }
    }
    if (ShouldDowngrade(key, wideSub, sam)) {
        const REGSAM read = ReadAccess(sam);
        const LSTATUS opened = g_openA(key, subKey, options, read, result);
        if (opened == ERROR_SUCCESS) {
            if (disposition != nullptr) {
                *disposition = REG_OPENED_EXISTING_KEY;
            }
            return ERROR_SUCCESS;
        }
        return g_createA(key, subKey, reserved, className, options, read, security, result, disposition);
    }
    return g_createA(key, subKey, reserved, className, options, sam, security, result, disposition);
}

LSTATUS __stdcall OpenA(HKEY key, LPCSTR subKey, DWORD options, REGSAM sam, PHKEY result) {
    wchar_t wide[700];
    wchar_t* wideSub = nullptr;
    if (subKey != nullptr) {
        MultiByteToWideChar(CP_ACP, 0, subKey, -1, wide, 700);
        wideSub = wide;
    }
    if (ShouldDowngrade(key, wideSub, sam)) {
        return g_openA(key, subKey, options, ReadAccess(sam), result);
    }
    return g_openA(key, subKey, options, sam, result);
}

LSTATUS __stdcall CreateSimpleW(HKEY key, LPCWSTR subKey, PHKEY result) {
    if (IsModelerRegistration(key, subKey)) {
        const LSTATUS opened = g_openW(key, subKey, 0, KEY_READ, result);
        if (opened == ERROR_SUCCESS) {
            return ERROR_SUCCESS;
        }
    }
    return g_createSimpleW(key, subKey, result);
}

LSTATUS __stdcall CreateSimpleA(HKEY key, LPCSTR subKey, PHKEY result) {
    wchar_t wide[700];
    wchar_t* wideSub = nullptr;
    if (subKey != nullptr) {
        MultiByteToWideChar(CP_ACP, 0, subKey, -1, wide, 700);
        wideSub = wide;
    }
    if (IsModelerRegistration(key, wideSub)) {
        const LSTATUS opened = g_openA(key, subKey, 0, KEY_READ, result);
        if (opened == ERROR_SUCCESS) {
            return ERROR_SUCCESS;
        }
    }
    return g_createSimpleA(key, subKey, result);
}

LSTATUS __stdcall SetValueW(HKEY key, LPCWSTR subKey, DWORD type, LPCWSTR data, DWORD cb) {
    if (IsModelerRegistration(key, subKey)) {
        return ERROR_SUCCESS;
    }
    return g_setValueW(key, subKey, type, data, cb);
}

LSTATUS __stdcall SetValueA(HKEY key, LPCSTR subKey, DWORD type, LPCSTR data, DWORD cb) {
    wchar_t wide[700];
    wchar_t* wideSub = nullptr;
    if (subKey != nullptr) {
        MultiByteToWideChar(CP_ACP, 0, subKey, -1, wide, 700);
        wideSub = wide;
    }
    if (IsModelerRegistration(key, wideSub)) {
        return ERROR_SUCCESS;
    }
    return g_setValueA(key, subKey, type, data, cb);
}

LSTATUS __stdcall SetValueExW(HKEY key, LPCWSTR name, DWORD reserved, DWORD type, const BYTE* data, DWORD cb) {
    if (IsModelerRegistration(key, nullptr)) {
        return ERROR_SUCCESS;
    }
    return g_setValueExW(key, name, reserved, type, data, cb);
}

LSTATUS __stdcall SetValueExA(HKEY key, LPCSTR name, DWORD reserved, DWORD type, const BYTE* data, DWORD cb) {
    if (IsModelerRegistration(key, nullptr)) {
        return ERROR_SUCCESS;
    }
    return g_setValueExA(key, name, reserved, type, data, cb);
}

bool IsWindowsVbAddin(const wchar_t* path) {
    return path != nullptr && EndsWithI(path, L"\\Windows\\VBADDIN.INI");
}

bool AppendPath(wchar_t* dest, size_t destChars, const wchar_t* suffix) {
    const size_t used = wcslen(dest);
    const size_t extra = wcslen(suffix);
    if (used + extra + 1 > destChars) {
        return false;
    }
    memcpy(dest + used, suffix, (extra + 1) * sizeof(wchar_t));
    return true;
}

bool EnsureVbAddinCopy(wchar_t* dest, size_t destChars) {
    const DWORD length = GetEnvironmentVariableW(L"LOCALAPPDATA", dest, static_cast<DWORD>(destChars));
    if (length == 0 || length >= destChars) {
        return false;
    }
    if (!AppendPath(dest, destChars, L"\\Microsoft")) {
        return false;
    }
    CreateDirectoryW(dest, nullptr);
    if (!AppendPath(dest, destChars, L"\\Visual Studio 6")) {
        return false;
    }
    CreateDirectoryW(dest, nullptr);
    if (!AppendPath(dest, destChars, L"\\VBAddin.INI")) {
        return false;
    }
    if (GetFileAttributesW(dest) != INVALID_FILE_ATTRIBUTES) {
        return true;
    }
    if (g_packageRoot == nullptr) {
        return false;
    }
    const wchar_t* root = g_packageRoot();
    if (root == nullptr || root[0] == L'\0') {
        return false;
    }
    wchar_t source[1024];
    if (wcslen(root) + wcslen(L"\\VFS\\Windows\\VBAddin.INI") + 1 > 1024) {
        return false;
    }
    wcscpy_s(source, root);
    wcscat_s(source, L"\\VFS\\Windows\\VBAddin.INI");
    return CopyFileW(source, dest, TRUE) != FALSE;
}

HANDLE __stdcall CreateFileWFix(LPCWSTR name, DWORD access, DWORD share, LPSECURITY_ATTRIBUTES security,
    DWORD disposition, DWORD flags, HANDLE templateFile) {
    if (!g_passthrough && IsWindowsVbAddin(name)) {
        g_passthrough = true;
        wchar_t dest[1024];
        const bool ready = EnsureVbAddinCopy(dest, 1024);
        HANDLE handle = ready
            ? g_createFileW(dest, access, share, security, disposition, flags, templateFile)
            : g_createFileW(name, access, share, security, disposition, flags, templateFile);
        g_passthrough = false;
        return handle;
    }
    return g_createFileW(name, access, share, security, disposition, flags, templateFile);
}

HANDLE __stdcall CreateFileAFix(LPCSTR name, DWORD access, DWORD share, LPSECURITY_ATTRIBUTES security,
    DWORD disposition, DWORD flags, HANDLE templateFile) {
    wchar_t wide[1024];
    if (name != nullptr) {
        MultiByteToWideChar(CP_ACP, 0, name, -1, wide, 1024);
    }
    if (!g_passthrough && name != nullptr && IsWindowsVbAddin(wide)) {
        g_passthrough = true;
        wchar_t dest[1024];
        const bool ready = EnsureVbAddinCopy(dest, 1024);
        HANDLE handle = ready
            ? g_createFileW(dest, access, share, security, disposition, flags, templateFile)
            : g_createFileA(name, access, share, security, disposition, flags, templateFile);
        g_passthrough = false;
        return handle;
    }
    return g_createFileA(name, access, share, security, disposition, flags, templateFile);
}

// The profile functions open the file inside kernel32 without CreateFile, and VB6
// names it as just "vbaddin.ini", which they resolve to the Windows folder.
// Returns the per-user copy's ANSI path in dest, or false to leave the name alone.
bool VbAddinProfilePath(LPCSTR file, char* dest, int destChars) {
    if (file == nullptr) {
        return false;
    }
    wchar_t wide[1024];
    if (MultiByteToWideChar(CP_ACP, 0, file, -1, wide, 1024) == 0) {
        return false;
    }
    if (_wcsicmp(wide, L"vbaddin.ini") != 0 && !IsWindowsVbAddin(wide)) {
        return false;
    }
    wchar_t copy[1024];
    if (!EnsureVbAddinCopy(copy, 1024)) {
        return false;
    }
    BOOL lossy = FALSE;
    return WideCharToMultiByte(CP_ACP, 0, copy, -1, dest, destChars, nullptr, &lossy) != 0 && !lossy;
}

DWORD __stdcall GetPrivateProfileStringAFix(
    LPCSTR app, LPCSTR key, LPCSTR fallback, LPSTR result, DWORD size, LPCSTR file) {
    char copy[1024];
    return g_profileStringA(app, key, fallback, result, size, VbAddinProfilePath(file, copy, 1024) ? copy : file);
}

UINT __stdcall GetPrivateProfileIntAFix(LPCSTR app, LPCSTR key, INT fallback, LPCSTR file) {
    char copy[1024];
    return g_profileIntA(app, key, fallback, VbAddinProfilePath(file, copy, 1024) ? copy : file);
}

BOOL __stdcall WritePrivateProfileStringAFix(LPCSTR app, LPCSTR key, LPCSTR value, LPCSTR file) {
    char copy[1024];
    return g_writeProfileStringA(app, key, value, VbAddinProfilePath(file, copy, 1024) ? copy : file);
}

DWORD Attach(void** target, void* detour) {
    return g_register(target, detour);
}

void Detach(void** target, void* detour) {
    if (g_unregister != nullptr && *target != nullptr) {
        g_unregister(target, detour);
    }
}

}  // namespace

extern "C" __declspec(dllexport) int __stdcall PSFInitialize() {
    HMODULE runtime = GetModuleHandleW(L"PsfRuntime32.dll");
    if (runtime == nullptr) {
        return ERROR_MOD_NOT_FOUND;
    }
    g_register = reinterpret_cast<PsfRegisterFn>(GetProcAddress(runtime, "_PSFRegister@8"));
    g_unregister = reinterpret_cast<PsfRegisterFn>(GetProcAddress(runtime, "_PSFUnregister@8"));
    g_packageRoot = reinterpret_cast<PackageRootFn>(GetProcAddress(runtime, "_PSFQueryPackageRootPath@0"));
    if (g_register == nullptr) {
        return ERROR_PROC_NOT_FOUND;
    }

    HMODULE advapi = GetModuleHandleW(L"advapi32.dll");
    if (advapi == nullptr) {
        advapi = LoadLibraryW(L"advapi32.dll");
    }
    if (advapi == nullptr) {
        return ERROR_MOD_NOT_FOUND;
    }

    g_createW = reinterpret_cast<RegCreateKeyExWFn>(GetProcAddress(advapi, "RegCreateKeyExW"));
    g_createA = reinterpret_cast<RegCreateKeyExAFn>(GetProcAddress(advapi, "RegCreateKeyExA"));
    g_openW = reinterpret_cast<RegOpenKeyExWFn>(GetProcAddress(advapi, "RegOpenKeyExW"));
    g_openA = reinterpret_cast<RegOpenKeyExAFn>(GetProcAddress(advapi, "RegOpenKeyExA"));
    g_createSimpleW = reinterpret_cast<RegCreateKeyWFn>(GetProcAddress(advapi, "RegCreateKeyW"));
    g_createSimpleA = reinterpret_cast<RegCreateKeyAFn>(GetProcAddress(advapi, "RegCreateKeyA"));
    g_setValueW = reinterpret_cast<RegSetValueWFn>(GetProcAddress(advapi, "RegSetValueW"));
    g_setValueA = reinterpret_cast<RegSetValueAFn>(GetProcAddress(advapi, "RegSetValueA"));
    g_setValueExW = reinterpret_cast<RegSetValueExWFn>(GetProcAddress(advapi, "RegSetValueExW"));
    g_setValueExA = reinterpret_cast<RegSetValueExAFn>(GetProcAddress(advapi, "RegSetValueExA"));
    HMODULE kernel = GetModuleHandleW(L"kernel32.dll");
    if (kernel == nullptr) {
        return ERROR_MOD_NOT_FOUND;
    }
    g_createFileW = reinterpret_cast<CreateFileWFn>(GetProcAddress(kernel, "CreateFileW"));
    g_createFileA = reinterpret_cast<CreateFileAFn>(GetProcAddress(kernel, "CreateFileA"));
    g_profileStringA = reinterpret_cast<GetPrivateProfileStringAFn>(GetProcAddress(kernel, "GetPrivateProfileStringA"));
    g_profileIntA = reinterpret_cast<GetPrivateProfileIntAFn>(GetProcAddress(kernel, "GetPrivateProfileIntA"));
    g_writeProfileStringA =
        reinterpret_cast<WritePrivateProfileStringAFn>(GetProcAddress(kernel, "WritePrivateProfileStringA"));
    if (g_createW == nullptr || g_createA == nullptr || g_openW == nullptr || g_openA == nullptr ||
        g_createSimpleW == nullptr || g_createSimpleA == nullptr || g_setValueW == nullptr || g_setValueA == nullptr ||
        g_setValueExW == nullptr || g_setValueExA == nullptr ||
        g_createFileW == nullptr || g_createFileA == nullptr || g_profileStringA == nullptr ||
        g_profileIntA == nullptr || g_writeProfileStringA == nullptr) {
        return ERROR_PROC_NOT_FOUND;
    }

    DWORD status = Attach(reinterpret_cast<void**>(&g_createW), reinterpret_cast<void*>(CreateW));
    if (status != ERROR_SUCCESS) return status;
    status = Attach(reinterpret_cast<void**>(&g_createA), reinterpret_cast<void*>(CreateA));
    if (status != ERROR_SUCCESS) return status;
    status = Attach(reinterpret_cast<void**>(&g_openW), reinterpret_cast<void*>(OpenW));
    if (status != ERROR_SUCCESS) return status;
    status = Attach(reinterpret_cast<void**>(&g_openA), reinterpret_cast<void*>(OpenA));
    if (status != ERROR_SUCCESS) return status;
    status = Attach(reinterpret_cast<void**>(&g_createSimpleW), reinterpret_cast<void*>(CreateSimpleW));
    if (status != ERROR_SUCCESS) return status;
    status = Attach(reinterpret_cast<void**>(&g_createSimpleA), reinterpret_cast<void*>(CreateSimpleA));
    if (status != ERROR_SUCCESS) return status;
    status = Attach(reinterpret_cast<void**>(&g_setValueW), reinterpret_cast<void*>(SetValueW));
    if (status != ERROR_SUCCESS) return status;
    status = Attach(reinterpret_cast<void**>(&g_setValueA), reinterpret_cast<void*>(SetValueA));
    if (status != ERROR_SUCCESS) return status;
    status = Attach(reinterpret_cast<void**>(&g_setValueExW), reinterpret_cast<void*>(SetValueExW));
    if (status != ERROR_SUCCESS) return status;
    status = Attach(reinterpret_cast<void**>(&g_setValueExA), reinterpret_cast<void*>(SetValueExA));
    if (status != ERROR_SUCCESS) return status;
    status = Attach(reinterpret_cast<void**>(&g_createFileW), reinterpret_cast<void*>(CreateFileWFix));
    if (status != ERROR_SUCCESS) return status;
    status = Attach(reinterpret_cast<void**>(&g_createFileA), reinterpret_cast<void*>(CreateFileAFix));
    if (status != ERROR_SUCCESS) return status;
    status = Attach(reinterpret_cast<void**>(&g_profileStringA), reinterpret_cast<void*>(GetPrivateProfileStringAFix));
    if (status != ERROR_SUCCESS) return status;
    status = Attach(reinterpret_cast<void**>(&g_profileIntA), reinterpret_cast<void*>(GetPrivateProfileIntAFix));
    if (status != ERROR_SUCCESS) return status;
    return Attach(
        reinterpret_cast<void**>(&g_writeProfileStringA), reinterpret_cast<void*>(WritePrivateProfileStringAFix));
}

extern "C" __declspec(dllexport) int __stdcall PSFUninitialize() {
    Detach(reinterpret_cast<void**>(&g_writeProfileStringA), reinterpret_cast<void*>(WritePrivateProfileStringAFix));
    Detach(reinterpret_cast<void**>(&g_profileIntA), reinterpret_cast<void*>(GetPrivateProfileIntAFix));
    Detach(reinterpret_cast<void**>(&g_profileStringA), reinterpret_cast<void*>(GetPrivateProfileStringAFix));
    Detach(reinterpret_cast<void**>(&g_createFileA), reinterpret_cast<void*>(CreateFileAFix));
    Detach(reinterpret_cast<void**>(&g_createFileW), reinterpret_cast<void*>(CreateFileWFix));
    Detach(reinterpret_cast<void**>(&g_setValueExA), reinterpret_cast<void*>(SetValueExA));
    Detach(reinterpret_cast<void**>(&g_setValueExW), reinterpret_cast<void*>(SetValueExW));
    Detach(reinterpret_cast<void**>(&g_setValueA), reinterpret_cast<void*>(SetValueA));
    Detach(reinterpret_cast<void**>(&g_setValueW), reinterpret_cast<void*>(SetValueW));
    Detach(reinterpret_cast<void**>(&g_createSimpleA), reinterpret_cast<void*>(CreateSimpleA));
    Detach(reinterpret_cast<void**>(&g_createSimpleW), reinterpret_cast<void*>(CreateSimpleW));
    Detach(reinterpret_cast<void**>(&g_openA), reinterpret_cast<void*>(OpenA));
    Detach(reinterpret_cast<void**>(&g_openW), reinterpret_cast<void*>(OpenW));
    Detach(reinterpret_cast<void**>(&g_createA), reinterpret_cast<void*>(CreateA));
    Detach(reinterpret_cast<void**>(&g_createW), reinterpret_cast<void*>(CreateW));
    return ERROR_SUCCESS;
}

#ifdef _M_IX86
#pragma comment(linker, "/EXPORT:PSFInitialize=_PSFInitialize@0")
#pragma comment(linker, "/EXPORT:PSFUninitialize=_PSFUninitialize@0")
#endif

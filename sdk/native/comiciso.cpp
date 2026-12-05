#define COMICISO_BUILD
#include "comiciso.h"
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <cstdio>
#include <mutex>
#include <string>
#include <vector>

namespace {
bool ensure_skia(ciso_error* error) noexcept {
    static std::once_flag once;
    static DWORD failure = ERROR_SUCCESS;
    try {
        std::call_once(once, [] {
            HMODULE module = nullptr;
            if (!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
                reinterpret_cast<LPCWSTR>(&ciso_open), &module)) { failure = GetLastError(); return; }
            std::vector<wchar_t> path(32768);
            const DWORD count = GetModuleFileNameW(module, path.data(), static_cast<DWORD>(path.size()));
            if (!count || count >= path.size()) { failure = ERROR_BAD_PATHNAME; return; }
            std::wstring name(path.data(), count);
            name.resize(name.find_last_of(L"\\/") + 1);
            name += L"libSkiaSharp.dll";
            // Resolve relative to the SDK, never the current directory or a host's
            // executable location. Keep loaded for the native engine lifetime.
            if (!LoadLibraryExW(name.c_str(), nullptr, LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_DEFAULT_DIRS))
                failure = GetLastError();
        });
    } catch (...) { failure = ERROR_NOT_ENOUGH_MEMORY; }
    if (failure != ERROR_SUCCESS && error) {
        *error = {};
        std::snprintf(error->message, sizeof(error->message), "Cannot load the SDK's libSkiaSharp.dll (Windows error %lu).", failure);
    }
    return failure == ERROR_SUCCESS;
}
}

// The C++ ABI forwards to the same renderer as the desktop applications,
// compiled ahead of time into a self-contained native library. No CLR install.
extern "C" {
__declspec(dllimport) ciso_status CISO_CALL ciso_engine_open(const char*, ciso_handle*, ciso_error*);
__declspec(dllimport) ciso_status CISO_CALL ciso_engine_read(ciso_handle, char*, uint64_t, uint64_t*, ciso_error*);
__declspec(dllimport) ciso_status CISO_CALL ciso_engine_render(ciso_handle, uint32_t, const char*, uint32_t, uint32_t, uint8_t*, uint64_t, uint64_t*, ciso_error*);
__declspec(dllimport) ciso_status CISO_CALL ciso_engine_close(ciso_handle, ciso_error*);

ciso_status CISO_CALL ciso_open(const char* p, ciso_handle* h, ciso_error* e) {
    if (!ensure_skia(e)) { if (h) *h = 0; return CISO_RENDER_ERROR; }
    return ciso_engine_open(p,h,e);
}
ciso_status CISO_CALL ciso_read(ciso_handle h, char* b, uint64_t c, uint64_t* n, ciso_error* e) { return ciso_engine_read(h,b,c,n,e); }
ciso_status CISO_CALL ciso_render(ciso_handle h, uint32_t p, const char* l, uint32_t w, uint32_t t, uint8_t* b, uint64_t c, uint64_t* n, ciso_error* e) { return ciso_engine_render(h,p,l,w,t,b,c,n,e); }
ciso_status CISO_CALL ciso_close(ciso_handle h, ciso_error* e) { return ciso_engine_close(h,e); }
}

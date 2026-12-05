#ifndef COMICISO_H
#define COMICISO_H
#include <stdint.h>
#ifdef _WIN32
# ifdef COMICISO_BUILD
#  define CISO_API __declspec(dllexport)
# else
#  define CISO_API __declspec(dllimport)
# endif
# define CISO_CALL __cdecl
#else
# define CISO_API
# define CISO_CALL
#endif
#ifdef __cplusplus
extern "C" {
#endif
typedef uint64_t ciso_handle;
typedef int32_t ciso_status;
enum {
    CISO_OK = 0, CISO_BUFFER_TOO_SMALL = 1,
    CISO_INVALID_ARGUMENT = -1, CISO_INVALID_HANDLE = -2,
    CISO_INVALID_ARCHIVE = -3, CISO_IO_ERROR = -4,
    CISO_PAGE_NOT_FOUND = -5, CISO_LANGUAGE_NOT_FOUND = -6,
    CISO_RENDER_ERROR = -7, CISO_INTERNAL_ERROR = -8
};
/* Optional caller-owned UTF-8 diagnostic. Never contains allocated memory. */
typedef struct ciso_error { char message[512]; } ciso_error;
/* Paths and languages are UTF-8; handles are opaque and valid until close. */
CISO_API ciso_status CISO_CALL ciso_open(const char* path_utf8, ciso_handle* handle, ciso_error* error);
/* Read UTF-8 JSON metadata. required includes the trailing NUL. Query with NULL,0. */
CISO_API ciso_status CISO_CALL ciso_read(ciso_handle handle, char* json_utf8, uint64_t capacity, uint64_t* required, ciso_error* error);
/* page_number is 1-based in manifest order. NULL/empty language uses defaultLanguage.
   width/height are pixels: both >0 = exact canvas, white letterbox preserving aspect;
   one zero = derive from aspect ratio; both zero = logical page dimensions.
   Output is a complete 24-bit BGR bottom-up BMP file in caller-owned memory.
   Query required size using NULL,0. No disk writes. No allocation/free ABI needed. */
CISO_API ciso_status CISO_CALL ciso_render(ciso_handle handle, uint32_t page_number,
    const char* language_utf8, uint32_t width, uint32_t height,
    uint8_t* bmp, uint64_t capacity, uint64_t* required, ciso_error* error);
CISO_API ciso_status CISO_CALL ciso_close(ciso_handle handle, ciso_error* error);
#ifdef __cplusplus
}
#endif
#endif

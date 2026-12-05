#include "comiciso.h"
#include <fstream>
#include <iostream>
#include <vector>

int main(int argc, char** argv) {
    if (argc < 3) { std::cerr << "Usage: render comic.ciso page.bmp [language]\n"; return 2; }
    ciso_handle comic = 0;
    ciso_error error{};
    if (ciso_open(argv[1], &comic, &error) != CISO_OK) { std::cerr << error.message; return 1; }
    struct Close { ciso_handle handle; ~Close() { ciso_close(handle, nullptr); } } close{comic};
    uint64_t size = 0;
    if (ciso_read(comic, nullptr, 0, &size, &error) != CISO_BUFFER_TOO_SMALL) { std::cerr << error.message; return 1; }
    std::vector<char> metadata(static_cast<size_t>(size));
    if (ciso_read(comic, metadata.data(), metadata.size(), &size, &error) != CISO_OK) { std::cerr << error.message; return 1; }
    std::cout << metadata.data() << '\n';
    const char* language = argc > 3 ? argv[3] : nullptr;
    // Page 1 at 1200 px width; height follows the logical page aspect ratio.
    if (ciso_render(comic, 1, language, 1200, 0, nullptr, 0, &size, &error) != CISO_BUFFER_TOO_SMALL) { std::cerr << error.message; return 1; }
    std::vector<uint8_t> bmp(static_cast<size_t>(size));
    if (ciso_render(comic, 1, language, 1200, 0, bmp.data(), bmp.size(), &size, &error) != CISO_OK) { std::cerr << error.message; return 1; }
    // Only this example chooses to save: the DLL itself never writes to disk.
    std::ofstream output(argv[2], std::ios::binary);
    output.write(reinterpret_cast<const char*>(bmp.data()), static_cast<std::streamsize>(size));
    return output ? 0 : 1;
}

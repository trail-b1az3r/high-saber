// Pictures packed for PC graphics cards -> plain points, for devices that can't read them. Built with build.sh.
void *memcpy(void *to, const void *from, __SIZE_TYPE__ n) { char *t = to; const char *f = from; while (n--) *t++ = *f++; return to; }
void *memset(void *to, int v, __SIZE_TYPE__ n) { char *t = to; while (n--) *t++ = (char)v; return to; }
#define BCDEC_IMPLEMENTATION
#define BCDEC_STATIC
#include "bcdec.h"

extern unsigned char __heap_base;
__attribute__((export_name("start"))) unsigned char *start(void) { return (unsigned char *)(((unsigned)&__heap_base + 15) & ~15u); }

// kind: 1 to 7 as in BC1 to BC7, 16 for BC6H with signs. Gives RGBA with 8 bits each, or half floats for BC6H.
__attribute__((export_name("unpack"))) void unpack(int kind, const unsigned char *from, unsigned char *to, int width, int height) {
    int six = kind == 6 || kind == 16, size = kind == 1 || kind == 4 ? 8 : 16;
    for (int by = 0; by < height; by += 4)
        for (int bx = 0; bx < width; bx += 4, from += size) {
            unsigned char points[64];
            unsigned short halves[48];
            if (kind == 1) bcdec_bc1(from, points, 16);
            else if (kind == 2) bcdec_bc2(from, points, 16);
            else if (kind == 3) bcdec_bc3(from, points, 16);
            else if (kind == 4) bcdec_bc4(from, points, 4);
            else if (kind == 5) bcdec_bc5(from, points, 8);
            else if (kind == 7) bcdec_bc7(from, points, 16);
            else bcdec_bc6h_half(from, halves, 12, kind == 16);
            for (int y = 0; y < 4 && by + y < height; y++)
                for (int x = 0; x < 4 && bx + x < width; x++) {
                    int i = y * 4 + x, at = (by + y) * width + bx + x;
                    if (six) {
                        unsigned short *out = (unsigned short *)to + at * 4;
                        for (int c = 0; c < 3; c++) out[c] = halves[i * 3 + c];
                        out[3] = 0x3C00;
                    } else {
                        unsigned char *out = to + at * 4;
                        if (kind == 4) { out[0] = points[i]; out[1] = out[2] = 0; out[3] = 255; }
                        else if (kind == 5) { out[0] = points[i * 2]; out[1] = points[i * 2 + 1]; out[2] = 0; out[3] = 255; }
                        else for (int c = 0; c < 4; c++) out[c] = points[i * 4 + c];
                    }
                }
        }
}

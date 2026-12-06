#define BCDEC_STATIC
#define BCDEC_IMPLEMENTATION
#include "bcdec.h"
typedef unsigned char uint8_t;

int _fltused;

__declspec(dllexport) void decode_bc(int format, const uint8_t *source, uint8_t *pixels, int width, int height) {
    uint8_t block[64], channels[32];
    float hdr[48];
    int size = format == 1 || format == 4 ? 8 : 16;
    for (int y = 0; y < height; y += 4) {
        for (int x = 0; x < width; x += 4, source += size) {
            switch (format) {
                case 1: bcdec_bc1(source, block, 16); break;
                case 2: bcdec_bc2(source, block, 16); break;
                case 3: bcdec_bc3(source, block, 16); break;
                case 4: bcdec_bc4(source, channels, 4); break;
                case 5: bcdec_bc5(source, channels, 8); break;
                case 6: bcdec_bc6h_float(source, hdr, 12, 0); break;
                case 8: bcdec_bc6h_float(source, hdr, 12, 1); break;
                case 7: bcdec_bc7(source, block, 16); break;
            }
            for (int j = 0; j < 4 && y + j < height; j++) {
                for (int i = 0; i < 4 && x + i < width; i++) {
                    int p = j * 4 + i;
                    uint8_t *out = pixels + ((y + j) * width + x + i) * 4;
                    if (format == 4) {
                        out[0] = out[1] = out[2] = channels[p]; out[3] = 255;
                    } else if (format == 5) {
                        out[0] = channels[p * 2]; out[1] = channels[p * 2 + 1]; out[2] = 0; out[3] = 255;
                    } else if (format == 6 || format == 8) {
                        for (int c = 0; c < 3; c++) {
                            float value = hdr[p * 3 + c];
                            out[c] = value >= 1 ? 255 : value > 0 ? (uint8_t)(value * 255 + 0.5f) : 0;
                        }
                        out[3] = 255;
                    } else {
                        for (int c = 0; c < 4; c++) out[c] = block[p * 4 + c];
                    }
                }
            }
        }
    }
}

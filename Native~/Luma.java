package com.iacolyte.uniqrscanner.quest;

import java.nio.ByteBuffer;

final class Luma {
    static void copy(ByteBuffer src, int stride, int w, int h, ByteBuffer dst) {
        int base = src.position();
        if (stride < w || src.remaining() < (h - 1) * stride + w)
            throw new IllegalArgumentException("Invalid Y plane");
        dst.clear();
        if (stride == w) {
            src.limit(base + w * h);
            dst.put(src);
        } else {
            for (int y = 0; y < h; y++) {
                int row = base + y * stride;
                src.limit(row + w);
                src.position(row);
                dst.put(src);
            }
        }
        dst.flip();
    }
}


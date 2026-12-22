#!/bin/sh
# Makes unpack.wasm for HyperViewer. Needs clang and wasm-ld.
cd "$(dirname "$0")" || exit 1
exec clang --target=wasm32 -O3 -ffreestanding -fno-builtin -nostdlib -Wl,--no-entry -Wl,--strip-all -Wl,-z,stack-size=65536 -o ../../HighSaber.Server/wwwroot/hyperviewer/bcdec/unpack.wasm unpack.c

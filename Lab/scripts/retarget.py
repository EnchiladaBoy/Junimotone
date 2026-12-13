#!/usr/bin/env python3
"""
Let the game's program files load on an ARM computer. The game and SMAPI are built for 64-bit Intel only:
their code is ordinary .NET code that runs anywhere, but each file is stamped "x64" and the ARM runtime
refuses it unread. This changes that stamp to ARM64 (two bytes per file) and nothing else. Files that hold
real Intel machine code (SDL2.dll, steam_api64.dll and so on) have no .NET part and are left alone.
Usage: retarget.py <lab game folder>
"""
import glob
import os
import struct
import sys

X64, ARM64 = 0x8664, 0xAA64
folder = sys.argv[1]
changed = 0
for pattern in ('*.dll', 'smapi-internal/*.dll', 'Mods/*/*.dll'):
    for path in glob.glob(os.path.join(folder, pattern)):
        with open(path, 'r+b') as f:
            head = f.read(1024)
            if head[:2] != b'MZ':
                continue
            pe = struct.unpack_from('<I', head, 0x3c)[0]
            if head[pe:pe + 4] != b'PE\0\0' or struct.unpack_from('<H', head, pe + 4)[0] != X64:
                continue
            # The .NET header's entry (number 14) in the list of data directories: empty in a native file.
            pe32plus = struct.unpack_from('<H', head, pe + 24)[0] == 0x20b
            dotnet = struct.unpack_from('<II', head, pe + 24 + (112 if pe32plus else 96) + 14 * 8)
            if dotnet[0] == 0:
                continue
            f.seek(pe + 4)
            f.write(struct.pack('<H', ARM64))
            changed += 1
print(f'{changed} program files restamped for ARM')

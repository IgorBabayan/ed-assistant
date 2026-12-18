#!/usr/bin/env python3
"""Fails unless every given .NET assembly is ReadyToRun (compiled ahead of time by `dotnet publish`).

    check-readytorun.py <assembly.dll>...

Release publishes set PublishReadyToRun (see ED.Assistant.csproj), so the app starts from native code
instead of JIT-compiling itself on every start. Nothing else fails when that is lost (a renamed property,
a changed publish command): the app only starts slower. So the release build checks the published files.

A ReadyToRun image is a normal managed PE file whose CLR header has a ManagedNativeHeader directory that
points at a READYTORUN header (signature "RTR").
"""
import struct
import sys

CLR_DIRECTORY = 14              # IMAGE_DIRECTORY_ENTRY_COM_DESCRIPTOR
MANAGED_NATIVE_HEADER = 64      # offset of that directory in IMAGE_COR20_HEADER
READYTORUN_SIGNATURE = b"RTR\0"


def is_ready_to_run(path: str) -> bool:
    with open(path, "rb") as file:
        data = file.read()

    try:
        if data[:2] != b"MZ":
            return False
        pe = struct.unpack_from("<I", data, 0x3C)[0]
        if data[pe:pe + 4] != b"PE\0\0":
            return False

        section_count, optional_size = struct.unpack_from("<H", data, pe + 6)[0], struct.unpack_from("<H", data, pe + 20)[0]
        optional = pe + 24
        magic = struct.unpack_from("<H", data, optional)[0]
        directories = optional + {0x10B: 96, 0x20B: 112}[magic]     # PE32 / PE32+

        sections = []
        for index in range(section_count):
            entry = optional + optional_size + index * 40
            virtual_size, virtual_address, raw_size, raw_offset = struct.unpack_from("<IIII", data, entry + 8)
            sections.append((virtual_address, max(virtual_size, raw_size), raw_offset))

        def offset(rva: int) -> int:
            for virtual_address, size, raw_offset in sections:
                if virtual_address <= rva < virtual_address + size:
                    return rva - virtual_address + raw_offset
            raise ValueError(f"RVA {rva:#x} is outside every section")

        clr_rva, clr_size = struct.unpack_from("<II", data, directories + CLR_DIRECTORY * 8)
        if clr_rva == 0 or clr_size == 0:
            return False            # not a managed assembly

        native_rva, native_size = struct.unpack_from("<II", data, offset(clr_rva) + MANAGED_NATIVE_HEADER)
        if native_rva == 0 or native_size == 0:
            return False            # IL only

        start = offset(native_rva)
        return data[start:start + 4] == READYTORUN_SIGNATURE
    except (struct.error, KeyError, ValueError):
        return False                # truncated or not a PE file


def main() -> int:
    if len(sys.argv) < 2:
        print(__doc__, file=sys.stderr)
        return 2

    failed = 0
    for path in sys.argv[1:]:
        if is_ready_to_run(path):
            print(f"ReadyToRun: {path}")
        else:
            print(f"::error::{path} is not ReadyToRun: it would be JIT-compiled on every start "
                  f"(PublishReadyToRun in ED.Assistant.csproj)")
            failed = 1
    return failed


if __name__ == "__main__":
    sys.exit(main())

"""Replay OCV1 through both Mach-O slices. This tests arithmetic, not dyld or Metal."""
from pathlib import Path
from struct import Struct, pack, unpack_from
import sys

from unicorn import Uc, UC_ARCH_ARM64, UC_ARCH_X86, UC_MODE_ARM, UC_MODE_64
from unicorn import UC_PROT_READ, UC_PROT_WRITE, UC_PROT_EXEC
from unicorn import arm64_const as arm, x86_const as x86


def check(ok, message):
    if not ok:
        raise ValueError(message)


def slice_for(fat, cpu):
    magic, count = unpack_from(">II", fat)
    check(magic == 0xCAFEBABE and count == 2, "Expected a two-slice universal library")
    for index in range(count):
        kind, _, start, size, _ = unpack_from(">5I", fat, 8 + 20*index)
        if kind == cpu:
            return fat[start:start + size]
    raise ValueError("Missing CPU architecture")


def exports(blob):
    magic, _, _, kind, commands = unpack_from("<5I", blob)
    check(magic == 0xFEEDFACF and kind == 6, "Expected a 64-bit dylib")
    pos = 32
    for _ in range(commands):
        command, length = unpack_from("<II", blob, pos)
        if command == 2:  # LC_SYMTAB
            symbols, count, strings, _ = unpack_from("<4I", blob, pos+8)
            for i in range(count):
                off, typ, _, _, value = unpack_from("<IBBHQ", blob, symbols + i*16)
                if typ == 0x0f:
                    yield blob[strings+off:].split(b"\0", 1)[0], value
        pos += length


def f32(value):
    return unpack_from("<f", pack("<f", value))[0]


def rotation_plane(q):
    x, y, z, w = q
    def twice(a, b):
        return f32(a * (b + b))
    wy = twice(w, y)
    xz = twice(x, z)
    return pack("<6d", 1.0 - (twice(y, y) + twice(z, z)), twice(x, y) - twice(w, z), xz + wy,
                xz - wy, twice(y, z) + twice(w, x), 1.0 - (twice(x, x) + twice(y, y)))


def replay(blob, apple_arm, captures):
    vm = Uc(UC_ARCH_ARM64, UC_MODE_ARM) if apple_arm else Uc(UC_ARCH_X86, UC_MODE_64)
    base, stop, stack, data = 0x100000, 0x180000, 0x200000, 0x300000
    code = dict(exports(blob))[b"_koe_project_occlusion_cube"]
    # The leaf kernel uses PC-relative references. Map the original __TEXT
    # and supply one private runtime guard object in the adjacent GOT page.
    page = 0x4000 if apple_arm else 0x2000
    vm.mem_map(base, page, UC_PROT_READ | UC_PROT_EXEC)
    vm.mem_write(base, blob[:page])
    vm.mem_map(base + page, page, UC_PROT_READ)
    vm.mem_map(stack, 0x10000, UC_PROT_READ | UC_PROT_WRITE)
    vm.mem_map(data, 0x1000, UC_PROT_READ | UC_PROT_WRITE)
    vm.mem_write(base + page, pack("<Q", data + 0xb00))
    vm.mem_write(data + 0xb00, b"fixture!")
    vm.mem_map(stop, 4096, UC_PROT_READ | UC_PROT_EXEC)
    args = [data + i*256 for i in range(7)]
    if not apple_arm:
        vm.reg_write(x86.UC_X86_REG_MXCSR, 0x1f80)
    for index, (matrix, axis, rotation, corners, extent, points, dots) in enumerate(captures):
        for addr, value in zip(args, (matrix, axis, rotation_plane(unpack_from("<4f", rotation)), corners)):
            vm.mem_write(addr, value)
        for addr in args[4:]:
            vm.mem_write(addr, bytes([0xa5])*128)
        sp = stack + 0xf000
        if apple_arm:
            vm.reg_write(arm.UC_ARM64_REG_SP, sp)
            vm.reg_write(arm.UC_ARM64_REG_LR, stop)
            regs = [arm.UC_ARM64_REG_X0 + i for i in range(7)]
            result, pc = arm.UC_ARM64_REG_X0, arm.UC_ARM64_REG_PC
        else:
            vm.reg_write(x86.UC_X86_REG_RSP, sp - 8)
            vm.mem_write(sp - 8, pack("<QQ", stop, args[6]))
            regs = [x86.UC_X86_REG_RDI, x86.UC_X86_REG_RSI, x86.UC_X86_REG_RDX,
                    x86.UC_X86_REG_RCX, x86.UC_X86_REG_R8, x86.UC_X86_REG_R9]
            result, pc = x86.UC_X86_REG_EAX, x86.UC_X86_REG_RIP
        for reg, value in zip(regs, args):
            vm.reg_write(reg, value)
        vm.emu_start(base + code, stop, count=5000)
        check(vm.reg_read(pc) == stop and vm.reg_read(result) == 1, f"failed return at {index}")
        for addr, expected in zip(args[4:], (points, dots, extent)):
            check(vm.mem_read(addr, len(expected)) == expected, f"mismatch in record {index} at {addr:#x}")


if __name__ == "__main__":
    library, source = [Path(arg).read_bytes() for arg in sys.argv[1:]]
    check(source[:4] == b"OCV1" and len(source) > 4, "Invalid projection capture")
    records = list(Struct("<64s12s16s96s32s96s32s").iter_unpack(source[4:]))
    for cpu, name in [(0x01000007, "x86_64"), (0x0100000c, "arm64")]:
        replay(slice_for(library, cpu), name == "arm64", records)
        print(f"PASS: Mach-O {name} {len(records)} records")

# SPDX-License-Identifier: MIT
"""Camera-relative, world-space geometric slope for EVE GBufferWetEffect (D3D11)."""
import re

SHADER_NAME = "EVE/GBufferWetEffect"
CAMERA_RAY = """mul r1.xyz, r0.yzwy, r0.xxxx
mad r0.xyz, r0.xxxx, r0.yzwy, cb1[4].xyzx
mul r2.xyz, r0.yyyy, cb0[21].xyzx
mad r0.xyw, cb0[20].xyxz, r0.xxxx, r2.xyxz
mad r0.xyz, cb0[22].xyzx, r0.zzzz, r0.xywx
add r0.xyz, r0.xyzx, cb0[23].xyzx
dp3 r0.w, r0.xyzx, r0.xyzx
sqrt r0.w, r0.w"""
LAYOUTS = {9:"r2.yzwy",10:"r5.xyzx"}


def transform(assembly):
    lines = [line.strip() for line in assembly.splitlines()]
    code = "\n".join(lines)
    temps = re.findall(r"^dcl_temps (\d+)$", code, re.M)
    if len(temps) != 1 or int(temps[0]) not in LAYOUTS or lines.count("ps_4_0") != 1:
        raise ValueError("Unsupported wet pass")
    first = int(temps[0])
    slope = f"dp3 r0.z, {LAYOUTS[first]}, cb0[0].xyzx"
    if code.count(CAMERA_RAY) != 1 or lines.count(slope) != 1 or lines.count("add r0.z, r0.z, l(-0.985000)") != 1:
        raise ValueError("Unexpected reconstruction, normal or material threshold")
    at = lines.index(CAMERA_RAY.splitlines()[0])
    end = lines.index(slope)
    if not at < end < lines.index("add r0.z, r0.z, l(-0.985000)"):
        raise ValueError("Unexpected order")
    if any(p.startswith(("if_", "else", "loop", "ret")) for p in lines[:at]):
        raise ValueError("Potentially divergent derivative")
    # The same world ray feeds r1 and r0. Only r0 receives camera translation
    # and the world-to-planet transform. Keep r0 for EVE's own weather lookup.
    dx,dy,n = ("r"+str(first+t) for t in range(3))
    lines[lines.index("dcl_temps "+str(first))]="dcl_temps "+str(first+3)
    lines.insert(end+1, f"min r0.z, r0.z, |{dx}.w|")
    lines[at+1:at+1] = [
        f"deriv_rtx {dx}.xyz, r1.xyzx",
        f"deriv_rty {dy}.xyz, r1.xyzx",
        f"mul {n}.xyz, {dx}.yzxy, {dy}.zxyz",
        f"mad {n}.xyz, -{dx}.zxyz, {dy}.yzxy, {n}.xyzx",
        f"dp3 {dx}.w, {n}.xyzx, {n}.xyzx",
        f"max {dx}.w, {dx}.w, l(0.00000000000000000001)",
        f"rsq {dx}.w, {dx}.w",
        f"mul {n}.xyz, {n}.xyzx, {dx}.wwww",
        f"dp3 {dx}.w, {n}.xyzx, cb0[0].xyzx"
    ]
    return "\n".join(lines)+"\n"

// SPDX-License-Identifier: MIT
#pragma once

#include <string>
#include <string_view>

namespace koe
{
using DigestMatches = bool (*)(std::string_view, std::string_view);
inline constexpr std::string_view CameraUniform = "uniform \tvec3 _WorldSpaceCameraPos;\n";

inline constexpr std::size_t wetShort = 14572, wetLong = 14786;

inline bool PatchWetSurface(std::string& source, DigestMatches matches)
{
    constexpr std::string_view reconstruct = "    u_xlat0.xyz = u_xlat0.xyz / u_xlat0.www;\n";
    const auto start = source.find(CameraUniform);
    const auto end = source.rfind("\n}\n");
    if (start == source.npos || end == source.npos || end < start) return false;
    const auto body = std::string_view(source).substr(start, end + 3 - start);
    std::string_view slope, cap;
    if (body.size() == wetLong && matches(body, "230b708df827c2f6d6f96dc4e7b37ba416b06763b8f3e3b76b82631d35101d22"))
    {
        slope = "    u_xlat22.x = dot(u_xlat11.xyz, upVector.xyz);\n";
        cap = "    u_xlat22.x = min(u_xlat22.x, koeGeometricSlope);\n";
    }
    else if (body.size() == wetShort && matches(body, "44045f5dad2457e17b1d00731b84abc361a8440215407be50c866b2c9c1cfc1b"))
    {
        slope = "    u_xlat11.x = dot(u_xlat10.xyz, upVector.xyz);\n";
        cap = "    u_xlat11.x = min(u_xlat11.x, koeGeometricSlope);\n";
    }
    else return false;

    const auto position = source.find(reconstruct, start);
    const auto clamp = source.find(slope, position == source.npos ? start : position);
    if (position == source.npos || clamp == source.npos || clamp > end) return false;
    source.insert(clamp + slope.size(), cap);
    source.insert(position + reconstruct.size(),
        "    vec3 koeSurfaceNormal = cross(dFdx(u_xlat0.xyz), dFdy(u_xlat0.xyz));\n"
        "    float koeGeometricSlope = abs(dot(koeSurfaceNormal * inversesqrt(max(dot(koeSurfaceNormal, "
        "koeSurfaceNormal), 1.0e-20)), upVector.xyz));\n");
    return true;
}
}

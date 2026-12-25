// SPDX-License-Identifier: MIT
#pragma once

#include "WetSurfaceShader.h"
#include <map>
#include <regex>

namespace koe
{
namespace horizon
{
struct Layout
{
    std::string_view begin, radius, mu, endRadius, endMu, sunMu, endSunMu;
    std::string_view viewSun = "u_xlat0.x", radiance = "u_xlat4";
};

constexpr Layout LayoutA{
    "        u_xlat43 = u_xlat7.w + (-Rg);\n", "u_xlat7.w", "u_xlat7.z",
    "u_xlat4.x", "u_xlat1.x", "u_xlat14", "u_xlat1.z"
};
constexpr Layout LayoutB{
    "        u_xlat17.x = u_xlat8.w + (-Rg);\n", "u_xlat8.w", "u_xlat8.z",
    "u_xlat46", "u_xlat4.x", "u_xlat15", "u_xlat2.x"
};

// Capture from Unity 2019.4 Linux OpenGLCore, Scatterer depth composition.
// This compiler rotates the dot-product registers and reuses a different
// destination for the final non-negative radiance.
constexpr Layout LinuxDepth{
    "        u_xlat16.x = u_xlat7.w + (-Rg);\n", "u_xlat7.w", "u_xlat7.z",
    "u_xlat42", "u_xlat0.y", "u_xlat0.x", "u_xlat2.x", "u_xlat1.x", "u_xlat3"
};

enum : std::size_t { LinuxBase = 69646, BaseA = 69870, ExtendedA = 72463, BaseB = 69939, ExtendedB = 72512 };

inline const Layout* FindLayout(std::string_view body, DigestMatches matches)
{
    switch (body.size())
    {
        case LinuxBase:
            return matches(body, "2107ce84c4f9dc5cba659bba68d55a9446d14dad0c025aff7034a2d515a66aed") ? &LinuxDepth : nullptr;
        case BaseA:
            return matches(body, "743814e064ede2bd3c56f8fc39a3680eb28f6bddfc325902ee6d250bb3db078b") ? &LayoutA : nullptr;
        case ExtendedA:
            return matches(body, "7cb7170f39ae3e50d45c817af0c5b23d420d9a570e3b6244e8b2efaa73795d35") ? &LayoutA : nullptr;
        case BaseB:
            return matches(body, "4adf4611fe864fb790a5ac8ec3705d53e18d1865d1a28e3dc842505c56efbb5b") ? &LayoutB : nullptr;
        case ExtendedB:
            return matches(body, "4287617821b7563e81edafeecf7f816ab207a7ad202f1101ca437886cd1ce340") ? &LayoutB : nullptr;
        default:
            return nullptr;
    }
}

inline bool TemporaryCopies(const std::string& source, const std::string& lookup,
                            std::string& snapshot, std::string& restore)
{
    static const std::regex declaration(R"((?:^|\n)(float|int|uint|bool|[biu]?vec[234])[ \t]+(u_xlat[a-zA-Z0-9_]*);)");
    static const std::regex temporary(R"(\bu_xlat[a-zA-Z0-9_]*\b)");
    const auto main = source.find("void main()");
    if (main == source.npos) return false;
    std::map<std::string, std::string> types;
    for (std::sregex_iterator i(source.begin(), source.begin() + main, declaration), end; i != end; ++i)
        types.emplace((*i)[2].str(), (*i)[1].str());
    std::map<std::string, std::string> used;
    for (std::sregex_iterator i(lookup.begin(), lookup.end(), temporary), end; i != end; ++i)
    {
        const auto name = i->str();
        const auto type = types.find(name);
        if (type == types.end()) return false;
        used.emplace(name, type->second);
    }
    for (const auto& [name, type] : used)
    {
        snapshot += "            " + type + " koe_" + name + " = " + name + ";\n";
        restore += "                " + type + " " + name + " = koe_" + name + ";\n";
    }
    return !used.empty();
}
}

inline bool PatchHorizonSeam(std::string& source, DigestMatches matches)
{
    const auto body = source.find(CameraUniform);
    const auto end = source.rfind("\n}\n");
    if (body == source.npos || end == source.npos || end < body) return false;
    const auto* geometry = horizon::FindLayout(std::string_view(source).substr(body, end + 3 - body), matches);
    if (!geometry) return false;
    const auto output = "        " + std::string(geometry->radiance) +
        " = max(u_xlat2, vec4(0.0, 0.0, 0.0, 0.0));\n";
    const auto first = source.find(geometry->begin, body);
    const auto last = source.find(output, first);
    if (first == source.npos || last == source.npos || last >= end) return false;
    const auto lookup = source.substr(first, last - first);
    std::string snapshot, restore;
    if (!horizon::TemporaryCopies(source, lookup, snapshot, restore)) return false;

    std::string prefix;
    prefix += "        float koeR = " + std::string(geometry->radius) + ";\n";
    prefix += "        float koeMu = " + std::string(geometry->mu) + ";\n";
    prefix += "        float koeRayLength = " + std::string(geometry->endRadius) + " * " +
        std::string(geometry->endMu) + " - koeR * koeMu;\n";
    prefix += "        float koeSun = " + std::string(geometry->sunMu) + ";\n";
    prefix += "        float koeNu = " + std::string(geometry->viewSun) + ";\n"
              "        float koeTangentRadius = max(koeR, Rg);\n"
              "        float koeTangent = -sqrt((koeTangentRadius - Rg) * (koeTangentRadius + Rg)) / koeTangentRadius;\n"
              "        float koeWidth = 0.5 / PRECOMPUTED_SCTR_LUT_DIM.y;\n"
              "        bool koeBlend = abs(koeMu - koeTangent) < koeWidth;\n"
              "        vec4 koeLower = vec4(0.0), koeUpper = vec4(0.0);\n"
              "        if (koeBlend) {\n";
    prefix += snapshot;
    prefix += "            for (int koeSide = 0; koeSide < 2; ++koeSide) {\n";
    prefix += restore;
    prefix += "                float koeAnchor = koeTangent + (koeSide == 0 ? -koeWidth : koeWidth);\n"
              "                float koeEndR = sqrt(max(koeR * koeR + koeRayLength * koeRayLength +\n"
              "                    2.0 * koeR * koeRayLength * koeAnchor, 0.0));\n";
    prefix += "                " + std::string(geometry->mu) + " = koeAnchor;\n";
    prefix += "                " + std::string(geometry->endRadius) + " = koeEndR;\n";
    prefix += "                " + std::string(geometry->endMu) + " = (koeR * koeAnchor + koeRayLength) / koeEndR;\n";
    prefix += "                " + std::string(geometry->endSunMu) + " = (koeR * koeSun + koeRayLength * koeNu) / koeEndR;\n";
    prefix += lookup;
    prefix += "                if (koeSide == 0) koeLower = u_xlat2; else koeUpper = u_xlat2;\n"
              "            }\n"
              "        }\n";
    source.insert(last + output.size(),
        "        if (koeBlend) {\n"
        "            float koeWeight = clamp(0.5 + 0.5 * (koeMu - koeTangent) / koeWidth, 0.0, 1.0);\n"
        "            u_xlat2 = mix(koeLower, koeUpper, koeWeight);\n"
        "            " + std::string(geometry->radiance) + " = max(u_xlat2, vec4(0.0));\n"
        "        }\n");
    source.insert(first, prefix);
    return true;
}
}

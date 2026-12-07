using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

public static class GreyMapFeature
{
    const string Owner = "koe.research.map-storage-cached-read";
    const BindingFlags Instance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    static readonly ConditionalWeakTable<MapSO, PackedMapStorage> Maps = new ConditionalWeakTable<MapSO, PackedMapStorage>();
    static FieldInfo data;

    public static string Install(string output)
    {
        var type = typeof(MapSO);
        data = type.GetField("_data", Instance);
        if (data == null || data.FieldType != typeof(byte[])) return "Stock grayscale field unavailable";
        var getters = new List<MethodInfo>();
        var restore = new List<MethodInfo>();
        foreach (string name in new[] { "GreyByte", "GreyFloat", "PixelByte", "GetPixelByte", "GetPixelFloat",
            "GetPixelColor", "GetPixelColor32", "GetPixelHeightAlpha" })
            getters.Add(type.GetMethod(name, Instance, null, new[] { typeof(int), typeof(int) }, null));
        getters.Add(type.GetProperty("Size", Instance).GetGetMethod());
        foreach (string name in new[] { "CompileGreyscale", "CompileHeightAlpha", "CompileRGB", "CompileRGBA" })
            restore.Add(type.GetMethod(name, Instance, null, Type.EmptyTypes, null));
        restore.Add(type.GetMethod("CompileToTexture", Instance, null, new[] { typeof(byte) }, null));
        restore.Add(type.GetMethod("SetPixel", Instance, null, new[] { typeof(int), typeof(int), typeof(byte) }, null));
        foreach (var method in type.GetMethods(Instance))
            if (method.DeclaringType == type && (method.Name == "CreateMap" || method.Name == "CreateMapRGBQuantized"))
                restore.Add(method);
        foreach (var target in getters)
            if (target == null || Harmony.GetPatchInfo(target) != null) return "Stock map getter unavailable or already owned";
        foreach (var target in restore)
            if (target == null || Harmony.GetPatchInfo(target) != null) return "Stock map writer unavailable or already owned";

        var harmony = new Harmony(Owner);
        var touched = new List<MapSO>();
        try
        {
            foreach (var target in getters)
                harmony.Patch(target, transpiler: new HarmonyMethod(typeof(GreyMapFeature), "Rewrite"));
            foreach (var target in restore)
                harmony.Patch(target, prefix: new HarmonyMethod(typeof(GreyMapFeature), "Restore"));

            var paletteBuilder = new BiomePalette.Builder();
            using (var log = File.CreateText(output))
            {
                log.WriteLine("map\traw_bytes\tpacked_bytes\tpack_ms\tchecked_positions");
                foreach (var map in Resources.FindObjectsOfTypeAll<MapSO>())
                {
                    if (map == null || !map.IsCompiled) continue;
                    bool grey = map.GetType() == type && map.BitsPerPixel == 1;
                    bool biome = map.GetType() == typeof(CBAttributeMapSO) && map.BitsPerPixel == 3;
                    if (!grey && !biome) continue;
                    if (Pack(map, grey ? null : paletteBuilder, touched, log)) log.Flush();
                }
            }
            if (touched.Count != 0) return "Installed " + touched.Count + " maps";
            harmony.UnpatchAll(Owner);
            return "No supported maps";
        }
        catch
        {
            foreach (var map in touched) Restore(map);
            harmony.UnpatchAll(Owner);
            throw;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static bool Pack(MapSO map, BiomePalette.Builder palette, List<MapSO> touched, TextWriter log)
    {
        var raw = (byte[])data.GetValue(map);
        if (raw == null || raw.Length < 512 * 1024 || map.RowWidth != (long)map.Width * map.BitsPerPixel ||
            raw.Length != (long)map.RowWidth * map.Height) return false;
        long start = Stopwatch.GetTimestamp();
        PackedGreyMap grey = palette == null ? PackedGreyMap.Pack(raw, map.Width, map.Height) : null;
        BiomePalette rgb = palette == null ? null : palette.Pack(raw, true);
        if (grey == null && rgb == null) return false;
        var packed = new PackedMapStorage(grey, rgb);
        double milliseconds = (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency;

        var checks = new Probe[128];
        var random = new System.Random(32893);
        for (int i = 0; i < checks.Length; i++)
        {
            int x = i == 0 ? 0 : i == 1 ? map.Width - 1 : random.Next(map.Width);
            int y = i == 0 ? 0 : i == 1 ? map.Height - 1 : random.Next(map.Height);
            checks[i] = Probe.Read(map, x, y);
        }
        touched.Add(map);
        Maps.Add(map, packed);
        data.SetValue(map, null);
        foreach (var expected in checks)
        {
            var actual = Probe.Read(map, expected.X, expected.Y);
            if (!expected.Same(actual)) throw new InvalidOperationException("Packed-map probe mismatch in " + map.MapName);
        }
        if (map.Size != raw.Length) throw new InvalidOperationException("Packed-map size changed");
        log.WriteLine(String.Format(CultureInfo.InvariantCulture, "{0}\t{1}\t{2}\t{3:F3}\t{4}",
            map.MapName, raw.Length, packed.PackedBytes, milliseconds, checks.Length));
        return true;
    }

    struct Probe
    {
        internal int X, Y;
        byte raw, get;
        byte[] pixel;
        float grey, intensity, bilinear;
        Color color, interpolatedColor;
        Color32 color32;
        MapSO.HeightAlpha height;

        internal static Probe Read(MapSO map, int x, int y)
        {
            double u = (x + 0.3125) / map.Width, v = (y + 0.6875) / map.Height;
            return new Probe {
                X = x, Y = y, raw = map.GreyByte(x, y), get = map.GetPixelByte(x, y), pixel = map.PixelByte(x, y),
                grey = map.GreyFloat(x, y), intensity = map.GetPixelFloat(x, y), color = map.GetPixelColor(x, y),
                color32 = map.GetPixelColor32(x, y), height = map.GetPixelHeightAlpha(x, y),
                bilinear = map.GetPixelFloat(u, v), interpolatedColor = map.GetPixelColor(u, v)
            };
        }

        internal bool Same(Probe other)
        {
            if (pixel.Length != other.pixel.Length) return false;
            for (int i = 0; i < pixel.Length; i++)
                if (pixel[i] != other.pixel[i]) return false;
            return raw == other.raw && get == other.get && grey.Equals(other.grey) &&
                intensity.Equals(other.intensity) && bilinear.Equals(other.bilinear) && color.Equals(other.color) &&
                interpolatedColor.Equals(other.interpolatedColor) &&
                color32.Equals(other.color32) && height.height.Equals(other.height.height) && height.alpha.Equals(other.height.alpha);
        }
    }

    static void Restore(MapSO __instance)
    {
        PackedMapStorage packed;
        if (!Maps.TryGetValue(__instance, out packed)) return;
        data.SetValue(__instance, packed.Expand());
        Maps.Remove(__instance);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static byte Read(byte[] source, int index, MapSO owner)
    {
        PackedMapStorage packed;
        return source == null && Maps.TryGetValue(owner, out packed) ? packed.Read(index) : source[index];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static byte ReadCached(byte[] source, int index, MapSO owner, ref PackedMapStorage packed)
    {
        if (source != null) return source[index];
        if (packed != null || Maps.TryGetValue(owner, out packed)) return packed.Read(index);
        return source[index];
    }

    internal static void BindValueForReplay(MapSO owner, PackedMapStorage packed)
    {
        Maps.Add(owner, packed);
    }

    static int Length(byte[] source, MapSO owner)
    {
        PackedMapStorage packed;
        return source == null && Maps.TryGetValue(owner, out packed) ? packed.Length : source.Length;
    }

    static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> original, MethodBase __originalMethod, ILGenerator generator)
    {
        var body = new List<CodeInstruction>(original);
        bool size = __originalMethod.Name == "get_Size";
        var opcode = size ? OpCodes.Ldlen : OpCodes.Ldelem_U1;
        int reads = body.FindAll(instruction => instruction.opcode == opcode).Count;
        if (reads == 0 || reads != body.FindAll(instruction => instruction.LoadsField(data)).Count)
            throw new InvalidOperationException("Unexpected stock grayscale IL in " + __originalMethod.Name);
        bool reuse = !size && (reads > 1 || __originalMethod.Name == "PixelByte");
        LocalBuilder cached = reuse ? generator.DeclareLocal(typeof(PackedMapStorage)) : null;
        var helper = AccessTools.DeclaredMethod(typeof(GreyMapFeature), size ? "Length" : reuse ? "ReadCached" : "Read");
        if (reuse)
        {
            yield return new CodeInstruction(OpCodes.Ldnull);
            yield return new CodeInstruction(OpCodes.Stloc, cached);
        }
        foreach (var instruction in body)
        {
            if (instruction.opcode != opcode)
            {
                yield return instruction;
                continue;
            }
            var loadOwner = new CodeInstruction(OpCodes.Ldarg_0);
            loadOwner.labels.AddRange(instruction.labels);
            loadOwner.blocks.AddRange(instruction.blocks);
            yield return loadOwner;
            if (reuse) yield return new CodeInstruction(OpCodes.Ldloca, cached);
            yield return new CodeInstruction(OpCodes.Call, helper);
        }
    }
}

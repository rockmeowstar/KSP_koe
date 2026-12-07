using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

public static class DragCubeFastFeature
{
    const string Id = "koe.research.drag-cube-fast";
    static Func<Vector3[]> faceDirections;
    static bool enabled;
    static uint calls;
    static long samples, elapsed, applications;
    static BinaryWriter capture;
    static int groups;
    static string difference;
    [ThreadStatic] static DragPowCache power;

    struct SurfaceSource : DragSurfaceMath.ISource
    {
        internal DragCubeList Owner;
        internal float Mach;

        public float Evaluate(DragSurfaceMath.Curve curve)
        {
            var source = Owner.SurfaceCurves;
            switch (curve)
            {
                case DragSurfaceMath.Curve.Tail: return source.dragCurveTail.Evaluate(Mach);
                case DragSurfaceMath.Curve.Surface: return source.dragCurveSurface.Evaluate(Mach);
                case DragSurfaceMath.Curve.Tip: return source.dragCurveTip.Evaluate(Mach);
                default: return source.dragCurveMultiplier.Evaluate(Mach);
            }
        }
    }

    struct Curves : DragCubeFastMath.ICurves
    {
        internal SurfaceSource Source;
        DragSurfaceMath.Cache surface;
        bool multiplierReady, exponentReady, hasLastWeight;
        float multiplier, exponent, lastCoefficient;
        uint lastWeight;

        public float Surface(float normalizedDot, int face) { return surface.Evaluate(Source, normalizedDot); }

        public float Coefficient(float weight, int face)
        {
            uint key = DragPowCache.ToWord(weight);
            if (hasLastWeight && key == lastWeight) return lastCoefficient;
            float input = Source.Owner.DragCurveCd.Evaluate(weight);
            if (!exponentReady)
            {
                exponent = Source.Owner.DragCurveCdPower.Evaluate(Source.Mach);
                exponentReady = true;
            }
            lastWeight = key;
            lastCoefficient = power.Evaluate(input, exponent);
            hasLastWeight = true;
            return lastCoefficient;
        }

        public float Multiplier()
        {
            if (!multiplierReady)
            {
                multiplier = Source.Owner.DragCurveMultiplier.Evaluate(Source.Mach);
                multiplierReady = true;
            }
            return multiplier;
        }

        public double Lift(float dot, int face) { return Source.Owner.BodyLiftCurve.liftCurve.Evaluate(dot); }
    }

    public static string Install()
    {
        var target = AccessTools.DeclaredMethod(typeof(DragCubeList), "AddSurfaceDragDirection",
            new[] { typeof(Vector3), typeof(float), typeof(DragCubeList.CubeData).MakeByRefType() });
        var curve = AccessTools.DeclaredMethod(typeof(FloatCurve), "Evaluate", new[] { typeof(float) });
        var surface = AccessTools.DeclaredMethod(typeof(PhysicsGlobals), "DragCurveValue");
        var exponentiation = AccessTools.DeclaredMethod(typeof(Mathf), "Pow", new[] { typeof(float), typeof(float) });
        var directions = AccessTools.DeclaredField(typeof(DragCubeList), "faceDirections");
        if (target == null || curve == null || surface == null || exponentiation == null ||
            directions == null || directions.FieldType != typeof(Vector3[]) ||
            Harmony.GetPatchInfo(target) != null || Harmony.GetPatchInfo(curve) != null ||
            Harmony.GetPatchInfo(surface) != null || Harmony.GetPatchInfo(exponentiation) != null)
            return "Stock drag cube or curve method unavailable or owned by another plugin";
        var getter = new DynamicMethod("ReadDragCubeFaceDirections", typeof(Vector3[]), Type.EmptyTypes, typeof(DragCubeList), true);
        var il = getter.GetILGenerator();
        il.Emit(OpCodes.Ldsfld, directions);
        il.Emit(OpCodes.Ret);
        faceDirections = (Func<Vector3[]>)getter.CreateDelegate(typeof(Func<Vector3[]>));
        new Harmony(Id).Patch(target, prefix: new HarmonyMethod(typeof(DragCubeFastFeature), "Prefix"),
            postfix: new HarmonyMethod(typeof(DragCubeFastFeature), "Postfix"));
        return "Installed";
    }

    public static string Backend() { return "Fused exact drag-cube face loop and local stock curve reuse"; }
    public static long Applications() { return applications; }
    public static long[] ReadCounters() { return new[] { samples, elapsed, 0L, 0L }; }
    public static void SetEnabled(bool value) { enabled = value; }

    public static void StartCapture(string path)
    {
        if (capture != null) throw new InvalidOperationException("Drag cube snapshot already open");
        capture = new BinaryWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 65536));
        capture.Write(0x31434344);
        capture.Write(enabled);
        groups = 0;
        difference = null;
    }

    public static void StopCapture()
    {
        capture.Dispose();
        capture = null;
        if (difference != null)
        {
            enabled = false;
            throw new InvalidDataException(difference);
        }
    }

    static bool Prefix(DragCubeList __instance, Vector3 __0, float __1, ref DragCubeList.CubeData __2,
        float[] ___weightedDrag, float[] ___weightedDepth, float[] ___areaOccluded, out long __state)
    {
        __state = (++calls & 63) == 0 ? Stopwatch.GetTimestamp() : 0;
        if (!enabled || capture != null) return true;
        var faces = faceDirections();
        if (!Valid(faces, ___weightedDrag, ___weightedDepth, ___areaOccluded)) return true;
        if (power == null) power = new DragPowCache(256);
        var curves = new Curves { Source = new SurfaceSource { Owner = __instance, Mach = __1 } };
        DragCubeFastMath.Evaluate(__0, faces, ___areaOccluded, ___weightedDrag, ___weightedDepth, ref curves, ref __2);
        applications++;
        return false;
    }

    static void Postfix(DragCubeList __instance, Vector3 __0, float __1, ref DragCubeList.CubeData __2,
        float[] ___weightedDrag, float[] ___weightedDepth, float[] ___areaOccluded, long __state)
    {
        if (__state != 0)
        {
            elapsed += Stopwatch.GetTimestamp() - __state;
            samples++;
        }
        if (capture == null || groups >= 16384) return;
        var faces = faceDirections();
        if (!Valid(faces, ___weightedDrag, ___weightedDepth, ___areaOccluded)) return;
        groups++;
        Write(__0);
        capture.Write(__1);
        for (int i = 0; i < 6; i++)
        {
            Write(faces[i]);
            capture.Write(___areaOccluded[i]);
            float weight = ___weightedDrag[i];
            capture.Write(weight);
            capture.Write(___weightedDepth[i]);
            float dot = Vector3.Dot(__0, faces[i]);
            capture.Write(PhysicsGlobals.DragCurveValue(__instance.SurfaceCurves, (dot + 1f) * 0.5f, __1));
            capture.Write(weight < 1f ? Mathf.Pow(__instance.DragCurveCd.Evaluate(weight), __instance.DragCurveCdPower.Evaluate(__1)) : weight);
            capture.Write(dot > 0f ? (double)__instance.BodyLiftCurve.liftCurve.Evaluate(dot) : 0.0);
        }
        capture.Write(__instance.DragCurveMultiplier.Evaluate(__1));
        Write(__2);
        if (enabled)
        {
            if (power == null) power = new DragPowCache(256);
            var curves = new Curves { Source = new SurfaceSource { Owner = __instance, Mach = __1 } };
            var candidate = new DragCubeList.CubeData();
            DragCubeFastMath.Evaluate(__0, faces, ___areaOccluded, ___weightedDrag, ___weightedDepth, ref curves, ref candidate);
            Write(candidate);
            string mismatch = DragCubeFastMath.Difference(candidate, __2);
            if (mismatch != null && difference == null)
                difference = "Live stock drag-cube comparison differs in " + mismatch + " at group " + groups;
        }
    }

    static bool Valid(Vector3[] faces, float[] drag, float[] depth, float[] area)
    {
        return faces != null && faces.Length >= 6 && drag != null && drag.Length >= 6 &&
            depth != null && depth.Length >= 6 && area != null && area.Length >= 6;
    }

    static void Write(Vector3 value)
    {
        capture.Write(value.x);
        capture.Write(value.y);
        capture.Write(value.z);
    }

    static void Write(DragCubeList.CubeData data)
    {
        Write(data.dragVector);
        Write(data.liftForce);
        capture.Write(data.area);
        capture.Write(data.areaDrag);
        capture.Write(data.depth);
        capture.Write(data.crossSectionalArea);
        capture.Write(data.exposedArea);
        capture.Write(data.dragCoeff);
        capture.Write(data.taperDot);
    }
}

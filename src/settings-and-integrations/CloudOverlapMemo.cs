using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using CloudLoopFix;
using HarmonyLib;
using UnityEngine;

namespace Soe.Menu
{
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class CloudOverlapMemo : MonoBehaviour
    {
        private const string PatchId = "StockOverEngineering.Eve.CloudIntervals";
        internal static string UnavailableReason { get; private set; }

        private void Awake()
        {
            Harmony harmony = null;
            try
            {
                var renderer = AccessTools.TypeByName("Atmosphere.DeferredRaymarchedVolumetricCloudsRenderer");
                if (renderer == null)
                {
                    UnavailableReason = "Requires the EVE volumetric renderer.";
                    return;
                }
                if (!StartupOptions.Enabled(StartupOptions.EveOverlapMemo)) return;
                string hash;
                using (var sha = SHA256.Create()) using (var stream = File.OpenRead(renderer.Assembly.Location))
                    hash = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
                if (hash != "fb7a3c0fbc5503927f44cdc5cc4af7f7160baad57cd46fbdfdfc22f37f556abc")
                    throw new NotSupportedException("The EVE interval code has not been reviewed.");
                var resolve = AccessTools.DeclaredMethod(renderer, "ResolveLayerOverlapIntervals");
                if (resolve == null || Harmony.GetPatchInfo(resolve) != null)
                    throw new NotSupportedException("A different interval resolver is active.");
                var parameters = resolve.GetParameters();
                if (parameters.Length != 1 || !IsList(parameters[0].ParameterType) || !IsList(resolve.ReturnType))
                    throw new NotSupportedException("The EVE interval resolver's signature changed.");
                var hooks = typeof(Intervals<,>).MakeGenericType(parameters[0].ParameterType.GetGenericArguments()[0],
                    resolve.ReturnType.GetGenericArguments()[0]);
                RuntimeHelpers.RunClassConstructor(hooks.TypeHandle);
                harmony = new Harmony(PatchId);
                harmony.Patch(resolve, prefix: new HarmonyMethod(hooks, "TryRead"),
                    postfix: new HarmonyMethod(hooks, "Remember"));
                Debug.Log("[SOE EVE Intervals] Reuses unchanged layer boundary geometry.");
            }
            catch (Exception error)
            {
                if (harmony != null) harmony.UnpatchAll(PatchId);
                UnavailableReason = error.Message;
                Debug.LogWarning("[SOE EVE Intervals] " + error.Message);
            }
            finally
            {
                StartupOptions.Disarm(this);
            }
        }

        private static bool IsList(Type type)
        {
            return type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>);
        }

        private static class Intervals<TBound, TInterval>
        {
            private static readonly Func<TBound, BoundKey> ReadKey = BindFields();
            private static readonly ConditionalWeakTable<object, ListMemo<TBound, BoundKey, List<TInterval>>> Cache =
                new ConditionalWeakTable<object, ListMemo<TBound, BoundKey, List<TInterval>>>();

            public static bool TryRead(object __instance, List<TBound> __0, ref List<TInterval> __result,
                                       out ListMemo<TBound, BoundKey, List<TInterval>> __state)
            {
                __state = Cache.GetValue(__instance, MakeMemo);
                if (!__state.TryGet(__0, ReadKey, out __result)) return true;
                __state = null;
                return false;
            }

            public static void Remember(List<TBound> __0, List<TInterval> __result,
                                        ListMemo<TBound, BoundKey, List<TInterval>> __state)
            {
                if (__state != null) __state.Commit(__0, ReadKey, __result);
            }

            private static ListMemo<TBound, BoundKey, List<TInterval>> MakeMemo(object owner)
            {
                return new ListMemo<TBound, BoundKey, List<TInterval>>();
            }

            private static Func<TBound, BoundKey> BindFields()
            {
                var type = typeof(TBound);
                var radius = AccessTools.DeclaredField(type, "radius");
                var nature = AccessTools.DeclaredField(type, "nature");
                var layer = AccessTools.DeclaredField(type, "layer");
                if (!type.IsValueType || radius == null || radius.FieldType != typeof(float) ||
                    layer == null || layer.FieldType.IsValueType || nature == null || !nature.FieldType.IsEnum ||
                    Enum.GetUnderlyingType(nature.FieldType) != typeof(int))
                    throw new NotSupportedException("EVE boundary fields changed.");
                var reader = new DynamicMethod("ReadEveLayerBoundary", typeof(BoundKey), new[] { type },
                    typeof(CloudOverlapMemo), true);
                var il = reader.GetILGenerator();
                foreach (var field in new[] { radius, layer, nature })
                {
                    il.Emit(OpCodes.Ldarga_S, (byte)0);
                    il.Emit(OpCodes.Ldfld, field);
                }
                il.Emit(OpCodes.Newobj, typeof(BoundKey).GetConstructor(new[] { typeof(float), typeof(object), typeof(int) }));
                il.Emit(OpCodes.Ret);
                return (Func<TBound, BoundKey>)reader.CreateDelegate(typeof(Func<TBound, BoundKey>));
            }
        }
    }
}

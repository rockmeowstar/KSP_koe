using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace StockOverEngineering
{
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public sealed class FlightResourceLifetime : MonoBehaviour
    {
        const string Owner = "StockOverEngineering.Stock.FlightResourceLifetime";
        static readonly ConditionalWeakTable<Part, HashSet<Material>> Owned =
            new ConditionalWeakTable<Part, HashSet<Material>>();
        static readonly HashSet<Material> Pending = new HashSet<Material>();
        static readonly HashSet<int> PreviousColliders = new HashSet<int>();
        static readonly HashSet<PQ> PendingQuads = new HashSet<PQ>();
        static FlightResourceLifetime instance;
        static bool scheduled;
        static int materialsReleased;
        static int camerasReleased;
        static int collidersReleased;
        static bool trackColliders;

        void Awake()
        {
            try
            {
                Assembly.LoadFrom(Path.Combine(KSPUtil.ApplicationRootPath, "GameData", "000_Harmony", "0Harmony.dll"));
                instance = this;
                DontDestroyOnLoad(this);
                GameEvents.onGameSceneLoadRequested.Add(BeginSceneChange);
                Install();
                Debug.Log("[StockOverEngineering] flight-resource-lifetime Installed");
                Application.quitting += Report;
            }
            catch (Exception error)
            {
                if (GameEvents.onGameSceneLoadRequested != null)
                    GameEvents.onGameSceneLoadRequested.Remove(BeginSceneChange);
                instance = null;
                Debug.LogWarning("[StockOverEngineering] flight-resource-lifetime unavailable: " + error);
                Destroy(this);
            }
        }

        void Start()
        {
            if (instance == this) FlightAuxiliaryLifetime.Install();
        }

        static void Install()
        {
            if (typeof(Part).Module.ModuleVersionId != new Guid("4b449f28-41f8-4227-adfa-ad3149c8fdba"))
                throw new NotSupportedException("Flight resource ownership has not been reviewed for this assembly");
            var initialize = AccessTools.DeclaredMethod(typeof(ModulePartVariants), "OnAwake");
            var destroy = AccessTools.DeclaredMethod(typeof(Part), "OnDestroy");
            var overlays = AccessTools.DeclaredMethod(typeof(FlightVesselOverlays), "OnDestroy");
            var quadDestroy = AccessTools.DeclaredMethod(typeof(PQSMod_QuadMeshColliders), "OnQuadDestroy");
            var harmony = new Harmony(Owner);
            var patch = typeof(FlightResourceLifetime);
            try
            {
                if (FlightPatchOwnership.Available(initialize, "part variant materials") &&
                    FlightPatchOwnership.Available(destroy, "part teardown"))
                {
                    harmony.Patch(initialize, postfix: new HarmonyMethod(patch, "RememberBaseVariant"),
                        transpiler: new HarmonyMethod(patch, "TrackRendererMaterials"));
                    harmony.Patch(destroy, finalizer: new HarmonyMethod(patch, "PartDestroyed"));
                }
                if (FlightPatchOwnership.Available(overlays, "overlay camera"))
                    harmony.Patch(overlays, prefix: new HarmonyMethod(patch, "RememberCamera"),
                        finalizer: new HarmonyMethod(patch, "ReleaseCamera"));
                trackColliders = FlightPatchOwnership.Available(quadDestroy, "PQS collider");
                if (trackColliders)
                    harmony.Patch(quadDestroy, postfix: new HarmonyMethod(patch, "RetireCollider"));
            }
            catch
            {
                harmony.UnpatchAll(Owner);
                throw;
            }
        }

        static bool OwnsRuntimePart(Part part)
        {
            return part != null && HighLogic.LoadedSceneIsFlight &&
                (part.partInfo == null || !ReferenceEquals(part.partInfo.partPrefab, part));
        }

        static IEnumerable<CodeInstruction> TrackRendererMaterials(IEnumerable<CodeInstruction> source)
        {
            var original = AccessTools.PropertyGetter(typeof(Renderer), "material");
            var wrapped = AccessTools.DeclaredMethod(typeof(FlightResourceLifetime), "ReadRendererMaterial");
            var code = new List<CodeInstruction>();
            int count = 0;
            foreach (var instruction in source)
            {
                var copy = new CodeInstruction(instruction);
                if (copy.Calls(original))
                {
                    var owner = new CodeInstruction(OpCodes.Ldarg_0);
                    owner.labels.AddRange(copy.labels);
                    owner.blocks.AddRange(copy.blocks);
                    copy.labels.Clear();
                    copy.blocks.Clear();
                    code.Add(owner);
                    copy.opcode = OpCodes.Call;
                    copy.operand = wrapped;
                    count++;
                }
                code.Add(copy);
            }
            if (count != 5) throw new InvalidOperationException("Unexpected ModulePartVariants material access");
            return code;
        }

        static Material ReadRendererMaterial(Renderer renderer, ModulePartVariants module)
        {
            if (!OwnsRuntimePart(module.part)) return renderer.material;
            var previous = renderer.sharedMaterial;
            var current = renderer.material;
            if (current != null && current != previous) Owned.GetOrCreateValue(module.part).Add(current);
            return current;
        }

        static void RememberBaseVariant(ModulePartVariants __instance)
        {
            var part = __instance.part;
            if (!OwnsRuntimePart(part) || part.baseVariant == null) return;
            var materials = Owned.GetOrCreateValue(part);
            foreach (var material in part.baseVariant.Materials)
                if (material != null) materials.Add(material);
        }

        static Exception PartDestroyed(Part __instance, Exception __exception)
        {
            HashSet<Material> materials;
            if (!Owned.TryGetValue(__instance, out materials)) return __exception;
            Owned.Remove(__instance);
            Pending.UnionWith(materials);
            ScheduleCleanup();
            return __exception;
        }

        static void ScheduleCleanup()
        {
            if (!scheduled && instance != null)
            {
                scheduled = true;
                instance.StartCoroutine(ReleaseResources());
            }
        }

        internal static void RetireMaterial(Material material)
        {
            if (material == null) return;
            Pending.Add(material);
            ScheduleCleanup();
        }

        static IEnumerator ReleaseResources()
        {
            yield return null;
            scheduled = false;
            foreach (var quad in PendingQuads)
            {
                if (quad == null || !IsDormant(quad.meshCollider) ||
                    !PreviousColliders.Contains(quad.meshCollider.GetInstanceID())) continue;
                var collider = quad.meshCollider;
                quad.meshCollider = null;
                DestroyImmediate(collider);
                collidersReleased++;
            }
            PendingQuads.Clear();
            Pending.RemoveWhere(material => material == null);
            if (Pending.Count == 0) yield break;
            var unused = new HashSet<Material>(Pending);
            var shared = new List<Material>();
            foreach (var renderer in Resources.FindObjectsOfTypeAll<Renderer>())
            {
                if (renderer == null) continue;
                shared.Clear();
                renderer.GetSharedMaterials(shared);
                unused.ExceptWith(shared);
                if (unused.Count == 0) yield break;
            }
            foreach (var material in unused)
            {
                Pending.Remove(material);
                if (material == null) continue;
                Destroy(material);
                materialsReleased++;
            }
        }

        static bool IsDormant(MeshCollider collider)
        {
            return collider != null && !collider.enabled && collider.sharedMesh == null &&
                collider.sharedMaterial == null;
        }

        void BeginSceneChange(GameScenes destination)
        {
            if (Pending.Count != 0) ScheduleCleanup();
            if (!trackColliders) return;
            PreviousColliders.Clear();
            foreach (var quad in Resources.FindObjectsOfTypeAll<PQ>())
            {
                if (quad == null || quad.meshCollider == null) continue;
                PreviousColliders.Add(quad.meshCollider.GetInstanceID());
                if (IsDormant(quad.meshCollider)) PendingQuads.Add(quad);
            }
            if (PendingQuads.Count != 0) ScheduleCleanup();
        }

        static void RetireCollider(PQ __0)
        {
            if (__0 != null && IsDormant(__0.meshCollider) &&
                PreviousColliders.Contains(__0.meshCollider.GetInstanceID()))
            {
                PendingQuads.Add(__0);
                ScheduleCleanup();
            }
        }

        static void RememberCamera(FlightVesselOverlays __instance, out Camera __state)
        {
            __state = __instance.overlayCamera;
        }

        static Exception ReleaseCamera(Camera __state, Exception __exception)
        {
            if (__state != null)
            {
                Destroy(__state.gameObject);
                camerasReleased++;
            }
            return __exception;
        }

        static void Report()
        {
            Debug.Log("[StockOverEngineering] flight-resource-lifetime materials=" + materialsReleased +
                " cameras=" + camerasReleased + " colliders=" + collidersReleased + " pending=" + Pending.Count);
        }
    }
}

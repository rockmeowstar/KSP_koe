using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
#if !KOE_RETOOLED
using System.Reflection.Emit;
#endif
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
#if KOE_RETOOLED
using ColliderId = UnityEngine.EntityId;
#else
using ColliderId = System.Int32;
#endif

namespace StockOverEngineering
{
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public sealed class FlightResourceLifetime : MonoBehaviour
    {
        const string Owner = "StockOverEngineering.Stock.FlightResourceLifetime";
        static readonly ConditionalWeakTable<Part, HashSet<Material>> Owned =
            new ConditionalWeakTable<Part, HashSet<Material>>();
        static readonly HashSet<Material> Pending = new HashSet<Material>();
#if KOE_RETOOLED
        static readonly HashSet<Material> PendingOrbitMaterials = new HashSet<Material>();
#endif
        static readonly HashSet<ColliderId> PreviousColliders = new HashSet<ColliderId>();
        static readonly HashSet<PQ> PendingQuads = new HashSet<PQ>();
        static FlightResourceLifetime instance;
        static bool scheduled;
        static int materialsReleased;
#if KOE_RETOOLED
        static bool quitting;
#endif
#if !KOE_RETOOLED
        static int camerasReleased;
#endif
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
#if KOE_RETOOLED
            if (!Koe.Retooled.RetooledRuntime.IsReviewedAssembly(typeof(Part).Assembly))
#else
            if (typeof(Part).Module.ModuleVersionId != new Guid("4b449f28-41f8-4227-adfa-ad3149c8fdba"))
#endif
                throw new NotSupportedException("Flight resource ownership has not been reviewed for this assembly");
            var initialize = AccessTools.DeclaredMethod(typeof(ModulePartVariants), "OnAwake", Type.EmptyTypes);
            var destroy = AccessTools.DeclaredMethod(typeof(Part), "OnDestroy", Type.EmptyTypes);
#if !KOE_RETOOLED
            var overlays = AccessTools.DeclaredMethod(typeof(FlightVesselOverlays), "OnDestroy");
#endif
            var quadDestroy = AccessTools.DeclaredMethod(typeof(PQSMod_QuadMeshColliders), "OnQuadDestroy", new[] { typeof(PQ) });
            var harmony = new Harmony(Owner);
            var patch = typeof(FlightResourceLifetime);
            try
            {
                if (FlightPatchOwnership.Available(initialize, "part variant materials") &&
                    FlightPatchOwnership.Available(destroy, "part teardown"))
                {
#if KOE_RETOOLED
                    // RC41 reads shared materials and creates only the base variant's copies here.
                    harmony.Patch(initialize, postfix: new HarmonyMethod(patch, "RememberBaseVariant"));
#else
                    harmony.Patch(initialize, postfix: new HarmonyMethod(patch, "RememberBaseVariant"),
                        transpiler: new HarmonyMethod(patch, "TrackRendererMaterials"));
#endif
                    harmony.Patch(destroy, finalizer: new HarmonyMethod(patch, "PartDestroyed"));
                }
#if !KOE_RETOOLED
                if (FlightPatchOwnership.Available(overlays, "overlay camera"))
                    harmony.Patch(overlays, prefix: new HarmonyMethod(patch, "RememberCamera"),
                        finalizer: new HarmonyMethod(patch, "ReleaseCamera"));
#endif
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

#if !KOE_RETOOLED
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
#endif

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
#if KOE_RETOOLED
            if (quitting) return;
#endif
            if (!scheduled && instance != null)
            {
                scheduled = true;
                instance.StartCoroutine(ReleaseResources());
            }
        }

        internal static void RetireOrbitMaterial(Material material)
        {
            if (material == null) return;
            Pending.Add(material);
#if KOE_RETOOLED
            PendingOrbitMaterials.Add(material);
#endif
            ScheduleCleanup();
        }

        static IEnumerator ReleaseResources()
        {
            yield return null;
            scheduled = false;
#if KOE_RETOOLED
            if (quitting) yield break;
#endif
            foreach (var quad in PendingQuads)
            {
                if (quad == null || !IsDormant(quad.meshCollider) ||
                    !PreviousColliders.Contains(GetColliderId(quad.meshCollider))) continue;
                var collider = quad.meshCollider;
                quad.meshCollider = null;
                DestroyImmediate(collider);
                collidersReleased++;
            }
            PendingQuads.Clear();
            Pending.RemoveWhere(material => material == null);
#if KOE_RETOOLED
            PendingOrbitMaterials.RemoveWhere(material => material == null);
#endif
            if (Pending.Count == 0) yield break;
            var unused = new HashSet<Material>(Pending);
#if KOE_RETOOLED
            if (PendingOrbitMaterials.Count != 0)
            {
                FlightAuxiliaryLifetime.PreserveLiveOrbitMaterials(unused);
                if (unused.Count == 0) yield break;
            }
#endif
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
#if KOE_RETOOLED
                PendingOrbitMaterials.Remove(material);
#endif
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

        static ColliderId GetColliderId(MeshCollider collider)
        {
#if KOE_RETOOLED
            return collider.GetEntityId();
#else
            return collider.GetInstanceID();
#endif
        }

        void BeginSceneChange(GameScenes destination)
        {
            if (Pending.Count != 0) ScheduleCleanup();
            if (!trackColliders) return;
            PreviousColliders.Clear();
            foreach (var quad in Resources.FindObjectsOfTypeAll<PQ>())
            {
                if (quad == null || quad.meshCollider == null) continue;
                PreviousColliders.Add(GetColliderId(quad.meshCollider));
                if (IsDormant(quad.meshCollider)) PendingQuads.Add(quad);
            }
            if (PendingQuads.Count != 0) ScheduleCleanup();
        }

        static void RetireCollider(PQ __0)
        {
            if (__0 != null && IsDormant(__0.meshCollider) &&
                PreviousColliders.Contains(GetColliderId(__0.meshCollider)))
            {
                PendingQuads.Add(__0);
                ScheduleCleanup();
            }
        }

#if !KOE_RETOOLED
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
#endif

        static void Report()
        {
#if KOE_RETOOLED
            quitting = true;
#endif
            Debug.Log("[StockOverEngineering] flight-resource-lifetime materials=" + materialsReleased +
#if KOE_RETOOLED
                " cameras=stock" +
#else
                " cameras=" + camerasReleased +
#endif
                " colliders=" + collidersReleased + " pending=" + Pending.Count);
        }
    }
}

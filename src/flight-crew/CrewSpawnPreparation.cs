// SPDX-License-Identifier: GPL-3.0-only
// Adapted from ShineFix Dynamic 2.0.11.
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace StockOverEngineering.CrewPause
{
    // Only unused native prefab instances are staged. Used crew avatars are never
    // recycled; _Spawn, InternalSeat and third-party Start hooks keep their work.
    internal sealed class CrewSpawnPreparation : MonoBehaviour
    {
        sealed class Pool
        {
            internal GameObject prefab;
            internal readonly Queue<GameObject> ready = new Queue<GameObject>();
            internal int demand;
        }

        const int Capacity = 32;
        static CrewSpawnPreparation current;
        internal static bool patchReady,
            staging;
        internal static int stagingAwakes;
        readonly Dictionary<GameObject, Pool> pools = new Dictionary<GameObject, Pool>();
        readonly Dictionary<ProtoCrewMember, Pool> crewPools =
            new Dictionary<ProtoCrewMember, Pool>();
        Vessel vessel;
        GameObject root;
        int count;
        bool failed;
        internal int prepared,
            takenPrepared,
            nativeInstantiations,
            discarded;
        internal double preparationMs;
        static bool Enabled
        {
            get
            {
                return CrewPauseFeature.Enabled
                    && patchReady
                    && HighLogic.LoadedSceneIsFlight;
            }
        }

        void Awake()
        {
            current = this;
        }

        static bool ActiveSeat(ProtoCrewMember crew)
        {
            InternalSeat seat = crew == null ? null : crew.seat;
            return seat != null
                && seat.internalProp != null
                && seat.internalProp.internalModel != null
                && seat.internalProp.internalModel.part != null
                && seat.internalProp.internalModel.part.vessel == FlightGlobals.ActiveVessel;
        }

        static bool External()
        {
            return CameraManager.Instance != null
                && CameraManager.Instance.currentCameraMode != CameraManager.CameraMode.IVA
                && CameraManager.Instance.currentCameraMode != CameraManager.CameraMode.Internal;
        }

        internal static GameObject Take(GameObject prefab, ProtoCrewMember crew)
        {
            CrewSpawnPreparation service = current;
            if (service == null || !HighLogic.LoadedSceneIsFlight || !ActiveSeat(crew))
                return UnityEngine.Object.Instantiate(prefab);
            if (service.vessel != FlightGlobals.ActiveVessel)
            {
                service.ResetPrepared();
                service.vessel = FlightGlobals.ActiveVessel;
            }
            Pool pool;
            if (!service.pools.TryGetValue(prefab, out pool))
            {
                pool = new Pool { prefab = prefab };
                service.pools.Add(prefab, pool);
            }
            Pool previous;
            if (!service.crewPools.TryGetValue(crew, out previous) || previous != pool)
            {
                if (previous != null)
                    previous.demand--;
                pool.demand++;
                service.crewPools[crew] = pool;
            }
            if (Enabled && !service.failed && External())
                while (pool.ready.Count > 0)
                {
                    GameObject actor = pool.ready.Dequeue();
                    service.count--;
                    if (actor == null)
                        continue;
                    // Parenting activates Awake/OnEnable at the same point as the
                    // original Instantiate, before native _Spawn assigns crew fields.
                    actor.transform.SetParent(null, false);
                    service.takenPrepared++;
                    return actor;
                }
            service.nativeInstantiations++;
            return UnityEngine.Object.Instantiate(prefab);
        }

        void Update()
        {
            if (!Enabled || FlightGlobals.ActiveVessel != vessel)
            {
                if (count > 0 || pools.Count > 0)
                {
                    ResetPrepared();
                    vessel = FlightGlobals.ActiveVessel;
                }
                return;
            }
            if (
                failed
                || !External()
                || FlightDriver.Pause
                || pools.Count == 0
                || count >= Capacity
            )
                return;
            Pool selected = null;
            float best = 0;
            int total = 0;
            foreach (Pool pool in pools.Values)
                total += Mathf.Max(0, pool.demand);
            int capacity = Mathf.Min(Capacity, total);
            if (count >= capacity)
                return;
            foreach (Pool pool in pools.Values)
            {
                if (pool.prefab == null || pool.demand <= 0)
                    continue;
                float wanted = capacity * (float)pool.demand / total,
                    deficit = wanted - pool.ready.Count;
                if (deficit > best)
                {
                    best = deficit;
                    selected = pool;
                }
            }
            if (selected == null)
                return;
            if (root == null)
            {
                root = new GameObject("SOE prepared crew (inactive)");
                root.SetActive(false);
                root.transform.SetParent(transform, false);
            }
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            GameObject clone = null;
            try
            {
                staging = true;
                int awakeBefore = stagingAwakes;
                clone = UnityEngine.Object.Instantiate(selected.prefab, root.transform, false);
                Kerbal actor = clone.GetComponent<Kerbal>();
                // Stock prefab assets carry a serialized placeholder ProtoCrewMember.
                // _Spawn replaces it before Start; non-null is not initialization.
                if (
                    actor == null
                    || actor.InPart != null
                    || clone.activeInHierarchy
                    || stagingAwakes != awakeBefore
                )
                    throw new InvalidOperationException("Native prefab initialized while staging");
                selected.ready.Enqueue(clone);
                count++;
                prepared++;
                clone = null;
            }
            catch (Exception e)
            {
                failed = true;
                if (clone != null)
                    Destroy(clone);
                ResetPrepared();
                Debug.LogWarning("[SOE CrewPause] Crew preparation disabled: " + e.Message);
            }
            finally
            {
                staging = false;
                preparationMs +=
                    (System.Diagnostics.Stopwatch.GetTimestamp() - start)
                    * 1000.0
                    / System.Diagnostics.Stopwatch.Frequency;
            }
            // One indivisible Instantiate per rendered frame. No warm-up burst,
            // prefab callbacks, RenderTextures or portrait registration here.
        }

        internal void ResetPrepared()
        {
            discarded += count;
            count = 0;
            pools.Clear();
            crewPools.Clear();
            if (root != null)
            {
                Destroy(root);
                root = null;
            }
        }

        void OnDestroy()
        {
            ResetPrepared();
            if (current == this)
                current = null;
        }
    }

    [HarmonyPatch(typeof(ProtoCrewMember), "_Spawn")]
    internal static class PreparedCrewInstantiate
    {
        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var code = new List<CodeInstruction>(instructions);
            int matches = 0;
            foreach (CodeInstruction i in code)
                if (IsInstantiate(i))
                    matches++;
            if (matches != 1)
            {
                Debug.LogWarning(
                    "[SOE CrewPause] Native crew Instantiate changed; preparation inactive."
                );
                return code;
            }
            CrewSpawnPreparation.patchReady = true;
            var result = new List<CodeInstruction>();
            foreach (CodeInstruction i in code)
            {
                if (!IsInstantiate(i))
                {
                    result.Add(i);
                    continue;
                }
                var crew = new CodeInstruction(OpCodes.Ldarg_0);
                crew.labels.AddRange(i.labels);
                crew.blocks.AddRange(i.blocks);
                result.Add(crew);
                result.Add(
                    new CodeInstruction(
                        OpCodes.Call,
                        AccessTools.Method(typeof(CrewSpawnPreparation), "Take")
                    )
                );
            }
            return result;
        }

        internal static bool IsInstantiate(CodeInstruction instruction)
        {
            MethodInfo method = instruction.operand as MethodInfo;
            return instruction.opcode == OpCodes.Call
                && method != null
                && method.DeclaringType == typeof(UnityEngine.Object)
                && method.Name == "Instantiate"
                && method.IsGenericMethod
                && method.GetGenericArguments()[0] == typeof(GameObject)
                && method.GetParameters().Length == 1;
        }
    }

    [HarmonyPatch(typeof(Kerbal), "Awake")]
    internal static class ObservePreparedCrewAwake
    {
        static void Prefix()
        {
            if (CrewSpawnPreparation.staging)
                CrewSpawnPreparation.stagingAwakes++;
        }
    }
}

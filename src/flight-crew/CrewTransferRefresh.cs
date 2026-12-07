// SPDX-License-Identifier: GPL-3.0-only
// Adapted from ShineFix Dynamic 2.0.11.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace StockOverEngineering.CrewPause
{
    // Native RemoveCrewmember/AddCrewmember already unseat and assign this crew
    // member. Only its new seat needs an avatar; unrelated IVA must survive.
    internal sealed class CrewTransferRefresh : MonoBehaviour
    {
        sealed class Change
        {
            internal ProtoCrewMember crew;
            internal Part from,
                to;
        }

        static readonly FieldInfo Source = AccessTools.Field(typeof(PartItemTransfer), "srcPart"),
            Target = AccessTools.Field(typeof(CrewTransfer), "tgtPart"),
            Crew = AccessTools.Field(typeof(CrewTransfer), "crew");
        static CrewTransferRefresh current;
        internal static long Completed;
        readonly Dictionary<CrewTransfer, Change> native = new Dictionary<CrewTransfer, Change>();
        readonly HashSet<ProtoCrewMember> portraitPending = new HashSet<ProtoCrewMember>();
        Vessel activeVessel;
        internal int targetedTransfers,
            avatarSpawns,
            nativeFallbacks;
        internal static bool beginPatchReady,
            finishPatchReady;
        readonly List<CrewTransfer> retired = new List<CrewTransfer>();

        void Awake()
        {
            current = this;
        }

        static bool Protected(Part part)
        {
            return CrewPauseFeature.FreeIvaLoaded && part != null && part.internalModel != null;
        }

        static bool Allowed(Change c, Vessel vessel)
        {
            return CrewPauseFeature.Enabled
                && HighLogic.LoadedSceneIsFlight
                && vessel != null
                && vessel == FlightGlobals.ActiveVessel
                && c != null
                && c.crew != null
                && c.from != null
                && c.to != null
                && c.from != c.to
                && c.from.vessel == vessel
                && c.to.vessel == vessel
                && c.to.protoModuleCrew.Contains(c.crew)
                && !c.from.protoModuleCrew.Contains(c.crew)
                && !Protected(c.from)
                && !Protected(c.to)
                && CameraManager.Instance != null
                && CameraManager.Instance.currentCameraMode != CameraManager.CameraMode.IVA
                && CameraManager.Instance.currentCameraMode != CameraManager.CameraMode.Internal;
        }

        static Change For(CrewTransfer transfer)
        {
            return Source == null || Target == null || Crew == null
                ? null
                : new Change
                {
                    crew = Crew.GetValue(transfer) as ProtoCrewMember,
                    from = Source.GetValue(transfer) as Part,
                    to = Target.GetValue(transfer) as Part,
                };
        }

        internal static bool PreservePortraits(
            GameEvents.HostedFromToAction<ProtoCrewMember, Part> change
        )
        {
            return CrewPauseFeature.Enabled
                && beginPatchReady
                && finishPatchReady
                && Allowed(
                    new Change
                    {
                        crew = change.host,
                        from = change.from,
                        to = change.to,
                    },
                    FlightGlobals.ActiveVessel
                );
        }

        internal static void Begin(Vessel vessel, CrewTransfer transfer)
        {
            Change change = For(transfer);
            if (
                current == null
                || !beginPatchReady
                || !finishPatchReady
                || !Allowed(change, vessel)
            )
            {
                if (current != null)
                    current.nativeFallbacks++;
                vessel.DespawnCrew();
                return;
            }
            current.native[transfer] = change;
            current.targetedTransfers++;
        }

        internal static void Finish(Vessel vessel, CrewTransfer transfer)
        {
            Change change;
            if (current == null || !current.native.TryGetValue(transfer, out change))
            {
                vessel.SpawnCrew();
                return;
            }
            current.native.Remove(transfer);
            current.Complete(change);
        }

        void Complete(Change c)
        {
            if (c.to == null || c.crew == null || !c.to.protoModuleCrew.Contains(c.crew))
                return;
            portraitPending.Add(c.crew);
            try
            {
                if (c.to.internalModel == null)
                    c.to.SpawnIVA();
                else
                {
                    InternalSeat seat = c.crew.seat;
                    if (
                        seat == null
                        || seat.crew != c.crew
                        || !c.to.internalModel.seats.Contains(seat)
                    )
                        throw new InvalidOperationException("Native destination seat changed");
                    if (seat.kerbalRef == null)
                    {
                        seat.SpawnCrew();
                        avatarSpawns++;
                    }
                    if (c.crew.KerbalRef == null || c.crew.KerbalRef.InPart != c.to)
                        throw new InvalidOperationException("Native destination avatar missing");
                }
                ++Completed;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[SOE CrewPause] Local crew refresh: " + e.Message);
                StartCoroutine(Recover(c.to));
            }
        }

        internal static void PortraitReady(Kerbal actor)
        {
            if (
                current == null
                || actor == null
                || actor.protoCrewMember == null
                || !current.portraitPending.Remove(actor.protoCrewMember)
            )
                return;
            var seat = actor.protoCrewMember.seat;
            if (seat != null && seat.kerbalRef == actor && seat.portraitCamera != null)
            {
                seat.UpdatePortraitOffset();
                seat.portraitCamera.transform.localRotation = seat.portraitCameraInitialRotation;
            }
            var gallery = KSP.UI.Screens.Flight.KerbalPortraitGallery.Instance;
            if (
                gallery != null
                && actor.InPart != null
                && actor.InPart.vessel == FlightGlobals.ActiveVessel
            )
                gallery.StartRefresh(actor.InPart.vessel);
        }

        IEnumerator Recover(Part part)
        {
            if (part == null)
                yield break;
            part.DespawnIVA();
            yield return null;
            if (part != null)
                part.SpawnIVA();
        }

        internal void ResetPending()
        {
            native.Clear();
            portraitPending.Clear();
            retired.Clear();
        }

        void LateUpdate()
        {
            Vessel vessel = HighLogic.LoadedSceneIsFlight ? FlightGlobals.ActiveVessel : null;
            if (!ReferenceEquals(activeVessel, vessel))
            {
                ResetPending();
                activeVessel = vessel;
            }
            if (native.Count == 0)
                return;
            retired.Clear();
            foreach (KeyValuePair<CrewTransfer, Change> item in native)
                if (item.Key == null)
                    retired.Add(item.Key);
            foreach (CrewTransfer transfer in retired)
            {
                Change c = native[transfer];
                native.Remove(transfer);
                Complete(c);
            }
            retired.Clear();
        }

        void OnDestroy()
        {
            ResetPending();
            if (current == this)
                current = null;
        }
    }

    internal static class CrewTransferInstructions
    {
        internal static IEnumerable<CodeInstruction> Replace(
            IEnumerable<CodeInstruction> input,
            string name,
            string replacement
        )
        {
            var code = new List<CodeInstruction>(input);
            MethodInfo original = AccessTools.Method(typeof(Vessel), name),
                method = AccessTools.Method(typeof(CrewTransferRefresh), replacement);
            int count = 0;
            foreach (CodeInstruction i in code)
                if (i.Calls(original))
                    count++;
            if (count != 1)
            {
                Debug.LogWarning(
                    "[SOE CrewPause] Native crew transfer shape changed; preserving " + name
                );
                return code;
            }
            if (replacement == "Begin")
                CrewTransferRefresh.beginPatchReady = true;
            else
                CrewTransferRefresh.finishPatchReady = true;
            var result = new List<CodeInstruction>();
            foreach (CodeInstruction i in code)
            {
                if (!i.Calls(original))
                {
                    result.Add(i);
                    continue;
                }
                var self = new CodeInstruction(OpCodes.Ldarg_0);
                self.labels.AddRange(i.labels);
                self.blocks.AddRange(i.blocks);
                result.Add(self);
                result.Add(new CodeInstruction(OpCodes.Call, method));
            }
            return result;
        }
    }

    [HarmonyPatch(typeof(CrewTransfer), "MoveCrewTo")]
    internal static class TargetedCrewDespawn
    {
        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            return CrewTransferInstructions.Replace(instructions, "DespawnCrew", "Begin");
        }
    }

    [HarmonyPatch(typeof(CrewTransfer), "waitAndCompleteTransfer")]
    internal static class TargetedCrewSpawn
    {
        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            return CrewTransferInstructions.Replace(instructions, "SpawnCrew", "Finish");
        }
    }

    [HarmonyPatch(typeof(KSP.UI.Screens.Flight.KerbalPortraitGallery), "onCrewTransferred")]
    internal static class PreserveUnchangedCrewPortraits
    {
        static readonly MethodInfo Refresh = AccessTools.Method(
            typeof(KSP.UI.Screens.Flight.KerbalPortraitGallery),
            "StartRefresh"
        );

        static bool Prefix(
            KSP.UI.Screens.Flight.KerbalPortraitGallery __instance,
            GameEvents.HostedFromToAction<ProtoCrewMember, Part> __0
        )
        {
            if (Refresh == null || !CrewTransferRefresh.PreservePortraits(__0))
                return true;
            // Native refresh already debounces a batch, removes invalid actors,
            // reconciles the crew list and retains unaffected portrait objects.
            Refresh.Invoke(__instance, new object[] { FlightGlobals.ActiveVessel });
            return false;
        }
    }
}

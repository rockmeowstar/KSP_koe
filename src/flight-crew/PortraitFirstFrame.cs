using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace StockOverEngineering.CrewPause
{
    internal static class PortraitFirstFrame
    {
        private delegate void UpdateOverlay(Kerbal actor);
        private static Func<Kerbal, Kerbal.States> readState;
        private static Action<Kerbal, Kerbal.States> writeState;
        private static UpdateOverlay updateOverlay;

        internal static bool Attach(Harmony harmony)
        {
#if KOE_RETOOLED
            var rendered = AccessTools.DeclaredMethod(typeof(Kerbal), "HideHeadAfterPortrait", Type.EmptyTypes);
            var overlay = AccessTools.DeclaredMethod(typeof(Kerbal), "CameraOverlayUpdate", Type.EmptyTypes);
            var field = AccessTools.DeclaredField(typeof(Kerbal), "state");
            if (rendered == null || overlay == null || field == null ||
                field.FieldType != typeof(Kerbal.States) || Harmony.GetPatchInfo(rendered) != null)
                return false;
#else
            var avatar = AccessTools.DeclaredMethod(typeof(Kerbal), "kerbalAvatarUpdate");
            var seat = AccessTools.DeclaredMethod(typeof(Kerbal), "kerbalSeatCamUpdate");
            var overlay = AccessTools.DeclaredMethod(typeof(Kerbal), "CameraOverlayUpdate");
            var field = AccessTools.DeclaredField(typeof(Kerbal), "state");
            if (overlay == null || field == null || field.FieldType != typeof(Kerbal.States) ||
                !CanPatch(avatar, "Render") || !CanPatch(seat, "RenderDontRestore"))
                return false;
#endif

            var get = new DynamicMethod("ReadPortraitState", typeof(Kerbal.States),
                new[] { typeof(Kerbal) }, typeof(Kerbal), true);
            var il = get.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, field);
            il.Emit(OpCodes.Ret);
            readState = (Func<Kerbal, Kerbal.States>)get.CreateDelegate(typeof(Func<Kerbal, Kerbal.States>));
            var set = new DynamicMethod("WritePortraitState", typeof(void),
                new[] { typeof(Kerbal), typeof(Kerbal.States) }, typeof(Kerbal), true);
            il = set.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Stfld, field);
            il.Emit(OpCodes.Ret);
            writeState = (Action<Kerbal, Kerbal.States>)set.CreateDelegate(typeof(Action<Kerbal, Kerbal.States>));
            updateOverlay = (UpdateOverlay)Delegate.CreateDelegate(typeof(UpdateOverlay), overlay);
            var own = typeof(PortraitFirstFrame);
#if KOE_RETOOLED
            harmony.Patch(rendered, postfix: new HarmonyMethod(own, "AfterRetooledRender"));
#else
            harmony.Patch(avatar, transpiler: new HarmonyMethod(own, "AfterAvatarRender"));
            harmony.Patch(seat, transpiler: new HarmonyMethod(own, "AfterSeatRender"));
#endif
            return true;
        }

#if KOE_RETOOLED
        private static void AfterRetooledRender(Kerbal __instance) { Reveal(__instance); }
#else
        private static bool CanPatch(MethodInfo target, string render)
        {
            return target != null && Harmony.GetPatchInfo(target) == null &&
                FindRestore(PatchProcessor.GetOriginalInstructions(target), render) >= 0;
        }

        private static int FindRestore(IList<CodeInstruction> code, string render)
        {
            var camera = AccessTools.Method(typeof(Camera), render, Type.EmptyTypes);
            var restore = AccessTools.Method(typeof(FieldInfo), "SetValue", new[] { typeof(object), typeof(object) });
            var canvas = AccessTools.DeclaredField(typeof(Kerbal), "canvasWillRenderCanvasesFieldInfo");
            if (camera == null || restore == null || canvas == null || code.Count(i => i.Calls(camera)) != 1)
                return -1;
            for (int i = 0; i + 6 < code.Count; ++i)
            {
                // Match the render and the immediately following restoration of Canvas handlers.
                if (!code[i].Calls(camera) || code[i + 1].opcode != OpCodes.Ldarg_0 ||
                    code[i + 2].opcode != OpCodes.Ldfld || !Equals(code[i + 2].operand, canvas) ||
                    !code[i + 4].IsLdloc() || !code[i + 5].Calls(restore))
                    continue;
                if (code[i + 3].opcode == OpCodes.Ldnull &&
                    (code[i + 6].opcode == OpCodes.Leave || code[i + 6].opcode == OpCodes.Leave_S))
                    return i + 5;
            }
            return -1;
        }

        private static IEnumerable<CodeInstruction> AfterAvatarRender(IEnumerable<CodeInstruction> input)
        {
            return Rewrite(input, "Render");
        }

        private static IEnumerable<CodeInstruction> AfterSeatRender(IEnumerable<CodeInstruction> input)
        {
            return Rewrite(input, "RenderDontRestore");
        }

        private static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> input, string render)
        {
            var code = new List<CodeInstruction>(input);
            int restored = FindRestore(code, render);
            if (restored < 0) return code;
            code.Insert(restored + 1, new CodeInstruction(OpCodes.Ldarg_0));
            code.Insert(restored + 2, new CodeInstruction(OpCodes.Call,
                AccessTools.DeclaredMethod(typeof(PortraitFirstFrame), "Reveal")));
            return code;
        }
#endif

        private static void Reveal(Kerbal actor)
        {
            if (readState(actor) != Kerbal.States.NO_SIGNAL ||
#if !KOE_RETOOLED
                !CrewPauseFeature.Enabled ||
#endif
                actor.protoCrewMember == null ||
                actor.protoCrewMember.rosterStatus == ProtoCrewMember.RosterStatus.Dead)
                return;

            writeState(actor, Kerbal.States.ALIVE);
            updateOverlay(actor);
            if (Environment.GetEnvironmentVariable("SOE_VERIFY_PORTRAIT_FIRST_FRAME") == "1")
                Debug.Log("[SOE CrewPause] Released startup overlay after native portrait render: " +
                    actor.protoCrewMember.name + " frame=" + Time.frameCount);
        }
    }
}

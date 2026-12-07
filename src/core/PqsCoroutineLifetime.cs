using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace StockOverEngineering
{
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public sealed class PqsCoroutineLifetime : MonoBehaviour
    {
        const string Owner = "StockOverEngineering.Stock.PqsCoroutineLifetime";
        static readonly ConditionalWeakTable<PQS, SphereRoutines> Routines =
            new ConditionalWeakTable<PQS, SphereRoutines>();
        static readonly MethodInfo StartRoutine = AccessTools.Method(
            typeof(MonoBehaviour), "StartCoroutine", new[] { typeof(IEnumerator) });
        static readonly MethodInfo StopByName = AccessTools.Method(
            typeof(MonoBehaviour), "StopCoroutine", new[] { typeof(string) });
        static int started, stopped, replaced;

        sealed class SphereRoutines
        {
            public SphereRoutines() { }

            public IEnumerator Update;
            public IEnumerator WaitForReset;
        }

        void Awake()
        {
            var harmony = new Harmony(Owner);
            try
            {
                var sphere = typeof(PQS);
                var start = AccessTools.DeclaredMethod(sphere, "StartSphere", new[] { typeof(bool) });
                var resetAndWait = AccessTools.DeclaredMethod(sphere, "ResetAndWait", Type.EmptyTypes);
                var reset = AccessTools.DeclaredMethod(sphere, "ResetSphere", Type.EmptyTypes);
                var forceStart = AccessTools.DeclaredMethod(sphere, "ForceStart", Type.EmptyTypes);
                var destroy = AccessTools.DeclaredMethod(sphere, "OnDestroy", Type.EmptyTypes);
                if (start == null || resetAndWait == null || reset == null || forceStart == null ||
                    destroy == null || destroy.IsStatic || destroy.ReturnType != typeof(void) ||
                    StartRoutine == null || StopByName == null)
                    throw new NotSupportedException("Stock PQS coroutine entry points are unavailable");

                bool communityStart = HasCommunityFix(start, "PQS_StartSphere_Transpiler");
                bool communityWait = HasCommunityFix(resetAndWait, "PQS_ResetAndWait_Transpiler");
                if (communityStart != communityWait)
                    throw new NotSupportedException("KSPCF PQSCoroutineLeak is only partially installed");
                if (communityStart)
                {
                    Debug.Log("[StockOverEngineering] KSPCF PQSCoroutineLeak already handles PQS coroutine lifetime.");
                    return;
                }

                var transpiler = new HarmonyMethod(typeof(PqsCoroutineLifetime), "BindCoroutineHandles");
                foreach (var method in new[] { start, resetAndWait, reset, forceStart })
                    harmony.Patch(method, transpiler: transpiler);
                harmony.Patch(destroy, postfix: new HarmonyMethod(typeof(PqsCoroutineLifetime), "ForgetSphere"));
                Application.quitting += Report;
                Debug.Log("[StockOverEngineering] PQS coroutine lifetime installed.");
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(Owner);
                Debug.LogWarning("[StockOverEngineering] PQS coroutine lifetime unavailable: " + error);
            }
            finally
            {
                Destroy(this);
            }
        }

        static bool HasCommunityFix(MethodBase target, string expectedPatch)
        {
            var patches = Harmony.GetPatchInfo(target);
            if (patches == null) return false;
            foreach (var patch in patches.Transpilers)
            {
                var method = patch.PatchMethod;
                var declaringType = method.DeclaringType;
                if (method.Name == expectedPatch && declaringType != null &&
                    declaringType.FullName == "KSPCommunityFixes.Performance.PQSCoroutineLeak" &&
                    declaringType.Assembly.GetName().Name == "KSPCommunityFixes")
                    return true;
            }
            return false;
        }

        static IEnumerable<CodeInstruction> BindCoroutineHandles(
            IEnumerable<CodeInstruction> source, MethodBase original)
        {
            string helper;
            MethodInfo oldCall;
            int expected;
            switch (original.Name)
            {
                case "StartSphere":
                    helper = "StartSphereUpdate";
                    oldCall = StartRoutine;
                    expected = 1;
                    break;
                case "ResetAndWait":
                    helper = "StartResetWait";
                    oldCall = StartRoutine;
                    expected = 1;
                    break;
                default:
                    helper = "StopRoutine";
                    oldCall = StopByName;
                    expected = original.Name == "ResetSphere" ? 2 : 1;
                    break;
            }

            var replacement = AccessTools.DeclaredMethod(typeof(PqsCoroutineLifetime), helper);
            var code = new List<CodeInstruction>();
            int changed = 0;
            foreach (var instruction in source)
            {
                var copy = new CodeInstruction(instruction);
                if (copy.Calls(oldCall))
                {
                    copy.opcode = OpCodes.Call;
                    copy.operand = replacement;
                    changed++;
                }
                code.Add(copy);
            }
            if (changed != expected)
                throw new NotSupportedException("Unexpected coroutine call sites in " + original.Name);
            return code;
        }

        static Coroutine StartSphereUpdate(PQS sphere, IEnumerator routine)
        {
            return Start(sphere, ref Routines.GetOrCreateValue(sphere).Update, routine);
        }

        static Coroutine StartResetWait(PQS sphere, IEnumerator routine)
        {
            return Start(sphere, ref Routines.GetOrCreateValue(sphere).WaitForReset, routine);
        }

        static Coroutine Start(PQS sphere, ref IEnumerator running, IEnumerator next)
        {
            if (Stop(sphere, ref running)) replaced++;
            running = next;
            try
            {
                var handle = sphere.StartCoroutine(next);
                started++;
                return handle;
            }
            catch
            {
                if (ReferenceEquals(running, next)) running = null;
                throw;
            }
        }

        static bool Stop(PQS sphere, ref IEnumerator running)
        {
            var previous = running;
            if (previous == null) return false;
            running = null;
            sphere.StopCoroutine(previous);
            stopped++;
            return true;
        }

        static void StopRoutine(PQS sphere, string name)
        {
            SphereRoutines routines;
            if (Routines.TryGetValue(sphere, out routines))
            {
                if (name == "UpdateSphere") Stop(sphere, ref routines.Update);
                if (name == "ResetAndWaitCoroutine") Stop(sphere, ref routines.WaitForReset);
            }
            sphere.StopCoroutine(name);
        }

        static void Report()
        {
            Debug.Log("[StockOverEngineering] PQS coroutine handles started=" + started +
                " stopped=" + stopped + " replaced=" + replaced);
        }

        static void ForgetSphere(PQS __instance)
        {
            Routines.Remove(__instance);
        }
    }
}

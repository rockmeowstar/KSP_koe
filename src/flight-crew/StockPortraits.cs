using System;
using System.Collections;
using System.Diagnostics;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using KerbalOverEngineering.Options;
using KSP.UI.Screens.Flight;
using KSP.UI.Util;
using UnityEngine;
using Debug = UnityEngine.Debug;

[assembly: AssemblyVersion("1.0.0.0")]

namespace KerbalOverEngineering.Portraits
{
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class PortraitFrameFix : MonoBehaviour
    {
        private const string Owner = "KerbalOverEngineering.PortraitFrameFix";
        private const string FullRate = "Stock.PortraitFullRate";
        private static readonly PortraitRenderBudget Budget = new PortraitRenderBudget();
        private static Func<object, KerbalPortrait> readCabinPortrait;
        private static Func<object, KerbalPortrait> readEvaPortrait;
        private static bool fast = true;

        internal static long RenderUpdates { get; private set; }
        internal static long DeferredUpdates { get; private set; }
        internal static long HiddenSkips { get; private set; }

        public void Awake()
        {
            if (!Soe.Menu.StartupOptions.Enabled("portraits"))
            {
                Soe.Menu.StartupOptions.Disarm(this);
                return;
            }

            var harmony = new Harmony(Owner);
            try
            {
                readCabinPortrait = BindPortrait(typeof(Kerbal));
                readEvaPortrait = BindPortrait(typeof(KerbalEVA));
                var wrapper = new HarmonyMethod(typeof(PortraitFrameFix), nameof(Wrap));
                harmony.Patch(FindCycle(typeof(Kerbal)), postfix: wrapper);
                harmony.Patch(FindCycle(typeof(KerbalEVA)), postfix: wrapper);
                LiveOptions.Register(FullRate, true, SetFast);
                Debug.Log("[PortraitFrameFix] Enabled: stock visibility and budgeted visible portrait updates.");
            }
            catch (Exception error)
            {
                LiveOptions.Unregister(FullRate);
                harmony.UnpatchAll(Owner);
                Debug.LogError("[PortraitFrameFix] Disabled: " + error);
            }

            PortraitTooltipOptimization.Install();
            Destroy(this);
        }

        private static bool SetFast(bool enabled)
        {
            fast = enabled;
            return true;
        }

        internal static MethodInfo FindCycle(Type type)
        {
            var method = AccessTools.DeclaredMethod(type, "kerbalAvatarUpdateCycle", Type.EmptyTypes);
            if (method == null || method.IsStatic || method.ReturnType != typeof(IEnumerator))
                throw new MissingMethodException(type.Name, "kerbalAvatarUpdateCycle");
            return method;
        }

        internal static Func<object, KerbalPortrait> BindPortrait(Type type)
        {
            var field = AccessTools.Field(type, "portrait");
            if (field == null || field.IsStatic || field.FieldType != typeof(KerbalPortrait))
                throw new MissingFieldException(type.Name, "portrait");

            var method = new DynamicMethod("KOE_ReadPortrait", typeof(KerbalPortrait), new[] { typeof(object) }, type, true);
            var il = method.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Castclass, field.DeclaringType);
            il.Emit(OpCodes.Ldfld, field);
            il.Emit(OpCodes.Ret);
            return (Func<object, KerbalPortrait>)method.CreateDelegate(typeof(Func<object, KerbalPortrait>));
        }

        private static void Wrap(object __instance, ref IEnumerator __result)
        {
            if (__result != null)
                __result = RunPortrait((UnityEngine.Object)__instance, __result,
                    __instance is Kerbal ? readCabinPortrait : readEvaPortrait);
        }

        private static bool Visible(KerbalPortrait portrait)
        {
            if (portrait == null)
                return true;
            if (!portrait.isActiveAndEnabled)
                return false;

            var detector = portrait.rectContainment;
            if (detector != null && detector.isActiveAndEnabled && detector.container != null &&
                detector.Level == RectUtil.ContainmentLevel.None)
                return false;

            var image = portrait.portrait;
            return image == null || (image.isActiveAndEnabled && image.color.a > 0 && image.canvasRenderer.GetInheritedAlpha() > 0);
        }

        private static IEnumerator RunPortrait(UnityEngine.Object actor, IEnumerator original, Func<object, KerbalPortrait> readPortrait)
        {
            var ticket = new PortraitRenderBudget.Ticket();
            try
            {
                while (actor != null)
                {
                    if (!Visible(readPortrait(actor)))
                    {
                        Budget.Cancel(ticket);
                        HiddenSkips++;
                        yield return null;
                        continue;
                    }

                    bool fullRate = fast;
                    if (fullRate && !Budget.TryBegin(ticket, Time.frameCount, Time.unscaledDeltaTime))
                    {
                        DeferredUpdates++;
                        yield return null;
                        continue;
                    }

                    bool moved;
                    if (fullRate)
                    {
                        long started = Stopwatch.GetTimestamp();
                        try
                        {
                            moved = original.MoveNext();
                            if (moved)
                                RenderUpdates++;
                        }
                        finally
                        {
                            Budget.End(ticket, Stopwatch.GetTimestamp() - started);
                        }
                    }
                    else
                    {
                        Budget.Cancel(ticket);
                        moved = original.MoveNext();
                    }

                    if (!moved)
                        yield break;
                    object wait = original.Current;
                    yield return fullRate && wait is WaitForSeconds ? null : wait;
                }
            }
            finally
            {
                Budget.Cancel(ticket);
                var disposable = original as IDisposable;
                if (disposable != null)
                    disposable.Dispose();
            }
        }
    }
}

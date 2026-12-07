using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Soe.Menu;
using UnityEngine;
using Object = UnityEngine.Object;

namespace StockOverEngineering
{
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public sealed class FireflyWindowLifetime : MonoBehaviour
    {
        private const string Owner = "StockOverEngineering.FireflyWindowLifetime";
#if SOE_LEGACY_FIREFLY_LOADING
        private const string Option = "loading";
#else
        private const string Option = StartupOptions.FireflyEffects;
#endif
        private static readonly ConditionalWeakTable<object, List<object>> WindowsByManager =
            new ConditionalWeakTable<object, List<object>>();
        private static FieldInfo allWindows, editor, picker, sliders;
        private static FieldInfo[] textures;
        private static int windowsReleased, texturesReleased;

        private void Awake()
        {
            if (StartupOptions.Enabled(Option))
                foreach (var loaded in AssemblyLoader.loadedAssemblies)
                    if (loaded.assembly.GetName().Name == "Firefly")
                    {
                        Install(loaded.assembly);
                        break;
                    }
            Destroy(this);
        }

        private static void Install(Assembly assembly)
        {
            var harmony = new Harmony(Owner);
            try
            {
                var manager = assembly.GetType("Firefly.GUI.WindowManager", true);
                var window = assembly.GetType("Firefly.GUI.Window", true);
                var colorPicker = assembly.GetType("Firefly.GUI.ColorPickerWindow", true);
                var awake = AccessTools.DeclaredMethod(manager, "Awake", Type.EmptyTypes);
                var destroy = AccessTools.DeclaredMethod(manager, "OnDestroy", Type.EmptyTypes);
                var open = AccessTools.DeclaredMethod(colorPicker, "Open");
                if (!MethodContract.Matches(awake, "EECCF357CD6063881043E366A62E4E1AFA0D5DA6E914F3D5F9531F86FD19F08E") ||
                    !MethodContract.Matches(destroy, "584DC36A40AA35D4C54C9493076D62D1B7E2599B0A6BED6DAAE5D2721C6C127F") ||
                    !MethodContract.Matches(open, "8150A032AF64624E2E24F1A4B3786347727A315AF484F6EA5316B0335C7AE6C2"))
                    throw new NotSupportedException("Firefly GUI window ownership callbacks changed.");
                allWindows = AccessTools.DeclaredField(window, "AllWindows");
                editor = AccessTools.DeclaredField(manager, "effectEditor");
                picker = AccessTools.DeclaredField(editor.FieldType, "colorPicker");
                sliders = AccessTools.DeclaredField(colorPicker, "sliderTex");
                var names = new[] { "hueTex", "pickerTex", "colorTex", "hueSelectorTex", "pickerSelectorTex" };
                textures = Array.ConvertAll(names, name => AccessTools.DeclaredField(colorPicker, name));

                harmony.Patch(awake,
                    prefix: Hook("BeforeAwake"), postfix: Hook("AfterAwake"));
                harmony.Patch(destroy, postfix: Hook("AfterDestroy"));
                harmony.Patch(open, prefix: Hook("BeforeOpen"));
                Application.quitting += Report;
                Debug.Log("[SOE Firefly Windows] Installed.");
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(Owner);
                Debug.LogWarning("[SOE Firefly Windows] " + error.Message);
            }
        }

        private static HarmonyMethod Hook(string method)
        {
            return new HarmonyMethod(typeof(FireflyWindowLifetime), method);
        }

        private static IList Windows
        {
            get { return (IList)allWindows.GetValue(null); }
        }

        private static void BeforeAwake(out HashSet<object> __state)
        {
            __state = new HashSet<object>();
            foreach (var window in Windows) __state.Add(window);
        }

        private static void AfterAwake(object __instance, HashSet<object> __state)
        {
            var owned = WindowsByManager.GetOrCreateValue(__instance);
            foreach (var window in Windows)
                if (!__state.Contains(window)) owned.Add(window);
        }

        private static void AfterDestroy(object __instance)
        {
            var owner = editor.GetValue(__instance);
            var colorPicker = owner == null ? null : picker.GetValue(owner);
            if (colorPicker != null) ReleaseTextures(colorPicker);

            List<object> owned;
            if (!WindowsByManager.TryGetValue(__instance, out owned)) return;
            foreach (var window in owned)
                if (Windows.Contains(window))
                {
                    // The reviewed Window.OnDestroy only removes this instance from AllWindows.
                    Windows.Remove(window);
                    windowsReleased++;
                }
            WindowsByManager.Remove(__instance);
        }

        private static void BeforeOpen(object __instance)
        {
            ReleaseTextures(__instance);
        }

        private static void ReleaseTextures(object colorPicker)
        {
            foreach (var field in textures)
            {
                Release(field.GetValue(colorPicker) as Texture2D);
                field.SetValue(colorPicker, null);
            }
            var current = (Texture2D[])sliders.GetValue(colorPicker);
            if (current == null) return;
            foreach (var texture in current) Release(texture);
            Array.Clear(current, 0, current.Length);
        }

        private static void Release(Texture2D owned)
        {
            if (owned == null) return;
            Object.Destroy(owned);
            texturesReleased++;
        }

        private static void Report()
        {
            Debug.Log("[SOE Firefly Windows] windows=" + windowsReleased + " textures=" + texturesReleased);
        }
    }
}

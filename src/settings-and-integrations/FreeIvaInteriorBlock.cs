using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Soe.Menu
{
    // FreeIVA and ShineFix stay optional. Bind once, without a plugin assembly reference.
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public sealed class FreeIvaInteriorBlock : MonoBehaviour
    {
        private static Func<InternalModel, InternalModule> forModel;
        private static Func<InternalModule> current;
        private static Func<MonoBehaviour> addon;
        private static AccessTools.FieldRef<MonoBehaviour, bool> buckled;
        private static AccessTools.FieldRef<MonoBehaviour, MonoBehaviour> controller;
        private static FieldInfo hatches;
        private static PropertyInfo secondary, connected, centrifuge;
        private static FreeIvaInteriorBlock flight;
        private static bool installed;
        private static Func<InternalModel, bool> shineOwns;
        private static Func<bool> shineWalking;

        private readonly HashSet<InternalModule> sleeping = new HashSet<InternalModule>();
        private readonly HashSet<InternalModel> hiddenPanels = new HashSet<InternalModel>();
        private readonly HashSet<InternalModel> block = new HashSet<InternalModel>();
        private readonly Queue<InternalModule> pending = new Queue<InternalModule>();
        private readonly List<Renderer> hidden = new List<Renderer>();
        private readonly List<Renderer> scratch = new List<Renderer>();
        private Vessel vessel;
        private FreeIvaPortalView portals;
        private InternalModule root;
        private bool dirty;

        internal static void Install(Harmony harmony)
        {
            var module = AccessTools.TypeByName("FreeIva.InternalModuleFreeIva");
            var core = AccessTools.TypeByName("FreeIva.FreeIva");
            var player = AccessTools.TypeByName("FreeIva.KerbalIvaAddon");
            var hatch = AccessTools.TypeByName("FreeIva.FreeIvaHatch");
            var update = AccessTools.DeclaredMethod(module, "Update");
            var connect = AccessTools.DeclaredMethod(hatch, "CheckForConnection");
            var refresh = AccessTools.DeclaredMethod(module, "RefreshInternals");
            if (!MethodContract.Matches(update, "9F23329357AACFA02FD8DD046360BF774427F3CCBA5AA4D379CE0148BA7325A6")
                || !MethodContract.Matches(connect, "BD88B8697CA7FFB58F90D11B57B6D55A62C935F90236DE8FC7BE3E6FDDA51E2F")
                || !MethodContract.Matches(refresh, "92D66AC02590A1CB153BE3376CDF0E5A731EC4C2CB59606D8418357B5ECAD328"))
                throw new NotSupportedException("Unreviewed FreeIVA interior lifecycle");

            forModel = (Func<InternalModel, InternalModule>)Delegate.CreateDelegate(typeof(Func<InternalModel, InternalModule>),
                AccessTools.DeclaredMethod(module, "GetForModel", new[] { typeof(InternalModel) }));
            current = (Func<InternalModule>)Delegate.CreateDelegate(typeof(Func<InternalModule>),
                AccessTools.PropertyGetter(core, "CurrentInternalModuleFreeIva"));
            addon = (Func<MonoBehaviour>)Delegate.CreateDelegate(typeof(Func<MonoBehaviour>),
                AccessTools.PropertyGetter(player, "Instance"));
            buckled = AccessTools.FieldRefAccess<MonoBehaviour, bool>(AccessTools.Field(player, "buckled"));
            controller = AccessTools.FieldRefAccess<MonoBehaviour, MonoBehaviour>(AccessTools.Field(player, "KerbalIva"));
            hatches = AccessTools.Field(module, "Hatches");
            secondary = AccessTools.Property(module, "SecondaryInternalModel");
            connected = AccessTools.Property(hatch, "ConnectedHatch");
            centrifuge = AccessTools.Property(module, "Centrifuge");
            if (hatches == null || secondary == null || connected == null || centrifuge == null)
                throw new MissingMemberException("FreeIVA block");
            var type = typeof(FreeIvaInteriorBlock);
            harmony.Patch(update, prefix: new HarmonyMethod(type, nameof(ShouldSync)));
            harmony.Patch(refresh, postfix: new HarmonyMethod(type, nameof(Invalidate)));
            // RefreshConnection only schedules work. The paired link is written after a yield.
            harmony.Patch(AccessTools.EnumeratorMoveNext(connect), postfix: new HarmonyMethod(type, nameof(ConnectionStep)));
            installed = true;
        }


        // Only the reviewed stateless display callbacks below. Never suppress
        // InternalModel/prop dispatch, input, events or integrators with smoothed needles.
        internal static void InstallGauges(Harmony harmony)
        {
            if (!installed) throw new NotSupportedException("No compatible interior block");
            var prefix = new HarmonyMethod(typeof(FreeIvaInteriorBlock), nameof(GaugeVisible));
            int patched = 0;
            if (PatchDisplay(harmony, prefix, typeof(InternalModule).Assembly, "InternalNavBall",
                "7B3ACAA077373E201ACA72E485ED67626FA62E15BBD4E11B0F458A383EE210E0")) patched++;
            if (PatchDisplay(harmony, prefix, typeof(InternalModule).Assembly, "InternalLeverThrottle",
                "4C4B8D1763A1DBE56FC384A88267563DA6D18F10C81DC44F8FBB6F2825F3C6FD")) patched++;
            if (PatchDisplay(harmony, prefix, typeof(InternalModule).Assembly, "InternalIndicatorPanel",
                "32BBA0DA0CF11F12311D39C3F29B23AD4FE8562F51BE0E2565C9B699E4F3FD65")) patched++;

            // FAR's display reads the formatted velocity. Its flight solver and
            // GetVelocityDisplayString remain unchanged. Never patch the base by inheritance.
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (assembly.GetName().Name != "FerramAerospaceResearch") continue;
                if (Harmony.GetPatchInfo(typeof(InternalSpeed).GetMethod("OnUpdate")) == null &&
                    PatchDisplay(harmony, prefix, assembly,
                        "FerramAerospaceResearch.FARGUI.FARFlightGUI.InternalSpeedFAR",
                        "C389F2D11AF893FAF697FD0A043D125B5BA08C90AF457CDE0D870E54AEFE513B")) patched++;
                break;
            }
            if (patched == 0) throw new NotSupportedException("No compatible displays available");
            Debug.Log("[KOE FreeIVA] Display hooks: " + patched);
        }

        private static bool PatchDisplay(Harmony harmony, HarmonyMethod prefix, Assembly assembly, string name, string hash)
        {
            var type = assembly.GetType(name, false);
            if (type == null || !typeof(InternalModule).IsAssignableFrom(type)) return false;
            var method = AccessTools.DeclaredMethod(type, "OnUpdate", Type.EmptyTypes);
            if (!MethodContract.Matches(method, hash) || Harmony.GetPatchInfo(method) != null) return false;
            harmony.Patch(method, prefix: prefix);
            return true;
        }

        private static bool GaugeVisible(InternalModule __instance, MethodBase __originalMethod)
        {
            // A mod can inherit the stock method or move a prop between cabins.
            // Check the actual owner, never the prop's original location.
            var session = flight;
            if (ReferenceEquals(session, null) || (session.hiddenPanels.Count == 0 && session.portals == null) ||
                __instance.GetType() != __originalMethod.DeclaringType) return true;
            var prop = __instance.internalProp;
            if (prop == null) return true;
            if (session.hiddenPanels.Contains(prop.internalModel)) return false;
            return session.portals == null || !session.portals.Defer(__instance, prop);
        }

        private static bool ShouldSync(InternalModule __instance)
        {
            return ReferenceEquals(flight, null) || !flight.sleeping.Contains(__instance);
        }

        private static void Invalidate()
        {
            if (flight != null) flight.dirty = true;
        }

        private static void ConnectionStep(bool __result)
        {
            if (!__result) Invalidate();
        }

        private static void BindBridge()
        {
            // ShineFix may reserve additional models (e.g. a rotating shell). Its
            // published block always wins. No hard reference to either plugin.
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (assembly.GetName().Name != "ShineFix.Dynamic") continue;
                var runtime = assembly.GetType("ShineFix.Runtime", false);
                if (runtime == null) return;
                var contains = runtime.GetMethod("InFreeIvaBlock", new[] { typeof(InternalModel) });
                var active = runtime.GetProperty("FreeIvaSessionActive");
                if (contains == null || active == null) return;
                shineOwns = (Func<InternalModel, bool>)Delegate.CreateDelegate(
                    typeof(Func<InternalModel, bool>), contains, false);
                shineWalking = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), active.GetGetMethod(), false);
                return;
            }
        }

        private void Start()
        {
            if (!installed) { enabled = false; return; }
            try { BindBridge(); }
            catch (Exception e)
            {
                Debug.LogWarning("[KOE FreeIVA] Cannot read ShineFix block: " + e.Message);
                enabled = false;
                return;
            }
            if (StartupOptions.Enabled(StartupOptions.FreeIvaPortals))
            {
                try
                {
                    FreeIvaPortalView.Bind(forModel.Method.DeclaringType, connected.DeclaringType);
                    portals = new FreeIvaPortalView();
                    Camera.onPreCull += BeforeView;
                    Camera.onPostRender += AfterView;
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[KOE FreeIVA] Hatch visibility unavailable: " + e.Message);
                }
            }
            flight = this;
            GameEvents.onVesselWasModified.Add(Modified);
        }

        private void BeforeView(Camera camera)
        {
            if (portals == null || dirty || root == null) return;
            try
            {
                var pilot = addon();
                if (pilot != null && !buckled(pilot) && vessel == FlightGlobals.ActiveVessel)
                    portals.Begin(camera, current());
            }
            catch (Exception error) { StopPortals(error); }
        }

        private void AfterView(Camera camera)
        {
            if (portals != null) portals.End(camera);
        }

        private void StopPortals(Exception error = null)
        {
            if (portals == null) return;
            Camera.onPreCull -= BeforeView;
            Camera.onPostRender -= AfterView;
            if (error == null) portals.Clear();
            else portals.Suspend(error);
            portals = null;
        }

        private void Modified(Vessel changed)
        {
            if (changed == vessel) dirty = true;
        }

        private void OnDisable()
        {
            if (!ReferenceEquals(flight, this)) return;
            StopPortals();
            flight = null;
            shineOwns = null;
            shineWalking = null;
            GameEvents.onVesselWasModified.Remove(Modified);
            Restore();
        }

        internal static bool Walking => !ReferenceEquals(flight, null) && !ReferenceEquals(flight.root, null);

        private void Restore()
        {
            portals?.Clear();
            FreeIvaSpeedReadout.Clear();
            sleeping.Clear();
            hiddenPanels.Clear();
            foreach (var renderer in hidden)
                if (renderer != null) renderer.forceRenderingOff = false;
            hidden.Clear();
            scratch.Clear();
            block.Clear();
            pending.Clear();
            root = null;
            vessel = null;
        }

        private void LateUpdate()
        {
            try
            {
                portals?.BeginLateFrame();
                var manager = CameraManager.Instance;
                var pilot = addon();
                var active = FlightGlobals.ActiveVessel;
                if (manager == null || (manager.currentCameraMode != CameraManager.CameraMode.IVA &&
                    manager.currentCameraMode != CameraManager.CameraMode.Internal) ||
                    pilot == null || buckled(pilot) || active == null || active.packed)
                {
                    if (!ReferenceEquals(root, null)) Restore();
                    return;
                }
                var walker = controller(pilot);
                var seed = current();
                if (walker == null || !walker.gameObject.activeInHierarchy || seed == null ||
                    seed.part == null || seed.part.vessel != active || !seed.isActiveAndEnabled)
                {
                    Restore();
                    return;
                }
                if (!dirty && ReferenceEquals(vessel, active) &&
                    (ReferenceEquals(root, seed) || block.Contains(seed.internalModel)))
                {
                    root = seed;
                    return;
                }
                Restore();
                dirty = false;
                vessel = active;
                root = seed;
                Collect();
                if (portals != null)
                {
                    try { portals.Finish(hatches, connected, secondary, centrifuge); }
                    catch (Exception e) { StopPortals(e); }
                }
                bool bridge = shineWalking != null && shineOwns != null && shineWalking();
                foreach (var part in active.parts)
                {
                    if (part == null || part.internalModel == null || block.Contains(part.internalModel)) continue;
                    var module = forModel(part.internalModel);
                    if (module == null || !module.isActiveAndEnabled || module.part != part) continue;
                    var extra = (InternalModel)secondary.GetValue(module, null);
                    if (extra != null && block.Contains(extra)) continue;
                    if (bridge && (shineOwns(part.internalModel) || (extra != null && shineOwns(extra)))) continue;
                    Hide(module);
                    if (extra != null && extra.part == part) Hide(forModel(extra));
                }
            }
            catch (Exception error)
            {
                enabled = false;
                Debug.LogWarning("[KOE FreeIVA] Restoring normal interior updates: " + error.Message);
            }
        }

        // Follow physical hatch pairs, including closed doors. A part-tree edge alone
        // does not connect cabins. A secondary model belongs to its primary cabin.
        private void Collect()
        {
            pending.Enqueue(root);
            while (pending.Count > 0)
            {
                var module = pending.Dequeue();
                if (module == null || module.part == null || module.part.vessel != vessel ||
                    module.internalModel == null || !block.Add(module.internalModel)) continue;
                portals?.Add(module);
                var extra = (InternalModel)secondary.GetValue(module, null);
                if (extra != null && extra.part == module.part)
                {
                    var other = forModel(extra);
                    if (other == null) block.Add(extra);
                    else if (!block.Contains(extra)) pending.Enqueue(other);
                }
                foreach (InternalModule hatch in (IList)hatches.GetValue(module))
                {
                    if (hatch == null) continue;
                    var pair = (InternalModule)connected.GetValue(hatch, null);
                    if (pair == null || pair.internalModel == null || block.Contains(pair.internalModel)) continue;
                    pending.Enqueue(forModel(pair.internalModel));
                }
            }
        }

        private static bool IsActor(Transform node, Transform cabin)
        {
            // The bridge can reparent its walking EVA mesh without a topology event.
            for (; node != null && node != cabin; node = node.parent)
                if (node.GetComponent<Kerbal>() != null ||
                    (node.parent == cabin && node.name.StartsWith("ShineFixFreeIvaVisual ", StringComparison.Ordinal)))
                    return true;
            return false;
        }

        private void Hide(InternalModule module)
        {
            if (module == null || module.internalModel == null || !module.isActiveAndEnabled) return;
            // Rotating habitats still need their mechanical tick. Leave portraits,
            // colliders, lights, hatch scripts and exterior ShineFix copies alone.
            if (centrifuge.GetValue(module, null) == null) sleeping.Add(module);
            hiddenPanels.Add(module.internalModel);
            module.internalModel.GetComponentsInChildren(true, scratch);
            foreach (var renderer in scratch)
            {
                if (!(renderer is MeshRenderer) || renderer.forceRenderingOff ||
                    IsActor(renderer.transform, module.internalModel.transform)) continue;
                hidden.Add(renderer);
                renderer.forceRenderingOff = true;
            }
            scratch.Clear();
        }
    }
}

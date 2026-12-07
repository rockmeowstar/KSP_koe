using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Soe.Menu;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace StockOverEngineering
{
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public sealed class FlightCargoSubscriptionLifetime : MonoBehaviour
    {
        private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private EventData<bool> source;
        private IList entries;
        private FieldInfo originator, handler, firing;
        private MethodInfo cargoCallback;
        private Action<int, int> removeRange;
        private bool subscribed;
        private Coroutine cameraCleanup;
        private readonly List<CameraOwner> outgoingCameras = new List<CameraOwner>();

        private sealed class CameraOwner
        {
            internal WeakReference Node;
            internal WeakReference Part;
        }

        private void Awake()
        {
            if (!StartupOptions.Enabled("loading") || !Bind())
            {
                Destroy(this);
                return;
            }
            DontDestroyOnLoad(gameObject);
            SceneManager.sceneLoaded += SceneLoaded;
            GameEvents.onFlightReady.Add(FlightReady);
            GameEvents.onGameSceneLoadRequested.Add(RememberFlightCameras);
            subscribed = true;
        }

        private bool Bind()
        {
            source = GameEvents.OnEVAConstructionMode;
            if (source == null) return false;
            var type = source.GetType();
            var list = type.GetField("events", Fields);
            firing = type.GetField("numEventsFiring", Fields);
            if (list == null || firing == null || firing.FieldType != typeof(int)) return false;
            entries = list.GetValue(source) as IList;
            if (entries == null || !entries.GetType().IsGenericType) return false;
            var listType = entries.GetType();
            var entry = listType.GetGenericArguments()[0];
            originator = entry.GetField("originator", Fields);
            handler = entry.GetField("evt", Fields);
            var remove = listType.GetMethod("RemoveRange", new[] { typeof(int), typeof(int) });
            cargoCallback = typeof(ModuleCargoPart).GetMethod("OnEVAConstructionMode", Fields, null,
                new[] { typeof(bool) }, null);
            if (originator == null || handler == null || remove == null || remove.ReturnType != typeof(void) ||
                cargoCallback == null || !typeof(Delegate).IsAssignableFrom(handler.FieldType))
                return false;
            removeRange = (Action<int, int>)Delegate.CreateDelegate(typeof(Action<int, int>), entries, remove);
            return true;
        }

        private void SceneLoaded(Scene scene, LoadSceneMode mode)
        {
            Prune();
            if (outgoingCameras.Count > 0 && cameraCleanup == null)
                cameraCleanup = StartCoroutine(RemoveEmptyCameraNodes());
        }

        private void OnDestroy()
        {
            if (!subscribed) return;
            SceneManager.sceneLoaded -= SceneLoaded;
            GameEvents.onFlightReady.Remove(FlightReady);
            GameEvents.onGameSceneLoadRequested.Remove(RememberFlightCameras);
            outgoingCameras.Clear();
        }

        private void FlightReady()
        {
            Prune();
            StartCoroutine(RememberCurrentCameras());
        }

        private IEnumerator RememberCurrentCameras()
        {
            yield return new WaitForEndOfFrame();
            RememberFlightCameras(GameScenes.FLIGHT);
        }

        private void RememberFlightCameras(GameScenes next)
        {
            if (!HighLogic.LoadedSceneIsFlight || FlightGlobals.ActiveVessel == null) return;
            foreach (var camera in Resources.FindObjectsOfTypeAll<Camera>())
            {
                if (camera == null || camera.name != "velocity camera") continue;
                var part = camera.GetComponentInParent<Part>();
                if (part == null || part.vessel != FlightGlobals.ActiveVessel) continue;
                if (outgoingCameras.Exists(existing => ReferenceEquals(existing.Node.Target, camera.gameObject)))
                    continue;
                outgoingCameras.Add(new CameraOwner { Node = new WeakReference(camera.gameObject),
                                                      Part = new WeakReference(part) });
            }
        }

        private IEnumerator RemoveEmptyCameraNodes()
        {
            // SceneLoaded can run before Unity drains the old scene's deferred destruction.
            for (int frame = 0; frame < 30 && outgoingCameras.Count != 0; frame++)
            {
                yield return null;
                for (int i = outgoingCameras.Count - 1; i >= 0; i--)
                {
                    var owner = outgoingCameras[i];
                    var node = owner.Node.Target as GameObject;
                    if (node == null)
                    {
                        outgoingCameras.RemoveAt(i);
                        continue;
                    }
                    var part = owner.Part.Target as Part;
                    if (part != null || node.GetComponentInParent<Part>() != null || node.transform.childCount != 0)
                        continue;
                    var components = node.GetComponents<Component>();
                    if (components.Length != 1 || components[0] != node.transform) continue;
                    outgoingCameras.RemoveAt(i);
                    Destroy(node);
                    Debug.Log("[SOE Cargo Lifecycle] Removed the empty velocity-camera node of an unloaded part.");
                }
            }
            cameraCleanup = null;
        }

        private void Prune()
        {
            if (!ReferenceEquals(source, GameEvents.OnEVAConstructionMode) && !Bind())
            {
                Destroy(this);
                return;
            }
            if ((int)firing.GetValue(source) != 0) return;
            int count = entries.Count;
            int write = 0;
            for (int read = 0; read < count; read++)
            {
                var entry = entries[read];
                if (IsDestroyedCargo(entry)) continue;
                if (write != read) entries[write] = entry;
                write++;
            }
            if (write == count) return;
            int removed = count - write;
            removeRange(write, removed);
            Debug.Log("[SOE Cargo Lifecycle] Removed " + removed + " callbacks belonging to destroyed cargo parts.");
        }

        private bool IsDestroyedCargo(object entry)
        {
            var cargo = originator.GetValue(entry) as ModuleCargoPart;
            if (ReferenceEquals(cargo, null) || cargo.GetType() != typeof(ModuleCargoPart))
                return false;
            var callback = handler.GetValue(entry) as Delegate;
            if (callback == null || !Equals(callback.Method, cargoCallback) || !ReferenceEquals(callback.Target, cargo))
                return false;
            if (cargo == null) return true;
            var part = cargo.part;
            return !ReferenceEquals(part, null) && part == null;
        }
    }
}

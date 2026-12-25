// SPDX-License-Identifier: MIT
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using UnityEngine;
using Debug = UnityEngine.Debug;

// Compile only for an isolated diagnostic GameData. This file is excluded from the package.
[KSPAddon(KSPAddon.Startup.Instantly, true)]
public sealed class UnixKspSceneSmoke : MonoBehaviour
{
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private string output;
    private float menu, capture;
    private bool done, flightRequested, flightReady, launch;
    private bool supersonic, accelerated, firefly;
    private float flightStart;
    private int flightFrames;
    private long frames;
    private string lastScene = "";

    public void Awake()
    {
        output = Environment.GetEnvironmentVariable("KOE_OFFLINE_STAND_LOG");
        if (string.IsNullOrEmpty(output)) { Destroy(this); return; }
        DontDestroyOnLoad(gameObject);
        launch = Environment.GetEnvironmentVariable("KOE_OFFLINE_STAND_LAUNCH") == "1";
        supersonic = launch && Environment.GetEnvironmentVariable("KOE_OFFLINE_STAND_MACH") == "1";
        firefly = Environment.GetEnvironmentVariable("KOE_OFFLINE_FIREFLY") == "1";
        GameEvents.onFlightReady.Add(OnFlightReady);
        Log("player=" + Application.platform + " unity=" + Application.unityVersion +
            " backend=" + SystemInfo.graphicsDeviceType + " renderer=" + SystemInfo.graphicsDeviceName);
    }

    public void Update()
    {
        if (done || string.IsNullOrEmpty(output)) return;
        var now = Time.realtimeSinceStartup;
        var scene = HighLogic.LoadedScene.ToString();
        if (scene != lastScene)
        {
            lastScene = scene;
            Log("scene=" + scene);
        }
        if (HighLogic.LoadedScene == GameScenes.MAINMENU && (menu > 0 || FindObjectOfType<MainMenu>() != null))
        {
            if (menu == 0) { menu = now; Log("menu-ready"); }
            ++frames;
            if (capture == 0 && now - menu >= 4 && frames > 5)
            {
                capture = now;
                Log("menu-frames=" + frames);
                if (Environment.GetEnvironmentVariable("KOE_OFFLINE_STAND_WET") == "1")
                    ProbeWetShader();
                RecordFirefly();
                RecordBindings();
                ScreenCapture.CaptureScreenshot(Path.Combine(output, "main-menu.png"));
            }
            if (!flightRequested && capture > 0 && now - capture >= 2 && File.Exists(Path.Combine(output, "main-menu.png")))
            {
                if (Environment.GetEnvironmentVariable("KOE_OFFLINE_STAND_FLIGHT") != "1")
                {
                    Finish(0, "menu-captured");
                    return;
                }
                flightRequested = true;
                var game = GamePersistence.LoadGame("persistent", "KoeUnixSmoke", true, false);
                if (game == null || game.flightState == null || game.flightState.protoVessels.Count != 1)
                {
                    Finish(4, "expected-one-fixture-vessel");
                    return;
                }
                HighLogic.SaveFolder = "KoeUnixSmoke";
                Log("flight-requested");
                game.startScene = GameScenes.FLIGHT;
                game.flightState.activeVesselIdx = 0;
                HighLogic.CurrentGame = game;
                game.Start();
            }
        }
        if (flightRequested && flightReady && HighLogic.LoadedScene == GameScenes.FLIGHT &&
            FlightGlobals.ready && FlightGlobals.ActiveVessel != null && !FlightGlobals.ActiveVessel.packed)
        {
            if (flightStart == 0)
            {
                flightStart = now;
                capture = 0;
                Log("flight-ready body=" + FlightGlobals.ActiveVessel.mainBody.bodyName +
                    " parts=" + FlightGlobals.ActiveVessel.parts.Count);
            }
            var vessel = FlightGlobals.ActiveVessel;
            if (launch && flightFrames == 0)
            {
                FlightInputHandler.state.mainThrottle = 1f;
                KSP.UI.Screens.StageManager.ActivateNextStage();
                Log("stage-activated");
            }
            if (supersonic && !accelerated && vessel.missionTime > 0.4 && vessel.srfSpeed > 1)
            {
                // Diagnostic impulse in an isolated throwaway save.
                accelerated = true;
                vessel.ChangeWorldVelocity(vessel.upAxis * 750.0 - vessel.srf_velocity);
                Log("injected-vertical-speed=750");
            }
            if (++flightFrames >= 16 && now - flightStart > 10 && capture == 0 &&
                (!launch || (supersonic ? accelerated && vessel.missionTime > (firefly ? 6 : 2) && vessel.mach > 1 :
                    vessel.missionTime >= 8 && vessel.srfSpeed > 1)))
            {
                capture = now;
                Log("flight-frames=" + flightFrames);
                if (firefly) Log("firefly-loaded-vessels=" + FlightGlobals.VesselsLoaded.Count);
                Log("met=" + vessel.missionTime + " altitude=" + vessel.altitude + " speed=" + vessel.srfSpeed + " mach=" + vessel.mach);
                RecordFirefly();
                RecordBindings();
                RecordProjection();
                ScreenCapture.CaptureScreenshot(Path.Combine(output, "flight.png"));
            }
            if (capture > 0 && now - capture >= 2 && File.Exists(Path.Combine(output, "flight.png")))
                Finish(0, "flight-captured");
        }
        if (!done && now > 600) Finish(3, "timeout-" + scene);
    }

    private void OnFlightReady() { flightReady = true; }

    public void OnDestroy()
    {
        if (!string.IsNullOrEmpty(output)) GameEvents.onFlightReady.Remove(OnFlightReady);
    }

    // Replay the eligibility check on the same Unity objects without rendering
    // or changing the lights. The registry and scene are left as found.
    private void CheckCameraGeometry(Type type, System.Collections.IDictionary registry)
    {
        var active = FlightGlobals.ActiveVessel;
        if (active == null || Environment.GetEnvironmentVariable("KOE_OFFLINE_FIREFLY_REPLAY") != "1") return;
        var eligible = (Func<Camera, bool>)Delegate.CreateDelegate(typeof(Func<Camera, bool>),
            type.GetMethod("Eligible", BindingFlags.Static | BindingFlags.NonPublic));
        foreach (Camera camera in registry.Keys)
        {
            var entry = registry[camera];
            var entryType = entry.GetType();
            if (!ReferenceEquals(entryType.GetField("Vessel").GetValue(entry), active)) continue;
            var renderers = (Renderer[])entryType.GetField("Renderers").GetValue(entry);
            var objects = (GameObject[])entryType.GetField("Objects").GetValue(entry);
            if (renderers == null || renderers.Length == 0) continue;
            var unique = new System.Collections.Generic.HashSet<Renderer>();
            foreach (var part in active.parts)
                foreach (var renderer in part.GetComponentsInChildren<Renderer>(true))
                    unique.Add(renderer);
            if (objects.Length != renderers.Length || !unique.SetEquals(renderers) || unique.Count != renderers.Length)
                throw new InvalidOperationException("Depth renderer set mismatch");
            var original = new Renderer[unique.Count];
            unique.CopyTo(original);
            int slot = Array.IndexOf(original, renderers[0]);
            if (slot < 0) throw new InvalidOperationException("Missing renderer in original traversal");
            for (int i = 0; i < objects.Length; ++i)
                if (objects[i] != renderers[i].gameObject) throw new InvalidOperationException("Mismatched depth owner");
            var saved = (Renderer[])renderers.Clone();
            var savedOwners = (GameObject[])objects.Clone();
            var clock = new Stopwatch();
            var times = new long[2];
            try
            {
                bool expected = eligible(camera);
                for (int i = 0; i < 42; ++i)
                {
                    int mode = (i / 2 + i) % 2;
                    Array.Copy(mode == 0 ? original : saved, renderers, saved.Length);
                    for (int j = 0; j < objects.Length; ++j) objects[j] = renderers[j].gameObject;
                    clock.Restart();
                    bool actual = eligible(camera);
                    clock.Stop();
                    if (actual != expected) throw new InvalidOperationException("Depth eligibility changed");
                    if (i >= 2) times[mode] += clock.ElapsedTicks;
                }
                Log("firefly-replay eligible=" + expected + " renderers=" + renderers.Length + " original-slot=" + slot +
                    " paired=20 frequency=" + Stopwatch.Frequency + " original-ticks=" + times[0] + " current-ticks=" + times[1]);
            }
            finally
            {
                Array.Copy(saved, renderers, saved.Length);
                Array.Copy(savedOwners, objects, savedOwners.Length);
            }
            var accepted = (System.Collections.Generic.HashSet<Shader>)type.GetField("supported",
                BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            var checkedSpark = type.GetMethod("AuditedSpark", BindingFlags.Static | BindingFlags.NonPublic);
            var spark = checkedSpark == null ? null :
                (Func<Renderer, Shader, bool>)Delegate.CreateDelegate(typeof(Func<Renderer, Shader, bool>), checkedSpark);
            var shaders = new System.Collections.Generic.SortedSet<string>();
            var blocked = new System.Collections.Generic.SortedSet<string>();
            var materials = new System.Collections.Generic.List<Material>();
            foreach (var renderer in renderers)
            {
                if (renderer == null || !renderer.enabled || renderer.gameObject.layer != 0 ||
                    !renderer.gameObject.activeInHierarchy) continue;
                materials.Clear();
                renderer.GetSharedMaterials(materials);
                foreach (var material in materials)
                {
                    var shader = material == null ? null : material.shader;
                    string name = shader == null ? "missing" : shader.name;
                    shaders.Add(name);
                    if (shader == null || !shader.isSupported ||
                        (!accepted.Contains(shader) && (spark == null || !spark(renderer, shader))))
                        blocked.Add(name + ":" + renderer.name + ":" + renderer.GetType().Name);
                }
            }
            Log("firefly-shaders=" + string.Join(";", shaders) + " blocked=" + string.Join(";", blocked));
            if (Environment.GetEnvironmentVariable("KOE_OFFLINE_FIREFLY_GUARDS") == "1")
            {
                ValidateMaterialGuard(camera, eligible, entry, accepted);
                return;
            }
            if (Environment.GetEnvironmentVariable("KOE_OFFLINE_FIREFLY_DEPTH_ORACLE") == "1")
                CompareDepth(camera);
            return;
        }
        Log("firefly-replay-no-initialized-renderers");
    }

    // Use an isolated renderer with a shared live material. Do not draw it.
    private void ValidateMaterialGuard(Camera camera, Func<Camera, bool> eligible, object entry,
        System.Collections.Generic.HashSet<Shader> supportedShaders)
    {
        if (!eligible(camera)) throw new InvalidOperationException("Requires an eligible camera");
        var type = entry.GetType();
        var rendererField = type.GetField("Renderers");
        var objectField = type.GetField("Objects");
        var old = (Renderer[])rendererField.GetValue(entry);
        var owners = (GameObject[])objectField.GetValue(entry);
        var shared = new System.Collections.Generic.List<Material>();
        var stock = Shader.Find("Standard");
        if (stock == null || supportedShaders.Contains(stock)) throw new InvalidOperationException("Stock shader admitted globally");
        Renderer reference = null;
        Material sharedMaterial = null;
        foreach (var candidate in old)
        {
            if (!(candidate is ParticleSystemRenderer) || !candidate.enabled || !candidate.gameObject.activeInHierarchy ||
                candidate.gameObject.layer != 0) continue;
            shared.Clear();
            candidate.GetSharedMaterials(shared);
            sharedMaterial = shared.Find(mat => mat != null && mat.shader == stock);
            if (sharedMaterial != null) { reference = candidate; break; }
        }
        if (reference == null) throw new InvalidOperationException("Missing reference particles");
        var go = new GameObject("Unreviewed shared Standard renderer");
        try
        {
            var extra = go.AddComponent<MeshRenderer>();
            extra.sharedMaterial = sharedMaterial;
            rendererField.SetValue(entry, new Renderer[] { reference, extra });
            objectField.SetValue(entry, new[] { reference.gameObject, go });
            if (eligible(camera)) throw new InvalidOperationException("Shared material bypassed the owner gate");
            extra.enabled = false;
            if (!eligible(camera)) throw new InvalidOperationException("Inactive renderer poisoned eligibility");
            extra.enabled = true;
            if (eligible(camera)) throw new InvalidOperationException("Renderer reactivation missed");
            Log("firefly-guard=pass shared-owner,disabled,reactivated");
        }
        finally
        {
            go.SetActive(false);
            rendererField.SetValue(entry, old);
            objectField.SetValue(entry, owners);
            Destroy(go);
        }
        if (!eligible(camera)) throw new InvalidOperationException("Original draw list was not restored");
    }

    // Isolated forward-depth render. Never change the live mod's shader list
    // or invoke a Harmony patch on a camera owned by the game.
    private void CompareDepth(Camera source)
    {
        var target = source.targetTexture;
        if (target == null || target.format != RenderTextureFormat.Depth)
        {
            Log("firefly-oracle-skip: missing depth readback");
            return;
        }
        var original = QualitySettings.pixelLightCount;
        var saved = RenderTexture.active;
        var go = new GameObject("Isolated depth comparison");
        var camera = go.AddComponent<Camera>();
        camera.enabled = false;
        var texture = RenderTexture.GetTemporary(target.descriptor);
        var lights = new System.Collections.Generic.List<Light>();
        try
        {
            camera.CopyFrom(source);
            camera.enabled = false;
            camera.transform.SetPositionAndRotation(source.transform.position, source.transform.rotation);
            camera.worldToCameraMatrix = source.worldToCameraMatrix;
            camera.projectionMatrix = source.projectionMatrix;
            camera.targetTexture = texture;
            if (camera.cullingMask != 1 || camera.actualRenderingPath != RenderingPath.Forward ||
                camera.clearFlags == CameraClearFlags.Nothing || texture.antiAliasing != 1)
            {
                Log("firefly-oracle-skip: incompatible target");
                return;
            }
            foreach (var light in UnityEngine.Object.FindObjectsOfType<Light>())
                if (light.enabled && (light.cullingMask & 1) != 0 && light.renderMode == LightRenderMode.ForcePixel)
                    lights.Add(light);
            var reference = DepthData(camera, 0);
            QualitySettings.pixelLightCount = 0;
            foreach (var light in lights) light.renderMode = LightRenderMode.ForceVertex;
            var reduced = DepthData(camera, 1);
            foreach (var light in lights) if (light != null) light.renderMode = LightRenderMode.ForcePixel;
            QualitySettings.pixelLightCount = original;
            var repeated = DepthData(camera, 2);
            if (reference.Length == 0 || reference.Length != reduced.Length || repeated.Length != reference.Length)
                throw new InvalidOperationException("Invalid depth comparison length");
            int drift = 0, changed = 0, distinct = 0;
            for (int i = 0; i < reference.Length; ++i)
            {
                if (reference[i] != reference[0]) distinct++;
                if (reference[i] != repeated[i]) drift++;
                if (reference[i] != reduced[i]) changed++;
            }
            Log("firefly-depth-bytes=" + reference.Length + " nonuniform=" + distinct +
                " reference-drift=" + drift + " changed=" + changed + " original-lights=" + original +
                " forced=" + lights.Count + " width=" + texture.width + " height=" + texture.height);
        }
        catch (Exception ex) { Log("firefly-oracle-failed=" + ex); }
        finally
        {
            foreach (var light in lights) if (light != null) light.renderMode = LightRenderMode.ForcePixel;
            QualitySettings.pixelLightCount = original;
            camera.targetTexture = null;
            RenderTexture.active = saved;
            RenderTexture.ReleaseTemporary(texture);
            Destroy(go);
        }
    }

    [System.Runtime.InteropServices.DllImport("KoeOfflineDepth")]
    private static extern IntPtr KoeTestDepthEvent();
    [System.Runtime.InteropServices.DllImport("KoeOfflineDepth")]
    private static extern int KoeTestPlan(int slot, int width, int height, uint name);
    [System.Runtime.InteropServices.DllImport("KoeOfflineDepth")]
    private static extern int KoeTestFetch(int slot, [System.Runtime.InteropServices.Out] byte[] data, int length);

    private static byte[] DepthData(Camera camera, int slot)
    {
        if (SystemInfo.supportsAsyncGPUReadback)
        {
            camera.Render();
            var request = UnityEngine.Rendering.AsyncGPUReadback.Request(camera.targetTexture, 0);
            request.WaitForCompletion();
            if (request.hasError) throw new InvalidOperationException("GPU depth readback unavailable");
            return request.GetData<byte>().ToArray();
        }
        if (Application.platform != RuntimePlatform.LinuxPlayer ||
            SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.OpenGLCore)
            throw new NotSupportedException("This backend needs asynchronous depth readback");
        var rt = camera.targetTexture;
        var handle = rt.GetNativeTexturePtr().ToInt64();
        var code = KoeTestPlan(slot, rt.width, rt.height, unchecked((uint)handle));
        if (code != 0) throw new InvalidOperationException("GL oracle setup " + code);
        var cmd = new UnityEngine.Rendering.CommandBuffer { name = "KOE fixture depth probe" };
        var phase = UnityEngine.Rendering.CameraEvent.AfterEverything;
        try
        {
            cmd.IssuePluginEvent(KoeTestDepthEvent(), slot);
            camera.AddCommandBuffer(phase, cmd);
            camera.Render();
            // A synchronous single-pixel read orders the plugin callback
            // before the scripting thread accesses the recorded depth.
            var color = RenderTexture.GetTemporary(4, 4, 0, RenderTextureFormat.ARGB32);
            var pixel = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            var active = RenderTexture.active;
            try
            {
                RenderTexture.active = color;
                pixel.ReadPixels(new Rect(0, 0, 1, 1), 0, 0, false);
            }
            finally
            {
                RenderTexture.active = active;
                RenderTexture.ReleaseTemporary(color);
                Destroy(pixel);
            }
            var bytes = new byte[checked(rt.width * rt.height * 4)];
            code = KoeTestFetch(slot, bytes, bytes.Length);
            if (code != 2) throw new InvalidOperationException("Depth callback returned " + code + " handle=" + handle);
            return bytes;
        }
        finally
        {
            camera.RemoveCommandBuffer(phase, cmd);
            cmd.Release();
        }
    }

    private void RecordFirefly()
    {
        if (!firefly) return;
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            var type = assembly.GetType("FireflyIdleFix.DepthLighting", false);
            if (type == null) continue;
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            var registry = (System.Collections.IDictionary)type.GetField("cameras", flags).GetValue(null);
            Log("firefly-attached=" + type.GetField("attached", flags).GetValue(null) +
                " failed=" + type.GetField("failed", flags).GetValue(null) +
                " cameras=" + registry.Count + " applied=" + type.GetField("applied", flags).GetValue(null) +
                " pixel-lights=" + QualitySettings.pixelLightCount);
            if (registry.Count > 0)
            {
                try { CheckCameraGeometry(type, registry); }
                catch (Exception ex) { Log("firefly-replay-failed=" + ex); }
            }
            foreach (Camera camera in registry.Keys)
                if (camera != null) Log("firefly-depth=" + camera.actualRenderingPath + " mask=" + camera.cullingMask +
                    " target=" + (camera.targetTexture == null ? "missing" : camera.targetTexture.format.ToString()));
            return;
        }
        Log("firefly-feature-missing");
    }

    private void ProbeWetShader()
    {
        foreach (var shader in Resources.FindObjectsOfTypeAll<Shader>())
        {
            if (shader.name != "EVE/GBufferWetEffect") continue;
            Log("wet-supported=" + shader.isSupported);
            if (!shader.isSupported) break;
            var material = new Material(shader);
            var previous = RenderTexture.active;
            var target = RenderTexture.GetTemporary(16, 16, 0);
            try
            {
                for (int pass = 0; pass < material.passCount; ++pass)
                    Graphics.Blit(Texture2D.blackTexture, target, material, pass);
                Log("wet-probe-passes=" + material.passCount);
                return;
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                Destroy(material);
            }
        }
        Log("wet-probe-unavailable");
    }

    private void RecordProjection()
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            var type = assembly.GetType("OcclusionProjectFeature", false);
            if (type == null) continue;
            Log("projection=" + type.GetMethod("Backend").Invoke(null, null) +
                " calls=" + type.GetMethod("Applications").Invoke(null, null));
            if (Environment.GetEnvironmentVariable("KOE_OFFLINE_STAND_CORNERS") == "1")
                CompareProjections(type);
            return;
        }
        Log("projection=absent");
    }

    private void CompareProjections(Type type)
    {
        // Use separate objects and the live vessel's transforms. The capture
        // hook falls through to stock and checks every result against native.
        var before = (long)type.GetMethod("Applications").Invoke(null, null);
        var path = Path.Combine(output, "corners.bin");
        var probes = new System.Collections.Generic.List<OcclusionData>();
        foreach (var part in FlightGlobals.ActiveVessel.parts)
            if (part && part.partTransform)
                probes.Add(new OcclusionData(new PartThermalData(part)) {
                    extents = new Vector3(0.5f, 0.75f, 1.25f)
                });
        var axes = new[] { Vector3.up, Vector3.down, Vector3.forward, new Vector3(1, 2, 3).normalized };
        type.GetMethod("StartCapture").Invoke(null, new object[] { path });
        try
        {
            foreach (var data in probes)
                foreach (var axis in axes) data.Update(axis, true);
        }
        finally { type.GetMethod("StopCapture").Invoke(null, null); }
        foreach (var data in probes)
            foreach (var axis in axes) data.Update(axis, true);
        long hits = (long)type.GetMethod("Applications").Invoke(null, null) - before;
        Log("projection-checks=" + (probes.Count * axes.Length) + " hits=" + hits +
            " bytes=" + new FileInfo(path).Length);
        if (hits != probes.Count * axes.Length || hits == 0 || new FileInfo(path).Length <= 4)
            throw new InvalidOperationException("The native and reference paths did not both execute.");
    }

    private void RecordBindings()
    {
        if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Vulkan) return;
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assembly.GetName().Name != "VertexBindingsFeature") continue;
            var type = assembly.GetType("VertexBindingsFeature", false);
            var method = type == null ? null : type.GetMethod("ReadCounters", BindingFlags.Static | BindingFlags.Public);
            if (method == null) continue;
            var values = (long[])method.Invoke(null, null);
            Log("bindings=" + string.Join(",", Array.ConvertAll(values, value => value.ToString())));
        }
    }

    private void Log(string line)
    {
        string entry = Clock.ElapsedMilliseconds + " " + line;
        Debug.Log("[KOE Linux smoke] " + entry);
        File.AppendAllText(Path.Combine(output, "scenes.tsv"), entry + "\n");
    }

    private void Finish(int code, string message)
    {
        done = true;
        Log(message);
        Application.Quit(code);
    }
}

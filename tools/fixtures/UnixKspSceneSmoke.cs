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
    private bool supersonic, accelerated;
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
                (!launch || (supersonic ? accelerated && vessel.missionTime > 2 && vessel.mach > 1 :
                    vessel.missionTime >= 8 && vessel.srfSpeed > 1)))
            {
                capture = now;
                Log("flight-frames=" + flightFrames);
                Log("met=" + vessel.missionTime + " altitude=" + vessel.altitude + " speed=" + vessel.srfSpeed + " mach=" + vessel.mach);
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

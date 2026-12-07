using System;
using System.Collections.Generic;
using System.Diagnostics;
using HarmonyLib;
using Parallax.Scaled_System;
using UnityEngine;
using Debug = UnityEngine.Debug;

// The scaled surface and the shadow renderer use the same scaled-space view.
// Keep the current PQS and any possibly visible scaled mesh on the original path.
internal sealed class ParallaxFarTextureResidency
{
    const string Log = "[SOE Far Parallax] ";
    const float DelaySeconds = 2;
    const float Anticipation = .20f;
    static ParallaxFarTextureResidency current;
    readonly Dictionary<ScaledOnDemandComponent, BodyView> bodies = new Dictionary<ScaledOnDemandComponent, BodyView>();
    readonly List<View> views = new List<View>();
    readonly Plane[] cullPlanes = new Plane[6];
    Camera[] cameras = new Camera[8];
    int viewedFrame = -1;

    internal ParallaxFarTextureResidency(Harmony harmony)
    {
        var update = AccessTools.DeclaredMethod(typeof(ScaledOnDemandComponent), "UpdateVisibility");
        if (update == null)
            throw new MissingMethodException("Parallax ScaledOnDemandComponent.UpdateVisibility");
        harmony.Patch(update, prefix: new HarmonyMethod(typeof(ParallaxFarTextureResidency), "BeforeUpdate"));
        current = this;
        Camera.onPreCull += BeforeCull;
    }

    internal void SceneSwitch()
    {
        bodies.Clear();
        views.Clear();
        viewedFrame = -1;
    }

    internal void Dispose()
    {
        Camera.onPreCull -= BeforeCull;
        current = null;
    }

    static bool BeforeUpdate(ScaledOnDemandComponent __instance)
    {
        return current == null || current.UpdateBody(__instance);
    }

    bool UpdateBody(ScaledOnDemandComponent component)
    {
        if (component.celestialBody == null || component.scaledBody == null)
            return true;
        BodyView record;
        if (!bodies.TryGetValue(component, out record))
        {
            var owner = component.celestialBody.scaledBody;
            var renderer = owner == null ? null : owner.GetComponent<MeshRenderer>();
            if (renderer == null)
                return true;
            record = new BodyView(component, renderer);
            bodies.Add(component, record);
        }
        if (!Eligible(record))
        {
            record.OutsideSince = -1;
            return true;
        }
        RefreshViews();
        if (!OutsideAllViews(record.Renderer))
        {
            record.OutsideSince = -1;
            return true;
        }
        var body = component.scaledBody;
        if (body.IsLoading || ParallaxScaledLoadState.IsReloading(body))
            return true;
        if (!body.Loaded)
        {
            record.Withheld = true;
            return false;
        }
        float now = Time.realtimeSinceStartup;
        if (record.OutsideSince < 0)
            record.OutsideSince = now;
        if (now - record.OutsideSince >= DelaySeconds)
        {
            var timer = Stopwatch.StartNew();
            body.Unload();
            record.Withheld = true;
            Debug.Log(Log + body.planetName + " releasedMs=" + timer.Elapsed.TotalMilliseconds.ToString("F1"));
        }
        return false;
    }

    static bool Eligible(BodyView record)
    {
        var body = record.Component.celestialBody;
        return HighLogic.LoadedSceneIsFlight && FlightGlobals.ready && FlightGlobals.currentMainBody != null &&
               !MapView.MapIsEnabled && body != FlightGlobals.currentMainBody &&
               (body.pqsController == null || !body.pqsController.isActive) && !record.Renderer.isVisible;
    }

    void RefreshViews()
    {
        if (viewedFrame == Time.frameCount)
            return;
        viewedFrame = Time.frameCount;
        int count = Camera.allCamerasCount;
        if (cameras.Length < count)
            cameras = new Camera[count];
        count = Camera.GetAllCameras(cameras);
        for (int i = 0; i < count; i++)
        {
            if (views.Count <= i)
                views.Add(new View());
            views[i].Update(cameras[i]);
        }
        for (int i = count; i < views.Count; i++)
            views[i].Camera = null;
    }

    bool OutsideAllViews(Renderer renderer)
    {
        bool relevant = false;
        Bounds bounds = renderer.bounds;
        foreach (var view in views)
        {
            if (!Relevant(view.Camera, renderer))
                continue;
            relevant = true;
            if (Intersects(bounds, view.Camera, view.Planes, Anticipation))
                return false;
        }
        // No reliable scaled-space view: keep the original loading rules.
        return relevant;
    }

    void BeforeCull(Camera camera)
    {
        if (!HighLogic.LoadedSceneIsFlight || !FlightGlobals.ready || bodies.Count == 0)
            return;
        bool planesReady = false;
        foreach (var record in bodies.Values)
        {
            if (!record.Withheld || record.Component == null || record.Renderer == null ||
                !Relevant(camera, record.Renderer))
                continue;
            var body = record.Component.scaledBody;
            if (body.Loaded)
            {
                record.Withheld = false;
                continue;
            }
            if (!planesReady)
            {
                GeometryUtility.CalculateFrustumPlanes(camera, cullPlanes);
                planesReady = true;
            }
            if (record.Component.celestialBody != FlightGlobals.currentMainBody &&
                (!LargeEnough(record, camera) || !Intersects(record.Renderer.bounds, camera, cullPlanes, .01f)))
                continue;
            var timer = Stopwatch.StartNew();
            body.Load();
            record.Withheld = !body.Loaded;
            Debug.Log(Log + body.planetName + " drawFallbackMs=" + timer.Elapsed.TotalMilliseconds.ToString("F1"));
        }
    }

    static bool Relevant(Camera camera, Renderer renderer)
    {
        if (camera == null || !camera.isActiveAndEnabled || !renderer.enabled || !renderer.gameObject.activeInHierarchy)
            return false;
        return (camera.cullingMask & (1 << renderer.gameObject.layer)) != 0 ||
               ScaledCamera.Instance != null && camera == ScaledCamera.Instance.cam;
    }

    static bool Intersects(Bounds bounds, Camera camera, Plane[] planes, float padding)
    {
        float radius = bounds.extents.magnitude * 1.10f;
        if (!camera.orthographic)
            radius += (bounds.center - camera.transform.position).magnitude * padding;
        foreach (var plane in planes)
            if (plane.GetDistanceToPoint(bounds.center) < -radius)
                return false;
        return true;
    }

    static bool LargeEnough(BodyView record, Camera camera)
    {
        float radius = (float)record.Component.celestialBody.Radius * ScaledSpace.InverseScaleFactor;
        float distance = (record.Renderer.bounds.center - camera.transform.position).magnitude;
        if (distance <= radius)
            return true;
        float tanFov = Mathf.Tan(camera.fieldOfView * Mathf.Deg2Rad * .5f);
        return radius * Screen.height / (tanFov * Mathf.Sqrt(distance * distance - radius * radius)) >
               ScaledOnDemandComponent.loadScreenSizePixels;
    }

    sealed class BodyView
    {
        internal readonly ScaledOnDemandComponent Component;
        internal readonly MeshRenderer Renderer;
        internal float OutsideSince = -1;
        internal bool Withheld;

        internal BodyView(ScaledOnDemandComponent component, MeshRenderer renderer)
        {
            Component = component;
            Renderer = renderer;
        }
    }

    sealed class View
    {
        internal readonly Plane[] Planes = new Plane[6];
        internal Camera Camera;

        internal void Update(Camera camera)
        {
            Camera = camera;
            GeometryUtility.CalculateFrustumPlanes(camera, Planes);
        }
    }
}

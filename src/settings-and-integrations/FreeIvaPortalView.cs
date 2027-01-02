using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using UnityEngine;

namespace Soe.Menu
{
    // Only the internal flight camera owns this temporary visibility mask. No
    // changes to the physical graph, colliders, portrait layers, or ShineFix copies.
    internal sealed class FreeIvaPortalView
    {
        private sealed class Room
        {
            internal InternalModule Module;
            internal readonly List<MeshRenderer> Props = new List<MeshRenderer>();
            internal bool Hidden;
        }

        private sealed class Hatch
        {
            internal InternalModule Instance;
            internal Transform Anchor;
            internal Transform Door;
            internal MeshRenderer Face;
            internal int Destination;
            internal bool Certified;

            internal bool Closed()
            {
                return Certified && Door != null && Door.gameObject.activeInHierarchy &&
                    Face != null && Face.enabled && Face.gameObject.activeInHierarchy &&
                    !Face.forceRenderingOff && isClosed(Instance);
            }
        }

        private readonly Dictionary<InternalModel, int> byModel = new Dictionary<InternalModel, int>();
        private readonly List<Room> rooms = new List<Room>();
        private readonly List<Hatch> paths = new List<Hatch>();
        private readonly List<MeshRenderer> scratch = new List<MeshRenderer>();
        private readonly List<Renderer> masked = new List<Renderer>();
        // Only already-reviewed display callbacks participate. An interior is
        // not necessarily just a collection of panels: never pause an entire prop.
        private readonly Dictionary<InternalProp, Room> panels = new Dictionary<InternalProp, Room>();
        private readonly List<InternalModule> delayed = new List<InternalModule>();
        private int lastCull = -100;

        private static Func<InternalModule, bool> isClosed;
        private static FieldInfo door, window, hideDoor, shell;
        private HatchGraph graph;
        private Camera owner;
        private bool suspended;

        internal static void Bind(Type cabin, Type hatch)
        {
            var state = hatch.GetProperty("CurrentState");
            var opening = hatch.GetProperty("DesiredOpen");
            door = hatch.GetField("m_doorTransform", BindingFlags.Instance | BindingFlags.NonPublic);
            window = hatch.GetField("m_windowRenderer");
            hideDoor = hatch.GetField("hideDoorWhenConnected");
            shell = cabin.GetField("ShellColliderBounds");
            if (state == null || !state.PropertyType.IsEnum || opening == null || door == null ||
                window == null || hideDoor == null || shell == null)
                throw new MissingMemberException("Cannot verify FreeIVA hatch geometry");
            var hatchArg = Expression.Parameter(typeof(InternalModule), "hatch");
            var source = Expression.Convert(hatchArg, hatch);
            var shut = Expression.Equal(Expression.Property(source, state),
                Expression.Constant(Enum.Parse(state.PropertyType, "Closed")));
            isClosed = Expression.Lambda<Func<InternalModule, bool>>(
                Expression.AndAlso(shut, Expression.Not(Expression.Property(source, opening))), hatchArg).Compile();
        }

        internal void Add(InternalModule module)
        {
            if (suspended || module == null || module.internalModel == null) return;
            byModel.Add(module.internalModel, rooms.Count);
            rooms.Add(new Room { Module = module });
        }

        // Snapshot links only after FreeIVA has populated them. A missing reciprocal
        // link, unsupported deployment or foreign part aborts this whole snapshot.
        internal void Finish(FieldInfo hatches, PropertyInfo connected, PropertyInfo secondary,
            PropertyInfo centrifuge)
        {
            if (suspended || rooms.Count < 2 || rooms.Count > 256) return;
            var links = new List<int>();
            for (int from = 0; from < rooms.Count; from++)
            {
                var module = rooms[from].Module;
                if (secondary.GetValue(module, null) as InternalModel != null ||
                    centrifuge.GetValue(module, null) != null) return;
                var model = module.internalModel;
                foreach (InternalModule hatch in (IList)hatches.GetValue(module))
                {
                    if (hatch == null) continue;
                    var pair = (InternalModule)connected.GetValue(hatch, null);
                    if (pair == null) continue;
                    int target;
                    if (hatch.internalModel != model || pair.internalModel == null ||
                        !byModel.TryGetValue(pair.internalModel, out target) ||
                        !ReferenceEquals(connected.GetValue(pair, null), hatch)) return;
                    var prop = hatch.internalProp;
                    var leaf = (Transform)door.GetValue(hatch);
                    bool round = prop != null && prop.propName == "FreeIva_Hatch_Round_Size1";
                    bool standard = round &&
                        !(bool)hideDoor.GetValue(hatch) && (MeshRenderer)window.GetValue(hatch) == null;
                    paths.Add(new Hatch {
                        Instance = hatch, Destination = target, Certified = round || (prop != null && prop.propName == "Hatch_Plane"),
                        Anchor = prop == null ? null : prop.transform,
                        Door = standard ? leaf : null, Face = !standard || leaf == null ? null : leaf.GetComponentInChildren<MeshRenderer>(true)
                    });
                    links.Add(from);
                }
                // Never suppress shells, masks, doors, lights or actors. Static
                // prop meshes are sufficient to eliminate much of the draw load.
                foreach (var prop in model.props)
                {
                    if (prop == null || prop.internalModel != model || string.IsNullOrEmpty(prop.propName) ||
                        prop.propName.StartsWith("FreeIva", StringComparison.OrdinalIgnoreCase)) continue;
                    prop.GetComponentsInChildren(true, scratch);
                    bool complete = scratch.Count != 0;
                    foreach (var mesh in scratch)
                    {
                        if (mesh == null || mesh.GetComponentInParent<Kerbal>() != null ||
                            mesh.GetComponentInParent<InternalModel>() != model)
                        {
                            complete = false;
                            continue;
                        }
                        rooms[from].Props.Add(mesh);
                    }
                    if (complete) panels.Add(prop, rooms[from]);
                }
                scratch.Clear();
            }
            if (paths.Count == 0) return;
            var layout = new HatchGraph(rooms.Count, paths.Count);
            for (int k = 0; k < paths.Count; k++) layout.Link(k, links[k], paths[k].Destination);
            if (layout.Walk(0) == rooms.Count) graph = layout;
        }

        private bool Hidden(InternalProp prop)
        {
            Room room;
            return panels.TryGetValue(prop, out room) && room.Hidden;
        }

        internal bool Defer(InternalModule display, InternalProp prop)
        {
            if (lastCull != Time.frameCount - 1 || !Hidden(prop)) return false;
            delayed.Add(display);
            return true;
        }

        // A delayed callback was requested by KSP on this frame. If the viewer
        // turns or opens a door, run it before drawing. Never replay across frames.
        private void ResumeVisible()
        {
            try
            {
                foreach (var display in delayed)
                    if (display != null && display.internalProp != null &&
                        !Hidden(display.internalProp)) display.OnUpdate();
            }
            finally { delayed.Clear(); }
        }

        internal void BeginLateFrame()
        {
            if (!ReferenceEquals(owner, null)) Release();
            if (lastCull != Time.frameCount - 1 && delayed.Count != 0)
            {
                foreach (var room in rooms) room.Hidden = false;
                delayed.Clear();
            }
        }

        internal void Clear()
        {
            lastCull = -100;
            panels.Clear();
            ResumeVisible();
            Release();
            graph = null;
            rooms.Clear();
            paths.Clear();
            byModel.Clear();
            scratch.Clear();
        }

        internal void Release()
        {
            foreach (var mesh in masked)
                if (mesh != null) mesh.forceRenderingOff = false;
            masked.Clear();
            owner = null;
        }

        internal void Suspend(Exception error)
        {
            Clear();
            suspended = true;
            Debug.LogWarning("[KOE FreeIVA] Hatch visibility disabled for this flight: " + error.Message);
        }

        internal void End(Camera camera)
        {
            if (ReferenceEquals(camera, owner)) Release();
        }

        internal void Begin(Camera camera, InternalModule root)
        {
            if (!ReferenceEquals(owner, null)) Release();
            if (camera == null || graph == null || InternalCamera.Instance == null ||
                camera.gameObject != InternalCamera.Instance.gameObject) return;

            lastCull = Time.frameCount;
            foreach (var room in rooms) room.Hidden = false;
            try { Cull(camera, root); }
            finally { ResumeVisible(); }
        }

        private void Cull(Camera camera, InternalModule root)
        {
            int source;
            if (root == null || root.internalModel == null || camera.stereoEnabled || camera.orthographic ||
                !byModel.TryGetValue(root.internalModel, out source)) return;

            var pose = camera.transform;
            var eye = pose.position;
            var bounds = (Bounds)shell.GetValue(root);
            if (!bounds.Contains(root.internalModel.transform.InverseTransformPoint(eye))) return;
            var p = camera.projectionMatrix;
            if (Math.Abs(p.m01) + Math.Abs(p.m02) + Math.Abs(p.m03) +
                Math.Abs(p.m10) + Math.Abs(p.m12) + Math.Abs(p.m13) +
                Math.Abs(p.m30) + Math.Abs(p.m31) + Math.Abs(p.m32 + 1f) + Math.Abs(p.m33) > .001f ||
                !(p.m00 > 0 && p.m11 > 0)) return;
            var right = pose.right;
            var up = pose.up;
            var forward = pose.forward;
            for (int k = 0; k < paths.Count; k++)
            {
                var link = paths[k];
                if (link.Instance == null || !link.Instance.gameObject.activeInHierarchy) return;
                var mask = HatchWindow.Full;
                if (link.Certified && link.Anchor != null)
                {
                    var scale = link.Anchor.lossyScale;
                    var delta = link.Anchor.position - eye;
                    // Enclose the entire 1.25 m mounting ring, including the tube
                    // entrance. Treat unfamiliar or rescaled props as transparent.
                    if ((new Vector3(Math.Abs(scale.x), Math.Abs(scale.y), Math.Abs(scale.z)) -
                        Vector3.one).sqrMagnitude < .001f)
                    {
                        // The round hatch has a porthole even without a separate
                        // window renderer. Keep a generous opening around the glass.
                        float radius = link.Closed() && delta.sqrMagnitude > 1.21f ? .36f : .87f;
                        mask = HatchWindow.Project(Vector3.Dot(delta, right), Vector3.Dot(delta, up),
                                Vector3.Dot(delta, forward), radius, p.m00, p.m11);
                    }
                }
                graph.Passages[k] = mask;
            }
            int count = graph.Walk(source);
            if (count < 1 || count >= rooms.Count) return;
            owner = camera;
            for (int n = 0; n < rooms.Count; n++)
            {
                if (graph.Windows[n].Visible) continue;
                rooms[n].Hidden = true;
                foreach (var mesh in rooms[n].Props)
                {
                    if (mesh == null || !mesh.enabled || mesh.forceRenderingOff) continue;
                    masked.Add(mesh);
                    mesh.forceRenderingOff = true;
                }
            }
        }
    }
}

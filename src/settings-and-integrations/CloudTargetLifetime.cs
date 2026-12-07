using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Soe.Menu
{
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class CloudTargetLifetime : MonoBehaviour
    {
        private const string PatchId = "StockOverEngineering.Eve.RenderTargetLifetime";
        private static FieldInfo[] textures, materials;
        private static History[] histories;
        private static History commandBuffers;
        private static FieldInfo cameraRegistry;
        private static long retiredTextures, retiredMaterials, retiredBuffers, retiredCameras;
        private bool registered;
        internal static string UnavailableReason { get; private set; }

        private void Awake()
        {
            Harmony harmony = null;
            bool installed = false;
            try
            {
                var owner = AccessTools.TypeByName("Atmosphere.DeferredRaymarchedVolumetricCloudsRenderer");
                if (owner == null)
                {
                    UnavailableReason = "Requires the EVE volumetric renderer.";
                    return;
                }
                if (!StartupOptions.Enabled(StartupOptions.EveTargetLifetime)) return;
                var release = AccessTools.DeclaredMethod(owner, "ReleaseRenderTextures", Type.EmptyTypes);
                var destroy = AccessTools.DeclaredMethod(owner, "OnDestroy", Type.EmptyTypes);
                if (release == null || destroy == null || Harmony.GetPatchInfo(release) != null ||
                    Harmony.GetPatchInfo(destroy) != null)
                    throw new NotSupportedException("A different EVE resource retirement path is active.");
                Bind(owner);
                harmony = new Harmony(PatchId);
                harmony.Patch(release, prefix: new HarmonyMethod(typeof(CloudTargetLifetime), "CollectTextures"),
                    postfix: new HarmonyMethod(typeof(CloudTargetLifetime), "RetireTextures"));
                harmony.Patch(destroy, postfix: new HarmonyMethod(typeof(CloudTargetLifetime), "RetireRenderer"));
                DontDestroyOnLoad(this);
                Debug.Log("[SOE EVE Target Lifetime] Retires released buffers and destroyed renderer assets.");
                installed = true;
            }
            catch (Exception error)
            {
                if (harmony != null) harmony.UnpatchAll(PatchId);
                UnavailableReason = error.Message;
                Debug.LogWarning("[SOE EVE Target Lifetime] " + error);
            }
            finally
            {
                if (!installed) StartupOptions.Disarm(this);
            }
        }

        private void Start()
        {
            var ready = GameEvents.onLevelWasLoadedGUIReady;
            if (ready == null) return;
            ready.Add(RemoveDeadCameras);
            registered = true;
        }

        private void OnApplicationQuit()
        {
            Debug.Log("[SOE EVE Target Lifetime] Retired textures=" + retiredTextures +
                ", materials=" + retiredMaterials + ", command buffers=" + retiredBuffers +
                ", cameras=" + retiredCameras);
        }

        private void OnDestroy()
        {
            if (registered && GameEvents.onLevelWasLoadedGUIReady != null)
                GameEvents.onLevelWasLoadedGUIReady.Remove(RemoveDeadCameras);
        }

        private void RemoveDeadCameras(GameScenes scene)
        {
            var registry = (IDictionary)cameraRegistry.GetValue(null);
            if (registry.Count == 0) return;
            var retired = new List<Camera>();
            foreach (Camera camera in registry.Keys)
                if (camera == null) retired.Add(camera);
            foreach (Camera camera in retired) registry.Remove(camera);
            retiredCameras += retired.Count;
        }

        private static void Bind(Type owner)
        {
            var releaseMethod = AccessTools.DeclaredMethod(owner, "ReleaseRenderTextures", Type.EmptyTypes);
            var release = ReadBody(releaseMethod);
            var releaseTexture = typeof(RenderTexture).GetMethod("Release", Type.EmptyTypes);
            textures = ReleasedFields(release, owner, method => method == releaseTexture);
            histories = ReleasedFields(release, owner, method =>
                method.Name == "ReleaseRTHistoryManager" && method.DeclaringType.FullName == "Utils.RenderTextureUtils")
                .Select(field => new History(owner, field.Name, typeof(RenderTexture))).ToArray();
            materials = Fields(owner, typeof(Material), "reconstructCloudsMaterial", "unpackRaysMaterial");
            commandBuffers = new History(owner, "commandBuffer", typeof(CommandBuffer));
            cameraRegistry = AccessTools.DeclaredField(owner, "CameraToDeferredRaymarchedVolumetricCloudsRenderer");
            if (cameraRegistry == null || !cameraRegistry.IsStatic ||
                cameraRegistry.FieldType != typeof(Dictionary<,>).MakeGenericType(typeof(Camera), owner))
                throw new NotSupportedException("The EVE camera registry has changed.");
            VerifyOwnership(owner, releaseMethod, release, releaseTexture);
        }

        private static FieldInfo[] ReleasedFields(List<CodeInstruction> release, Type owner, Func<MethodInfo, bool> matches)
        {
            var fields = new List<FieldInfo>();
            for (int index = 1; index < release.Count; index++)
            {
                var call = release[index].operand as MethodInfo;
                if (call == null || !release[index].Calls(call) || !matches(call)) continue;
                var field = release[index - 1].operand as FieldInfo;
                if (release[index - 1].opcode != OpCodes.Ldfld || field == null || field.DeclaringType != owner ||
                    fields.Contains(field))
                    throw new NotSupportedException("EVE does not release a distinct renderer-owned field.");
                fields.Add(field);
            }
            if (fields.Count == 0) throw new NotSupportedException("EVE has no matching render target retirement calls.");
            return fields.ToArray();
        }

        private static void VerifyOwnership(Type owner, MethodInfo releaseMethod, List<CodeInstruction> release,
                                            MethodInfo releaseTexture)
        {
            var allocate = ReadBody(AccessTools.DeclaredMethod(owner, "InitRenderTextures", Type.EmptyTypes));
            var initialize = ReadBody(AccessTools.DeclaredMethod(owner, "Initialize"));
            var cleanupMethod = AccessTools.DeclaredMethod(owner, "Cleanup", Type.EmptyTypes);
            var cleanup = ReadBody(cleanupMethod);
            var destroy = ReadBody(AccessTools.DeclaredMethod(owner, "OnDestroy", Type.EmptyTypes));
            var removeCameraBuffer = typeof(Camera).GetMethod("RemoveCommandBuffer",
                new[] { typeof(CameraEvent), typeof(CommandBuffer) });
            if (destroy.Count(item => item.Calls(cleanupMethod)) != 1 ||
                cleanup.Count(item => item.Calls(releaseMethod)) != 1 ||
                cleanup.Count(item => item.Calls(removeCameraBuffer)) != 2 ||
                cleanup.Any(item => item.operand is MethodInfo &&
                    (((MethodInfo)item.operand).Name == "Dispose" || ((MethodInfo)item.operand).Name == "Destroy")))
                throw new NotSupportedException("The EVE renderer cleanup no longer matches its resource ownership.");

            var textureFactory = VerifyTextureSites(allocate, release, textures, "CreateRenderTexture", releaseTexture);
            var historyFactory = VerifyTextureSites(allocate, release, histories.Select(item => item.Field),
                "CreateRTHistoryManager", null);
            var factory = ReadBody(textureFactory);
            var history = ReadBody(historyFactory);
            var historyRelease = ReadBody(AccessTools.DeclaredMethod(historyFactory.DeclaringType,
                "ReleaseRTHistoryManager", new[] { historyFactory.ReturnType }));
            if (factory.Count(item => item.opcode == OpCodes.Newobj &&
                    ((ConstructorInfo)item.operand).DeclaringType == typeof(RenderTexture)) != 1 ||
                factory.Any(item => item.opcode == OpCodes.Ldsfld || item.opcode == OpCodes.Stsfld ||
                    item.operand is MethodInfo && ((MethodInfo)item.operand).DeclaringType != typeof(Texture) &&
                    ((MethodInfo)item.operand).DeclaringType != typeof(RenderTexture)) ||
                history.Count(item => item.Calls(textureFactory)) != 1 ||
                history.Count(item => item.opcode == OpCodes.Newobj &&
                    ((ConstructorInfo)item.operand).DeclaringType == historyFactory.ReturnType) != 1 ||
                historyRelease.Count(item => item.Calls(releaseTexture)) != 1 ||
                history.Concat(historyRelease).Any(item => item.opcode == OpCodes.Ldsfld || item.opcode == OpCodes.Stsfld))
                throw new NotSupportedException("The EVE render target factories no longer give each renderer private targets.");

            foreach (var field in materials.Concat(new[] { commandBuffers.Field }))
            {
                var source = AssignedValue(initialize, field);
                var ctor = source.operand as ConstructorInfo;
                if (source.opcode != OpCodes.Newobj || ctor == null || ctor.DeclaringType != field.FieldType)
                    throw new NotSupportedException("EVE no longer creates a private " + field.Name);
            }
            if (initialize.Count(item => item.opcode == OpCodes.Newobj &&
                    ((ConstructorInfo)item.operand).DeclaringType == typeof(CommandBuffer)) != 2)
                throw new NotSupportedException("The EVE command buffer initialization changed.");
        }

        private static MethodInfo VerifyTextureSites(List<CodeInstruction> allocate, List<CodeInstruction> release,
                                                      IEnumerable<FieldInfo> fields, string factoryName,
                                                      MethodInfo directRelease)
        {
            MethodInfo factory = null;
            foreach (var field in fields)
            {
                var source = AssignedValue(allocate, field);
                var create = source.operand as MethodInfo;
                if (source.opcode != OpCodes.Call || create == null || create.Name != factoryName ||
                    create.DeclaringType.FullName != "Utils.RenderTextureUtils" || create.ReturnType != field.FieldType ||
                    (factory != null && factory != create) || !field.IsPrivate)
                    throw new NotSupportedException("EVE no longer allocates " + field.Name + " to this renderer.");
                factory = create;
                int matches = release.Where((item, index) => index > 0 &&
                    release[index - 1].opcode == OpCodes.Ldfld && Equals(release[index - 1].operand, field) &&
                    (directRelease != null ? item.Calls(directRelease) :
                        item.operand is MethodInfo && ((MethodInfo)item.operand).Name == "ReleaseRTHistoryManager" &&
                        ((MethodInfo)item.operand).DeclaringType == create.DeclaringType)).Count();
                if (matches != 1) throw new NotSupportedException("EVE no longer releases " + field.Name + " here.");
            }
            return factory;
        }

        private static CodeInstruction AssignedValue(List<CodeInstruction> method, FieldInfo field)
        {
            int assignment = Enumerable.Range(1, method.Count - 1)
                .Single(index => method[index].opcode == OpCodes.Stfld && Equals(method[index].operand, field));
            return method[assignment - 1];
        }

        private static List<CodeInstruction> ReadBody(MethodInfo method)
        {
            if (method == null || Harmony.GetPatchInfo(method) != null)
                throw new NotSupportedException("The EVE resource ownership code is missing or patched.");
            return PatchProcessor.GetOriginalInstructions(method);
        }

        private static void CollectTextures(object __instance, out HashSet<RenderTexture> __state)
        {
            __state = new HashSet<RenderTexture>();
            foreach (var field in textures)
            {
                var texture = (RenderTexture)field.GetValue(__instance);
                if (texture != null) __state.Add(texture);
            }
            foreach (var history in histories)
            {
                var array = history.Values(__instance);
                if (array == null) continue;
                foreach (RenderTexture texture in array)
                    if (texture != null) __state.Add(texture);
            }
        }

        private static void RetireTextures(object __instance, HashSet<RenderTexture> __state)
        {
            if (__state == null || __state.Count == 0) return;
            foreach (var field in textures)
            {
                var texture = (RenderTexture)field.GetValue(__instance);
                if (texture != null && __state.Contains(texture) && !texture.IsCreated())
                    field.SetValue(__instance, null);
            }
            foreach (var texture in __state)
            {
                if (texture == null || texture.IsCreated()) continue;
                Object.Destroy(texture);
                ++retiredTextures;
            }
        }

        private static void RetireRenderer(object __instance)
        {
            var array = commandBuffers.Values(__instance);
            if (array != null)
            {
                var buffers = new HashSet<CommandBuffer>();
                foreach (CommandBuffer buffer in array)
                    if (buffer != null) buffers.Add(buffer);
                Array.Clear(array, 0, array.Length);
                foreach (var buffer in buffers)
                {
                    buffer.Dispose();
                    ++retiredBuffers;
                }
            }
            foreach (var field in materials)
            {
                var material = (Material)field.GetValue(__instance);
                field.SetValue(__instance, null);
                if (material == null) continue;
                Object.Destroy(material);
                ++retiredMaterials;
            }
        }

        private sealed class History
        {
            internal readonly FieldInfo Field;
            private readonly FieldInfo contents;

            internal History(Type owner, string name, Type element)
            {
                Field = AccessTools.DeclaredField(owner, name);
                contents = Field == null ? null : AccessTools.DeclaredField(Field.FieldType, "array");
                if (contents == null || contents.FieldType != element.MakeArrayType(3))
                    throw new NotSupportedException("The EVE resource history " + name + " changed.");
            }

            internal Array Values(object owner)
            {
                object history = Field.GetValue(owner);
                return history == null ? null : (Array)contents.GetValue(history);
            }
        }
        private static FieldInfo[] Fields(Type owner, Type fieldType, params string[] names)
        {
            var fields = new FieldInfo[names.Length];
            for (int index = 0; index < names.Length; ++index)
            {
                var field = AccessTools.DeclaredField(owner, names[index]);
                if (field == null || field.FieldType != fieldType)
                    throw new NotSupportedException("The EVE resource field " + names[index] + " changed.");
                fields[index] = field;
            }
            return fields;
        }
    }
}

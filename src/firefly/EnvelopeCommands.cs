using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Firefly;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace FireflyIdleFix
{
    // AI-generated comment: Keep every original renderer, draw order, shader and HDR value. Only
    // duplicate global-state commands between adjacent draws are eliminated.
    internal static class EnvelopeCommands
    {
        static readonly string[] colorFields =
        {
            "glow",
            "glow_hot",
            "trail_primary",
            "trail_secondary",
            "trail_tertiary",
            "trail_streak",
            "wrap_layer",
            "wrap_streak",
            "shockwave"
        };
        static readonly string[] colorProperties =
        {
            "_GlowColor",
            "_HotGlowColor",
            "_PrimaryColor",
            "_SecondaryColor",
            "_TertiaryColor",
            "_StreakColor",
            "_LayerColor",
            "_LayerStreakColor",
            "_ShockwaveColor"
        };
        static readonly int modelId = Shader.PropertyToID("_ModelScale"), envelopeId = Shader.PropertyToID("_EnvelopeScaleFactor"), randomId = Shader.PropertyToID("_RandomnessFactor");
        static readonly int[] colorIds = Array.ConvertAll(colorProperties, Shader.PropertyToID);
        static MethodInfo currentConfig;
        static PropertyInfo cameraManagerInstance;
        static FieldInfo cameraBufferRegistry;
        static Func<CommandBuffer, IntPtr> nativeBuffer;
        static bool auditPasses;
        const CameraEvent EnvelopeStage = CameraEvent.AfterForwardAlpha;
        static bool failed;
        static bool prunePasses;
#if KOE_FIREFLY_ORACLE
        static bool tested;
        static int readyFrames;
#endif
#if !KOE_RETOOLED
        static readonly int strengthId = Shader.PropertyToID("_EntryStrength");
        static readonly int disableBowshockId = Shader.PropertyToID("_DisableBowshock");
#endif
        static readonly ConditionalWeakTable<AtmoFxModule, BufferPlan> plans =
            new ConditionalWeakTable<AtmoFxModule, BufferPlan>();
        static long originalCommands, emittedCommands, totalDraws;
        struct Command
        {
            public Renderer Renderer;
            public int Property;
            public Vector4 Value;
            public bool IsColor;
        }

        sealed class BufferPlan
        {
            public CommandBuffer Buffer;
            public Material Material;
            public Command[] Commands;
            public int Passes = 3;
            public int LowerPassCandidate = 3;
            public int StableFrames;
            public bool PassOrderVerified;
#if KOE_RETOOLED
            public float EntryStrength;
            public bool DisableBowshock;
            public int ObservedInputs;
#endif
            readonly CommandBuffer[] variants = new CommandBuffer[4];
            public int CacheHits { get; private set; }
            public int VariantBuilds { get; private set; }

            public int CachedBytes
            {
                get
                {
                    int bytes = 0;
                    foreach (var buffer in variants)
                        if (buffer != null && !ReferenceEquals(buffer, Buffer))
                            bytes += buffer.sizeInBytes;
                    return bytes;
                }
            }

            public void Apply(int passes)
            {
                ReleaseInactive();
                Buffer.Clear();
                Record(Buffer, Material, passes);
                Passes = passes;
                if (passes > 0) variants[passes] = Buffer;
            }

            public bool TrySwitch(AtmoFxModule module, int passes)
            {
                var flight = FlightCamera.fetch;
                if (flight == null || flight.mainCamera == null || cameraBufferRegistry == null || nativeBuffer == null)
                    return false;
                var manager = cameraManagerInstance.GetValue(null, null);
                if (manager == null) return false;
                var registry = cameraBufferRegistry.GetValue(manager) as List<KeyValuePair<CameraEvent, CommandBuffer>>;
                if (registry == null) return false;
                int slot = 0;
                while (slot < registry.Count &&
                    (registry[slot].Key != EnvelopeStage || !ReferenceEquals(registry[slot].Value, Buffer)))
                    slot++;
                if (slot == registry.Count) return false;

                var camera = flight.mainCamera;
                var attached = camera.GetCommandBuffers(EnvelopeStage);
                IntPtr activeHandle = nativeBuffer(Buffer);
                if (activeHandle == IntPtr.Zero) return false;
                int index = 0;
                while (index < attached.Length && nativeBuffer(attached[index]) != activeHandle)
                    index++;
                if (index == attached.Length) return false;

                var next = variants[passes];
                bool cached = next != null;
                if (!cached)
                {
                    next = new CommandBuffer { name = Buffer.name };
                    try { Record(next, Material, passes); }
                    catch
                    {
                        next.Dispose();
                        throw;
                    }
                    variants[passes] = next;
                    VariantBuilds++;
                }

                // Unity appends buffers. Restore the original suffix to keep other mods in order.
                for (int i = index; i < attached.Length; i++)
                    camera.RemoveCommandBuffer(EnvelopeStage, attached[i]);
                try
                {
                    camera.AddCommandBuffer(EnvelopeStage, next);
                    registry[slot] = new KeyValuePair<CameraEvent, CommandBuffer>(EnvelopeStage, next);
                    module.fxVessel.commandBuffer = Buffer = next;
                    Passes = passes;
                }
                catch
                {
                    camera.AddCommandBuffer(EnvelopeStage, Buffer);
                    throw;
                }
                finally
                {
                    for (int i = index + 1; i < attached.Length; i++)
                        camera.AddCommandBuffer(EnvelopeStage, attached[i]);
                }

                if (cached) CacheHits++;
                return true;
            }

            public void ReleaseInactive()
            {
                for (int i = 1; i < variants.Length; i++)
                {
                    var buffer = variants[i];
                    if (buffer != null && !ReferenceEquals(buffer, Buffer))
                        buffer.Dispose();
                    variants[i] = null;
                }
            }

            public void Record(CommandBuffer target, Material material, int passes)
            {
                foreach (var command in Commands)
                {
                    if (!ReferenceEquals(command.Renderer, null))
                    {
                        if (passes == 3)
                            target.DrawRenderer(command.Renderer, material);
                        else
                            for (int pass = 0; pass < passes; pass++)
                                target.DrawRenderer(command.Renderer, material, 0, pass);
                    }
                    else if (command.IsColor)
                    {
                        target.SetGlobalColor(command.Property, command.Value);
                    }
                    else
                    {
                        target.SetGlobalVector(command.Property, command.Value);
                    }
                }
            }
        }

        public static void Bind(Harmony harmony, Type cameraManager, PropertyInfo managerInstance, bool enablePassPruning)
        {
            if (Environment.GetEnvironmentVariable("KOE_FIREFLY_GLOBALS_DISABLE") == "1")
                return;
            currentConfig = AccessTools.Method(typeof(AtmoFxModule), "GetCurrentConfig");
            if (currentConfig == null || currentConfig.ReturnType != typeof(BodyConfig))
                throw new MissingMemberException("Firefly.GetCurrentConfig");
            cameraManagerInstance = managerInstance;
            cameraBufferRegistry = AccessTools.Field(cameraManager, "cameraBuffers");
            var handle = AccessTools.Field(typeof(CommandBuffer), "m_Ptr");
            if (handle != null && handle.FieldType == typeof(IntPtr))
            {
                var reader = new DynamicMethod("ReadFireflyBufferHandle", typeof(IntPtr),
                    new[] { typeof(CommandBuffer) }, typeof(EnvelopeCommands), true);
                var code = reader.GetILGenerator();
                code.Emit(OpCodes.Ldarg_0);
                code.Emit(OpCodes.Ldfld, handle);
                code.Emit(OpCodes.Ret);
                nativeBuffer = (Func<CommandBuffer, IntPtr>)reader.CreateDelegate(typeof(Func<CommandBuffer, IntPtr>));
            }
            auditPasses = Environment.GetEnvironmentVariable("KOE_MEASURE_FIREFLY_PASSES") == "1";
            prunePasses = enablePassPruning;
#if KOE_RETOOLED
            if (prunePasses)
            {
                var update = AccessTools.DeclaredMethod(typeof(AtmoFxModule), "UpdateMaterialProperties", Type.EmptyTypes);
                if (update == null)
                    throw new MissingMethodException("Firefly.UpdateMaterialProperties");
                CaptureShaderInputs(PatchProcessor.GetOriginalInstructions(update));
                harmony.Patch(update, transpiler: new HarmonyMethod(typeof(EnvelopeCommands), "CaptureShaderInputs"));
            }
#endif
            harmony.Patch(AccessTools.Method(typeof(AtmoFxModule), "PopulateCommandBuffer"), prefix: new HarmonyMethod(typeof(EnvelopeCommands), "Populate"));
            if (prunePasses)
            {
                harmony.Patch(AccessTools.Method(typeof(AtmoFxModule), "LateUpdate"),
                    postfix: new HarmonyMethod(typeof(EnvelopeCommands), "SelectPasses"));
                harmony.Patch(AccessTools.Method(typeof(AtmoFxModule), "DestroyCommandBuffer"),
                    prefix: new HarmonyMethod(typeof(EnvelopeCommands), "Forget"));
            }
        }

#if KOE_RETOOLED
        private static List<CodeInstruction> CaptureShaderInputs(IEnumerable<CodeInstruction> source)
        {
            var code = new List<CodeInstruction>(source);
            WrapMaterialWrite(code, "_EntryStrength", "SetFloat", typeof(float), "WriteStrength");
            WrapMaterialWrite(code, "_DisableBowshock", "SetInt", typeof(int), "WriteBowshock");
            return code;
        }

        private static void WrapMaterialWrite(List<CodeInstruction> code, string property, string setter,
            Type valueType, string wrapper)
        {
            var method = AccessTools.DeclaredMethod(typeof(Material), setter, new[] { typeof(string), valueType });
            int propertyIndex = code.FindIndex(i => i.opcode == OpCodes.Ldstr && Equals(i.operand, property));
            int call = -1;
            if (method != null && propertyIndex >= 0 &&
                propertyIndex == code.FindLastIndex(i => i.opcode == OpCodes.Ldstr && Equals(i.operand, property)))
                call = code.FindIndex(propertyIndex + 1, Math.Min(16, code.Count - propertyIndex - 1),
                    i => i.Calls(method));
            if (call < 0)
                throw new NotSupportedException("Unexpected Firefly shader setter for " + property);

            // Keep the value Firefly sets. Unity 6 can write these shader uniforms but does not expose them as getters.
            var loadOwner = new CodeInstruction(OpCodes.Ldarg_0);
            loadOwner.labels.AddRange(code[call].labels);
            loadOwner.blocks.AddRange(code[call].blocks);
            code[call].labels.Clear();
            code[call].blocks.Clear();
            code[call].opcode = OpCodes.Call;
            code[call].operand = AccessTools.DeclaredMethod(typeof(EnvelopeCommands), wrapper);
            code.Insert(call, loadOwner);
        }

        private static void WriteStrength(Material material, string property, float value, AtmoFxModule owner)
        {
            material.SetFloat(property, value);
            BufferPlan plan;
            if (plans.TryGetValue(owner, out plan) && ReferenceEquals(material, plan.Material))
            {
                plan.EntryStrength = value;
                plan.ObservedInputs |= 1;
            }
        }

        private static void WriteBowshock(Material material, string property, int value, AtmoFxModule owner)
        {
            material.SetInt(property, value);
            BufferPlan plan;
            if (plans.TryGetValue(owner, out plan) && ReferenceEquals(material, plan.Material))
            {
                plan.DisableBowshock = value != 0;
                plan.ObservedInputs |= 2;
            }
        }
#endif

        static void Append(List<Command> commands, EnvelopeGlobalSlots slots, int slot, int id, Vector4 value, bool isColor)
        {
            if (slots.ShouldEmit(slot, GlobalValue.From(value.x, value.y, value.z, value.w)))
                commands.Add(new Command { Property = id, Value = value, IsColor = isColor });
        }

        static void SelectPasses(AtmoFxModule __instance)
        {
            BufferPlan plan;
            if (!prunePasses || failed || !plans.TryGetValue(__instance, out plan)) return;
            var fx = __instance.fxVessel;
            if (fx == null || !ReferenceEquals(fx.commandBuffer, plan.Buffer) ||
                !ReferenceEquals(fx.material, plan.Material)) return;
            var material = plan.Material;
            // Part creation can record commands before the active subshader has been resolved.
            if (!plan.PassOrderVerified)
            {
                if (material.passCount != 3 || material.FindPass("Glow Pass") != 0 ||
                    material.FindPass("Effects Pass") != 1 || material.FindPass("Bowshock Pass") != 2)
                    return;
                plan.PassOrderVerified = true;
            }
#if KOE_RETOOLED
            if (plan.ObservedInputs != 3) return;
            float strength = plan.EntryStrength;
            int requested = SelectPassCount(strength, plan.DisableBowshock);
#else
            float strength = material.GetFloat(strengthId);
#if KOE_FIREFLY_ORACLE
            if (!tested && FlightGlobals.ready &&
                Environment.GetEnvironmentVariable("KOE_FIREFLY_PASS_ORACLE") == "1" && ++readyFrames >= 12)
            {
                tested = true;
                EnvelopePassOracle.Run(plan.Buffer.name, plan.Material, plan.Record, SelectPassCount);
            }
#endif
            int requested = SelectPassCount(strength, material.GetInt(disableBowshockId) != 0);
#endif
            if (requested == plan.Passes)
            {
                plan.StableFrames = 0;
                return;
            }
            if (requested < plan.Passes)
            {
                if (requested != plan.LowerPassCandidate)
                {
                    plan.LowerPassCandidate = requested;
                    plan.StableFrames = 0;
                }
                if (++plan.StableFrames < 4) return;
            }
            plan.StableFrames = 0;
            try
            {
                if (!plan.TrySwitch(__instance, requested))
                    plan.Apply(requested);
                if (auditPasses)
                    Debug.Log("[KOE Firefly] Passes=" + requested + " strength=" + strength);
            }
            catch (Exception error)
            {
                failed = true;
                Forget(__instance);
                Debug.LogWarning("[KOE Firefly] Restoring command buffer: " + error);
                __instance.PopulateCommandBuffer();
            }
        }

        static void Forget(AtmoFxModule __instance)
        {
            BufferPlan plan;
            if (plans.TryGetValue(__instance, out plan))
            {
                plan.ReleaseInactive();
                plans.Remove(__instance);
            }
        }

        static int SelectPassCount(float strength, bool bowshockDisabled)
        {
            // The separate whole-effect gate owns the decision to omit glow.
            if (float.IsNaN(strength)) return 3;
            if (strength < 50f) return 1;
            return strength < 1000f || bowshockDisabled ? 2 : 3;
        }

        static bool Populate(AtmoFxModule __instance)
        {
            Forget(__instance);
            if (failed)
                return true;
            try
            {
                var fx = __instance.fxVessel;
                if (fx == null
                    || fx.commandBuffer == null
                    || fx.material == null
                    || fx.material.shader == null
                    || fx.material.shader.name != "Firefly/Firefly")
                    return true;
                var config = currentConfig.Invoke(__instance, null) as BodyConfig;
                if (config == null || config.colors == null)
                    return true;
                int drawCount = fx.fxEnvelope.Count;
                var commands = new List<Command>(drawCount * 2);
                var slots = new EnvelopeGlobalSlots();
                var palettes = new Dictionary<string, Color[]>(StringComparer.Ordinal);
                foreach (var envelope in fx.fxEnvelope)
                {
                    if (envelope.renderer == null)
                        return true;
                    Color[] colors;
                    if (!palettes.TryGetValue(envelope.partName, out colors))
                    {
                        BodyColors overrides;
                        ConfigManager.Instance.partConfigs.TryGetValue(envelope.partName, out overrides);
                        colors = new Color[colorFields.Length];
                        for (int i = 0; i < colors.Length; i++)
                        {
                            HDRColor value = null;
                            if (overrides != null)
                                overrides.fields.TryGetValue(colorFields[i], out value);
                            if (value == null)
                                value = config.colors[colorFields[i]];
                            if (value == null)
                                return true;
                            colors[i] = (Color)value;
                        }
                        palettes.Add(envelope.partName, colors);
                    }

                    float randomness = envelope.partName == "PotatoRoid" || envelope.partName == "PotatoComet" ? 1f : 0f;
                    Append(commands, slots, 0, modelId, envelope.modelScale, false);
                    Append(commands, slots, 1, envelopeId, envelope.envelopeScaleFactor, false);
                    Append(commands, slots, 2, randomId, new Vector4(randomness, randomness, 0, 0), false);
                    for (int i = 0; i < colors.Length; i++)
                        Append(commands, slots, i + 3, colorIds[i], colors[i], true);
                    commands.Add(new Command { Renderer = envelope.renderer });
                }

                var plan = new BufferPlan { Buffer = fx.commandBuffer, Material = fx.material, Commands = commands.ToArray() };
                plan.Apply(3);
                if (prunePasses)
                    plans.Add(__instance, plan);
                int emitted = commands.Count - drawCount;
                originalCommands += drawCount * 12;
                emittedCommands += emitted;
                totalDraws += drawCount;
                Debug.Log(
                    "[FireflyEnvelopeCommands] draws=" + drawCount
                    + "; palettes=" + palettes.Count
                    + "; globals=" + (drawCount * 12)
                    + "->" + emitted
                    + "; totalDraws=" + totalDraws
                    + "; totalGlobals=" + originalCommands
                    + "->" + emittedCommands
                    + "; original shaders/HDR/draw order retained"
                );
                return false;
            }
            catch (Exception ex)
            {
                failed = true;
                Debug.LogError("[FireflyEnvelopeCommands] Original path: " + ex);
                return true;
            }
        }
    }
}

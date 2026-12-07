using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Soe.Menu;
using UnityEngine;

namespace KerbalOverEngineering
{
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    internal sealed class EveParticleHolderLifetime : MonoBehaviour
    {
        private const string HolderContract = "AA9E8A48582F2B8B62B304B89A254AA011A1278B6109129F2C77E6403C9CFF6C";
        private void Awake()
        {
            if (StartupOptions.Enabled("eve-target-lifetime"))
            {
                var particleField = AppDomain.CurrentDomain.GetAssemblies()
                    .Where(assembly => assembly.GetName().Name == "Atmosphere")
                    .Select(assembly => assembly.GetType("Atmosphere.ParticleField", false))
                    .FirstOrDefault(type => type != null);
                if (particleField != null) Install(particleField);
            }
            Destroy(this);
        }

        private static void Install(Type particleField)
        {
            var init = AccessTools.DeclaredMethod(particleField, "InitGameObjects", new[] { typeof(Transform) });
            if (init == null || !MethodContract.Matches(init, HolderContract)) return;

            var prior = Harmony.GetPatchInfo(init);
            if (prior != null && (prior.Prefixes.Count > 0 || prior.Transpilers.Count > 0)) return;

            var harmony = new Harmony("koe.eve.particle-holder-lifetime");
            try
            {
                harmony.Patch(init, transpiler: new HarmonyMethod(typeof(EveParticleHolderLifetime), "Rewrite"));
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(harmony.Id);
                Debug.LogWarning("[KOE EVE Particles] Holder lifetime unavailable: " + error.Message);
            }
        }

        private static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var materialConstructor = AccessTools.Constructor(typeof(Material), new[] { typeof(Shader) });
            var materialSetter = AccessTools.PropertySetter(typeof(Renderer), "material");
            var meshGetter = AccessTools.PropertyGetter(typeof(MeshFilter), "mesh");
            int materialIndex = -1;
            int meshIndex = -1;

            for (int index = 0; index < code.Count; index++)
            {
                if (code[index].opcode == OpCodes.Newobj && Equals(code[index].operand, materialConstructor) &&
                    index + 1 < code.Count && code[index + 1].Calls(materialSetter))
                {
                    if (materialIndex >= 0 || code[index + 1].labels.Count != 0 || code[index + 1].blocks.Count != 0)
                        throw new InvalidOperationException("Ambiguous EVE particle holder material assignment.");
                    materialIndex = index;
                }
                if (code[index].Calls(meshGetter))
                {
                    if (meshIndex >= 0)
                        throw new InvalidOperationException("Ambiguous EVE particle holder mesh access.");
                    meshIndex = index;
                }
            }

            if (materialIndex < 0 || meshIndex < 0)
                throw new InvalidOperationException("EVE particle holder allocation pattern changed.");

            code[materialIndex].opcode = OpCodes.Nop;
            code[materialIndex].operand = null;
            code[materialIndex + 1].opcode = OpCodes.Call;
            code[materialIndex + 1].operand = AccessTools.DeclaredMethod(typeof(EveParticleHolderLifetime),
                "AssignMaterial");
            code[meshIndex].opcode = OpCodes.Call;
            code[meshIndex].operand = AccessTools.DeclaredMethod(typeof(EveParticleHolderLifetime), "GetMesh");
            return code;
        }

        private static void AssignMaterial(Renderer renderer, Shader shader)
        {
            var owner = renderer.gameObject.AddComponent<EveParticleHolderAssets>();
            owner.AssignMaterial(renderer, shader);
        }

        private static Mesh GetMesh(MeshFilter filter)
        {
            var owner = filter.GetComponent<EveParticleHolderAssets>();
            return owner.GetMesh(filter);
        }
    }

    internal sealed class EveParticleHolderAssets : MonoBehaviour
    {
        private Material material;
        private Mesh mesh;

        internal void AssignMaterial(Renderer renderer, Shader shader)
        {
            material = new Material(shader);
            renderer.material = material;
        }

        internal Mesh GetMesh(MeshFilter filter)
        {
            var shared = filter.sharedMesh;
            var instance = filter.mesh;
            if (instance != shared) mesh = instance;
            return instance;
        }

        private void OnDestroy()
        {
            var oldMesh = mesh;
            var oldMaterial = material;
            mesh = null;
            material = null;
            if (oldMesh != null) Destroy(oldMesh);
            if (oldMaterial != null) Destroy(oldMaterial);
        }
    }
}

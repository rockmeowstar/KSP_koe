using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Parallax;
using UnityEngine;
using Object = UnityEngine.Object;

internal static class ParallaxSharedScatterMeshes
{
    const string StockModels = "Parallax_StockScatterTextures/Models/";
    static readonly Dictionary<string, Mesh> stockMeshes = new Dictionary<string, Mesh>(StringComparer.Ordinal);
    static readonly HashSet<Mesh> borrowed = new HashSet<Mesh>();
    static int sharedReads;
    static int ownedReads;
    static readonly MethodInfo GetModel = AccessTools.DeclaredMethod(typeof(GameDatabase), "GetModel",
                                                                     new[] { typeof(string) });
    static readonly MethodInfo GetMesh = AccessTools.PropertyGetter(typeof(MeshFilter), "mesh");
    static readonly MethodInfo Destroy = AccessTools.DeclaredMethod(typeof(Object), "Destroy",
                                                                    new[] { typeof(Object) });

    internal static void Install(Harmony harmony)
    {
        Patch(harmony, typeof(ConfigLoader), "PerformAdditionalOperations", "ProbeModelWithoutCloning");
        Patch(harmony, typeof(ScatterRenderer), "Prerequisites", "ReplaceRenderMeshes");
        Patch(harmony, typeof(ScatterRenderer), "Cleanup", "KeepStockMeshes");
        Patch(harmony, typeof(Scatter), "CalculateSqrLargestBound", "ReplaceBoundsMesh");
        harmony.Patch(AccessTools.DeclaredMethod(typeof(ScatterManager), "DominantBodyLoaded",
                      new[] { typeof(string), typeof(bool) }),
            postfix: new HarmonyMethod(typeof(ParallaxSharedScatterMeshes), "ReportBody"));
    }

    static void Patch(Harmony harmony, Type type, string method, string rewrite)
    {
        var original = AccessTools.DeclaredMethod(type, method);
        if (original == null)
            throw new MissingMethodException(type.FullName, method);
        harmony.Patch(original, transpiler: new HarmonyMethod(typeof(ParallaxSharedScatterMeshes), rewrite));
    }

    static IEnumerable<CodeInstruction> ReplaceRenderMeshes(IEnumerable<CodeInstruction> source)
    {
        return ReplaceMeshReads(source, true, 3, "RenderMesh");
    }

    static IEnumerable<CodeInstruction> ReplaceBoundsMesh(IEnumerable<CodeInstruction> source)
    {
        return ReplaceMeshReads(source, false, 1, "BoundsMesh");
    }

    static IEnumerable<CodeInstruction> ProbeModelWithoutCloning(IEnumerable<CodeInstruction> source)
    {
        var code = source.ToList();
        var checks = code.Where(instruction => instruction.Calls(GetModel)).ToArray();
        if (checks.Length != 3)
            throw new InvalidOperationException("Unexpected Parallax scatter model checks");
        var prefab = AccessTools.DeclaredMethod(typeof(GameDatabase), "GetModelPrefab", new[] { typeof(string) });
        foreach (var instruction in checks)
            instruction.operand = prefab;
        return code;
    }

    static IEnumerable<CodeInstruction> ReplaceMeshReads(IEnumerable<CodeInstruction> source,
                                                           bool instantiatesMesh, int required, string replacement)
    {
        var code = source.ToList();
        int count = 0;
        int arguments = instantiatesMesh ? 3 : 2;
        for (int i = 0; i < code.Count - arguments; i++)
        {
            if (!code[i].Calls(GetModel))
                continue;
            var component = code[i + 1].operand as MethodInfo;
            var instantiate = instantiatesMesh ? code[i + 3].operand as MethodInfo : null;
            if (component == null || component.DeclaringType != typeof(GameObject) ||
                component.Name != "GetComponent" || component.ReturnType != typeof(MeshFilter) ||
                !code[i + 2].Calls(GetMesh) ||
                (instantiatesMesh && (instantiate == null || instantiate.DeclaringType != typeof(Object) ||
                                      instantiate.Name != "Instantiate" || instantiate.ReturnType != typeof(Mesh))))
                throw new InvalidOperationException("Parallax scatter model accessor changed");
            code[i].opcode = OpCodes.Call;
            code[i].operand = AccessTools.DeclaredMethod(typeof(ParallaxSharedScatterMeshes), replacement);
            for (int offset = 1; offset <= arguments; offset++)
            {
                code[i + offset].opcode = OpCodes.Nop;
                code[i + offset].operand = null;
            }
            count++;
        }
        if (count != required)
            throw new InvalidOperationException("Unexpected Parallax scatter model count " + count);
        return code;
    }

    static IEnumerable<CodeInstruction> KeepStockMeshes(IEnumerable<CodeInstruction> source)
    {
        foreach (var instruction in source)
        {
            if (instruction.Calls(Destroy))
                instruction.operand = AccessTools.DeclaredMethod(typeof(ParallaxSharedScatterMeshes), "DestroyOwned");
            yield return instruction;
        }
    }

    static Mesh FindStockMesh(GameDatabase database, string path)
    {
        if (path == null || !path.StartsWith(StockModels, StringComparison.Ordinal))
            return null;
        Mesh mesh;
        if (stockMeshes.TryGetValue(path, out mesh) && mesh != null)
            return mesh;
        var model = database.GetModelPrefab(path);
        var filter = model == null ? null : model.GetComponent<MeshFilter>();
        mesh = filter == null || model.GetComponentsInChildren<MonoBehaviour>(true).Length != 0 ?
            null : filter.sharedMesh;
        if (mesh != null)
            stockMeshes[path] = mesh;
        return mesh;
    }

    static Mesh BoundsMesh(GameDatabase database, string path)
    {
        var mesh = FindStockMesh(database, path);
        return mesh != null ? mesh : database.GetModel(path).GetComponent<MeshFilter>().mesh;
    }

    static Mesh RenderMesh(GameDatabase database, string path)
    {
        var mesh = FindStockMesh(database, path);
        if (mesh == null)
        {
            ownedReads++;
            return Object.Instantiate(database.GetModel(path).GetComponent<MeshFilter>().mesh);
        }
        sharedReads++;
        borrowed.Add(mesh);
        return mesh;
    }

    static void DestroyOwned(Object asset)
    {
        var mesh = asset as Mesh;
        if (mesh == null || !borrowed.Contains(mesh))
            Object.Destroy(asset);
    }

    static void ReportBody(string bodyName)
    {
        if (sharedReads == 0 && ownedReads == 0)
            return;
        Debug.Log("[SOE Shared Scatter Meshes] " + bodyName + " shared=" + sharedReads +
                  " owned=" + ownedReads + " uniqueStockMeshes=" + borrowed.Count);
        sharedReads = 0;
        ownedReads = 0;
    }
}

#if !SOE_PARALLAX_RELEASE
[KSPAddon(KSPAddon.Startup.Instantly, true)]
#endif
public sealed class SoeSharedScatterMeshesBootstrap : MonoBehaviour
{
    const string Owner = "soe.experimental.parallax-shared-meshes";

    void Awake()
    {
        if (ParallaxSettings.Get("SOE_PARALLAX_SHARED_SCATTER_MESHES") != "1")
            return;
        var harmony = new Harmony(Owner);
        try
        {
            ParallaxSharedScatterMeshes.Install(harmony);
            Debug.Log("[SOE Shared Scatter Meshes] Installed");
        }
        catch (Exception exception)
        {
            harmony.UnpatchAll(Owner);
            Debug.LogException(exception);
        }
    }
}

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Debug = UnityEngine.Debug;
#if KOE_STOCK_RESIDENCY
using ParallaxSettings = KoeStockTextureSettings;
#endif

// Experimental stock-only scope. The database and the audited prefab materials
// are the only permitted owners of a retired DDS texture.
internal sealed class StockDormantPartTextures
{
    const string Log = "[SOE Dormant Part Textures] ";
    static StockDormantPartTextures current;
    readonly MonoBehaviour host;
    readonly Func<string, Texture2D> loadDds;
    readonly bool includeVariants = ParallaxSettings.Get("SOE_STOCK_PART_VARIANT_EVICTION") == "1";
    readonly Dictionary<string, Entry> retired = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<GameObject, List<Entry>> byPrefab = new Dictionary<GameObject, List<Entry>>();
    readonly Dictionary<Material, List<Entry>> byVariant = new Dictionary<Material, List<Entry>>();
    readonly Dictionary<string, GameObject> models = new Dictionary<string, GameObject>(StringComparer.Ordinal);
    readonly bool spaceCenterReadsPrefabsOnDemand;
    readonly bool initialSpaceCenterRetirement;
    Coroutine scan;

    internal StockDormantPartTextures(MonoBehaviour host, Harmony harmony)
    {
        this.host = host;
        var loader = new DatabaseLoaderTexture_DDS();
#if KOE_RETOOLED
        var read = AccessTools.DeclaredMethod(typeof(DatabaseLoaderTexture_DDS), "Read",
            new[] { typeof(string), typeof(bool) });
        var readDds = (Func<string, bool, Texture2D>)Delegate.CreateDelegate(
            typeof(Func<string, bool, Texture2D>), loader, read);
        loadDds = path => readDds(path,
            KSP.Retooled.Content.NormalMapTextures.IsNormalMapName(Path.GetFileNameWithoutExtension(path)));
#else
        loadDds = (Func<string, Texture2D>)Delegate.CreateDelegate(typeof(Func<string, Texture2D>), loader,
            AccessTools.DeclaredMethod(typeof(DatabaseLoaderTexture_DDS), "Read", new[] { typeof(string) }));
#endif
        Patch(harmony, typeof(ProtoPartSnapshot), "Load", "BeforePart", typeof(Vessel), typeof(bool));
        if (includeVariants)
            Patch(harmony, typeof(ModulePartVariants), "ApplyVariant", "BeforeVariant",
                  typeof(Part), typeof(Transform), typeof(PartVariant), typeof(Material[]), typeof(bool), typeof(int));
        Patch(harmony, typeof(GameDatabase), "GetTexture", "BeforeTexture", typeof(string), typeof(bool));
        Patch(harmony, typeof(GameDatabase), "GetTextureInfo", "BeforeTexture", typeof(string));
        Patch(harmony, typeof(GameDatabase), "GetTextureIn", "BeforeTextureIn", typeof(string), typeof(string), typeof(bool));
        Patch(harmony, typeof(GameDatabase), "GetTextureInfoIn", "BeforeTextureIn", typeof(string), typeof(string));
        foreach (string getter in new[] { "GetModel", "GetModelPrefab" })
            Patch(harmony, typeof(GameDatabase), getter, "BeforeModel", typeof(string));
        foreach (string getter in new[] { "GetModelIn", "GetModelPrefabIn" })
            Patch(harmony, typeof(GameDatabase), getter, "BeforeModelIn", typeof(string));
        spaceCenterReadsPrefabsOnDemand = HookSpaceCenterConsumers(harmony);
        initialSpaceCenterRetirement = spaceCenterReadsPrefabsOnDemand &&
#if KOE_STOCK_RESIDENCY
            (KoeTextureReplacement.Current != null ||
#else
            (StockGalaxyCubemap.PreparedPack != null ||
#endif
             Environment.GetEnvironmentVariable("SOE_STOCK_KSC_INITIAL_RETIREMENT") == "1");
        current = this;
        if (initialSpaceCenterRetirement)
            GameEvents.onLevelWasLoadedGUIReady.Add(SpaceCenterReady);
        GameEvents.onFlightReady.Add(FlightReady);
    }

    static void Patch(Harmony harmony, Type type, string method, string prefix, params Type[] arguments)
    {
        var original = AccessTools.DeclaredMethod(type, method, arguments);
        if (original == null)
            throw new MissingMethodException(type.FullName, method);
        harmony.Patch(original, prefix: new HarmonyMethod(typeof(StockDormantPartTextures), prefix));
    }

    static bool HookSpaceCenterConsumers(Harmony harmony)
    {
        var loadShip = AccessTools.DeclaredMethod(typeof(ShipConstruct), "LoadShip",
            new[] { typeof(ConfigNode), typeof(uint), typeof(bool), typeof(string).MakeByRefType() });
        var snapshot = AccessTools.DeclaredMethod(typeof(CraftThumbnail), "TakePartSnapshot",
            new[] { typeof(string), typeof(StoredPart), typeof(Part), typeof(int), typeof(string),
                    typeof(string).MakeByRefType(), typeof(float), typeof(float), typeof(float),
                    typeof(float), typeof(float), typeof(int) });
        if (loadShip == null || snapshot == null)
            return false;
        var transpiler = new HarmonyMethod(typeof(StockDormantPartTextures), "ReplacePrefabClone");
        try
        {
            if (!HasPrefabClone(loadShip, "partPrefab") || !HasPrefabClone(snapshot, "iconPrefab"))
                return false;
            harmony.Patch(loadShip, transpiler: transpiler);
            harmony.Patch(snapshot, transpiler: transpiler);
            return true;
        }
        catch (Exception exception)
        {
            harmony.Unpatch(loadShip, transpiler.method);
            harmony.Unpatch(snapshot, transpiler.method);
            Debug.LogWarning(Log + "space center uses bulk restore: " + exception.GetBaseException().Message);
            return false;
        }
    }

    static bool HasPrefabClone(MethodBase method, string field)
    {
        var instructions = PatchProcessor.GetOriginalInstructions(method);
        return PrefabCloneSites(instructions, field).Count() == 1;
    }

    static IEnumerable<CodeInstruction> PrefabCloneSites(IList<CodeInstruction> instructions, string fieldName)
    {
        var field = AccessTools.DeclaredField(typeof(AvailablePart), fieldName);
        for (int i = 1; i < instructions.Count; i++)
        {
            var call = instructions[i].operand as MethodInfo;
            if (instructions[i - 1].LoadsField(field) && instructions[i].opcode == OpCodes.Call &&
                call != null && call.DeclaringType == typeof(UnityEngine.Object) && call.IsGenericMethod &&
                call.Name == "Instantiate" && call.GetParameters().Length == 1 &&
                call.ReturnType == field.FieldType)
                yield return instructions[i];
        }
    }

    static IEnumerable<CodeInstruction> ReplacePrefabClone(IEnumerable<CodeInstruction> instructions,
                                                            MethodBase __originalMethod)
    {
        bool loadsShip = __originalMethod.DeclaringType == typeof(ShipConstruct);
        var code = instructions.ToList();
        var clone = PrefabCloneSites(code, loadsShip ? "partPrefab" : "iconPrefab").Single();
        clone.operand = AccessTools.DeclaredMethod(typeof(StockDormantPartTextures),
            loadsShip ? "ClonePart" : "CloneIcon");
        return code;
    }

    static Part ClonePart(Part prefab)
    {
        if (current != null && current.retired.Count != 0 && prefab != null)
            current.RestorePrefab(prefab.gameObject);
        return UnityEngine.Object.Instantiate(prefab);
    }

    static GameObject CloneIcon(GameObject prefab)
    {
        if (current != null && current.retired.Count != 0 && prefab != null)
            current.RestorePrefab(prefab);
        return UnityEngine.Object.Instantiate(prefab);
    }

    internal void SceneSwitch(GameScenes destination)
    {
        StopScan();
        if (destination == GameScenes.FLIGHT)
            return;
        if (destination == GameScenes.SPACECENTER && spaceCenterReadsPrefabsOnDemand)
        {
            Debug.Log(Log + "spaceCenterDeferred=" + retired.Count);
            return;
        }
        RestoreAll();
    }

    internal void Dispose(bool quitting)
    {
        GameEvents.onFlightReady.Remove(FlightReady);
        if (initialSpaceCenterRetirement)
            GameEvents.onLevelWasLoadedGUIReady.Remove(SpaceCenterReady);
        StopScan();
        if (!quitting)
            RestoreAll();
        current = null;
    }

    void StopScan()
    {
        if (scan == null)
            return;
        host.StopCoroutine(scan);
        scan = null;
    }

    void FlightReady()
    {
        if (scan == null && retired.Count == 0)
        {
            byPrefab.Clear();
            byVariant.Clear();
            scan = host.StartCoroutine(FindDormant(true));
        }
    }

    void SpaceCenterReady(GameScenes scene)
    {
        if (scene == GameScenes.SPACECENTER && scan == null && retired.Count == 0)
            scan = host.StartCoroutine(FindDormant(false));
    }

    static void BeforePart(ProtoPartSnapshot __instance)
    {
        if (current != null && __instance.partPrefab != null)
            current.RestorePrefab(__instance.partPrefab.gameObject);
    }

    static void BeforeVariant(PartVariant variant)
    {
        if (current == null || variant == null || variant.Materials == null || current.byVariant.Count == 0)
            return;
        foreach (var material in variant.Materials)
        {
            List<Entry> entries;
            if (material != null && current.byVariant.TryGetValue(material, out entries))
                current.RestoreEntries(entries);
        }
    }

    static void BeforeTexture(string __0)
    {
        Entry entry;
        if (current != null && __0 != null && current.retired.TryGetValue(__0, out entry))
            current.Restore(entry);
    }

    static void BeforeTextureIn(string __0, string __1)
    {
        if (__0 != null && __1 != null && current != null && current.retired.Count != 0)
            BeforeTexture(__0.Substring(0, __0.LastIndexOf('/') + 1) + __1);
    }

    static void BeforeModel(string __0)
    {
        GameObject root;
        if (current != null && __0 != null && current.models.TryGetValue(__0, out root))
            current.RestorePrefab(root);
    }

    static void BeforeModelIn(string __0)
    {
        if (current == null || __0 == null || current.retired.Count == 0)
            return;
        // GetModelIn selects the first root in the stock database order.
        foreach (var model in GameDatabase.Instance.databaseModel)
        {
            if (model == null)
                continue;
            string path = model.name;
            int slash = path.LastIndexOf('/');
            if (slash != __0.Length || !path.StartsWith(__0, StringComparison.Ordinal))
                continue;
            current.RestorePrefab(model);
            return;
        }
    }

    IEnumerator FindDormant(bool inFlight)
    {
        if (inFlight)
            yield return new WaitForSecondsRealtime(5);
        var prefabOwners = new Dictionary<Renderer, GameObject>();
        var variantOwners = new Dictionary<Material, HashSet<GameObject>>();
        var liveVariants = new HashSet<Material>();
        var inUse = new HashSet<string>(StringComparer.Ordinal);
        if (includeVariants)
        {
            if (FlightGlobals.Vessels != null)
                foreach (var vessel in FlightGlobals.Vessels)
                {
                    if (vessel == null)
                        continue;
                    if (vessel.parts != null)
                        foreach (var part in vessel.parts)
                            if (part != null && part.partInfo != null)
                                inUse.Add(part.partInfo.name);
                    ProtectProtoParts(inUse, vessel.protoVessel);
                }
            var game = HighLogic.CurrentGame;
            if (!inFlight && game != null && game.flightState != null && game.flightState.protoVessels != null)
                foreach (var vessel in game.flightState.protoVessels)
                    ProtectProtoParts(inUse, vessel);
        }
        foreach (var available in PartLoader.LoadedPartsList)
        {
            var part = available == null ? null : available.partPrefab;
            if (part == null)
                continue;
            bool cargo = part.FindModuleImplementing<ModuleCargoPart>() != null;
            bool protect = cargo || inUse.Contains(available.name);
            if (includeVariants && part.variants != null && part.variants.variantList != null)
                foreach (var variant in part.variants.variantList)
                {
                    if (variant == null || variant.Materials == null)
                        continue;
                    foreach (var material in variant.Materials)
                    {
                        if (material == null)
                            continue;
                        if (protect)
                        {
                            liveVariants.Add(material);
                            continue;
                        }
                        HashSet<GameObject> owners;
                        if (!variantOwners.TryGetValue(material, out owners))
                        {
                            owners = new HashSet<GameObject>();
                            variantOwners.Add(material, owners);
                        }
                        owners.Add(part.gameObject);
                    }
                }
            if (protect || (!includeVariants && part.variants != null))
                continue;
            Register(prefabOwners, part.gameObject);
            Register(prefabOwners, available.iconPrefab);
        }
        models.Clear();
        foreach (var prefab in GameDatabase.Instance.databaseModel)
        {
            if (prefab == null || !IsStockPartPath(prefab.name) || models.ContainsKey(prefab.name))
                continue;
            models.Add(prefab.name, prefab);
            Register(prefabOwners, prefab);
        }
        yield return null;
        var candidates = new Dictionary<Texture2D, Entry>();
        foreach (var info in GameDatabase.Instance.databaseTexture)
        {
            if (info == null || info.texture == null || info.file == null || !IsStockPartPath(info.name) ||
                !string.Equals(info.file.fileExtension, "dds", StringComparison.OrdinalIgnoreCase))
                continue;
            var texture = info.texture;
            if (!texture.isReadable && Math.Max(texture.width, texture.height) >= 512 && Supported(texture.format))
                candidates[texture] = new Entry(info);
        }
        foreach (var info in GameDatabase.Instance.databaseTexture)
        {
            Entry entry;
            if (info != null && info.texture != null && candidates.TryGetValue(info.texture, out entry) &&
                !ReferenceEquals(info, entry.Info))
                entry.Protected = true;
        }
        yield return null;
        var materialSlots = new Dictionary<Material, List<Slot>>();
        var properties = new List<int>();
        var parallaxMaterials = StockScaledTextureResidency.GetParallaxMaterials();
        foreach (var material in Resources.FindObjectsOfTypeAll<Material>())
        {
            if (material == null || parallaxMaterials.Contains(material) || material.shader == null)
                continue;
            bool stockMaterial = material.shader.name.StartsWith("KSP/", StringComparison.Ordinal);
            material.GetTexturePropertyNameIDs(properties);
            foreach (int property in properties)
            {
                var texture = material.GetTexture(property) as Texture2D;
                Entry entry;
                if (texture == null || !candidates.TryGetValue(texture, out entry))
                    continue;
                if (!stockMaterial || liveVariants.Contains(material))
                {
                    entry.Protected = true;
                    continue;
                }
                List<Slot> slots;
                if (!materialSlots.TryGetValue(material, out slots))
                {
                    slots = new List<Slot>();
                    materialSlots.Add(material, slots);
                }
                var slot = new Slot(material, property, entry);
                HashSet<GameObject> owners;
                if (variantOwners.TryGetValue(material, out owners))
                    slot.Roots.UnionWith(owners);
                slots.Add(slot);
                entry.Slots.Add(slot);
            }
        }
        var materials = new List<Material>();
        foreach (var renderer in Resources.FindObjectsOfTypeAll<Renderer>())
        {
            if (renderer == null)
                continue;
            GameObject root;
            prefabOwners.TryGetValue(renderer, out root);
            if (renderer.isVisible || renderer.gameObject.scene.IsValid() && renderer.gameObject.activeInHierarchy)
                root = null;
            renderer.GetSharedMaterials(materials);
            foreach (var material in materials)
            {
                List<Slot> slots;
                if (material == null || !materialSlots.TryGetValue(material, out slots))
                    continue;
                foreach (var slot in slots)
                    if (root == null)
                        slot.Entry.Protected = true;
                    else
                        slot.Roots.Add(root);
            }
        }
        long bytes = 0;
        var eviction = Stopwatch.StartNew();
        foreach (var entry in candidates.Values)
        {
            var texture = entry.Info.texture;
            if (entry.Protected || texture == null || entry.Slots.Count == 0 ||
                entry.Slots.Any(slot => slot.Roots.Count == 0 || slot.Material.GetTexture(slot.Property) != texture) ||
                retired.ContainsKey(entry.Info.name))
                continue;
            foreach (var slot in entry.Slots)
            {
                if (variantOwners.ContainsKey(slot.Material))
                {
                    List<Entry> variants;
                    if (!byVariant.TryGetValue(slot.Material, out variants))
                    {
                        variants = new List<Entry>();
                        byVariant.Add(slot.Material, variants);
                    }
                    if (!variants.Contains(entry))
                        variants.Add(entry);
                }
                foreach (var root in slot.Roots)
                {
                    List<Entry> list;
                    if (!byPrefab.TryGetValue(root, out list))
                    {
                        list = new List<Entry>();
                        byPrefab.Add(root, list);
                    }
                    if (!list.Contains(entry))
                        list.Add(entry);
                }
                slot.Material.SetTexture(slot.Property, null);
#if KOE_STOCK_RESIDENCY
                StockTextureSlotOwnership.Mark(slot.Material, slot.Property, entry);
#endif
            }
            retired.Add(entry.Info.name, entry);
            entry.Info.texture = null;
            bytes += entry.ByteSize;
            UnityEngine.Object.Destroy(texture);
        }
        Debug.Log(Log + "retired=" + retired.Count + " nominalBytes=" + bytes +
                  " evictionMs=" + eviction.Elapsed.TotalMilliseconds.ToString("F1"));
        scan = null;
    }

    static void Register(Dictionary<Renderer, GameObject> roots, GameObject root)
    {
        if (root == null)
            return;
        foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
            roots[renderer] = root;
    }

    static void ProtectProtoParts(HashSet<string> inUse, ProtoVessel vessel)
    {
        if (vessel == null || vessel.protoPartSnapshots == null)
            return;
        foreach (var part in vessel.protoPartSnapshots)
            if (part != null)
                inUse.Add(part.partName);
    }

    static bool IsStockPartPath(string path)
    {
        return path != null && (path.StartsWith("Squad/Parts/", StringComparison.OrdinalIgnoreCase) ||
               path.StartsWith("SquadExpansion/MakingHistory/Parts/", StringComparison.OrdinalIgnoreCase) ||
               path.StartsWith("SquadExpansion/Serenity/Parts/", StringComparison.OrdinalIgnoreCase));
    }

    static bool Supported(TextureFormat format)
    {
        return format == TextureFormat.DXT1 || format == TextureFormat.DXT5 ||
               format == TextureFormat.BC4 || format == TextureFormat.BC7;
    }

    void RestorePrefab(GameObject root)
    {
        List<Entry> entries;
        if (byPrefab.TryGetValue(root, out entries))
            RestoreEntries(entries);
    }

    void RestoreEntries(List<Entry> entries)
    {
        while (entries.Count > 0)
            Restore(entries[0], requireDatabaseTexture: false);
    }

    void RestoreAll()
    {
        int count = retired.Count;
        var timer = Stopwatch.StartNew();
        foreach (var entry in retired.Values.ToArray())
            Restore(entry);
        byPrefab.Clear();
        byVariant.Clear();
        models.Clear();
        if (count > 0)
            Debug.Log(Log + "sceneRestore=" + count + " ms=" + timer.Elapsed.TotalMilliseconds.ToString("F1"));
    }

    void Restore(Entry entry, bool requireDatabaseTexture = true)
    {
        if (entry.Info.texture != null)
        {
#if KOE_STOCK_RESIDENCY
            foreach (var slot in entry.Slots)
                StockTextureSlotOwnership.Forget(slot.Material, slot.Property, entry);
#endif
            UnlinkRestored(entry);
            return;
        }
#if KOE_STOCK_RESIDENCY
        if (!requireDatabaseTexture && !entry.Slots.Any(slot => NeedsRestore(slot, entry)))
        {
            // A prefab only needs textures for slots that still belong to KOE.
            // Keep the by-name retirement so an explicit database lookup can load it.
            DetachSlots(entry);
            return;
        }
#endif
        var texture = loadDds(entry.Info.file.fullPath);
        if (texture == null || texture.graphicsFormat != entry.Sampler.GraphicsFormat ||
            texture.width != entry.Width || texture.height != entry.Height || texture.mipmapCount != entry.Mips)
        {
            UnityEngine.Object.Destroy(texture);
            throw new InvalidDataException("Stock DDS no longer matches the loaded texture: " + entry.Info.name);
        }
        texture.name = entry.Name;
        entry.Sampler.Apply(texture);
        entry.Info.texture = texture;
        foreach (var slot in entry.Slots)
            if (NeedsRestore(slot, entry))
                slot.Material.SetTexture(slot.Property, texture);
        UnlinkRestored(entry);
    }

    static bool NeedsRestore(Slot slot, Entry entry)
    {
        return slot.Material != null && slot.Material.GetTexture(slot.Property) == null
#if KOE_STOCK_RESIDENCY
            && StockTextureSlotOwnership.Owns(slot.Material, slot.Property, entry)
#endif
            ;
    }

    void UnlinkRestored(Entry entry)
    {
        retired.Remove(entry.Info.name);
        DetachSlots(entry);
        if (retired.Count == 0)
            models.Clear();
    }

    void DetachSlots(Entry entry)
    {
        foreach (var slot in entry.Slots)
        {
            RemoveIndexEntry(byVariant, slot.Material, entry);
            foreach (var root in slot.Roots)
                RemoveIndexEntry(byPrefab, root, entry);
        }
        entry.Slots.Clear();
    }

    static void RemoveIndexEntry<TKey>(Dictionary<TKey, List<Entry>> index, TKey key, Entry entry)
    {
        List<Entry> entries;
        if (index.TryGetValue(key, out entries) && entries.Remove(entry) && entries.Count == 0)
            index.Remove(key);
    }

    sealed class Entry
    {
        internal readonly GameDatabase.TextureInfo Info;
        internal readonly StockTextureSampler Sampler;
        internal readonly int Width, Height, Mips;
        internal readonly long ByteSize;
        internal readonly string Name;
        internal readonly List<Slot> Slots = new List<Slot>();
        internal bool Protected;

        internal Entry(GameDatabase.TextureInfo info)
        {
            Info = info;
            var texture = info.texture;
            Sampler = new StockTextureSampler(texture);
            Name = texture.name;
            Width = texture.width;
            Height = texture.height;
            Mips = texture.mipmapCount;
            int block = texture.format == TextureFormat.DXT1 || texture.format == TextureFormat.BC4 ? 8 : 16;
            for (int mip = 0; mip < Mips; mip++)
                ByteSize += (long)((Math.Max(1, Width >> mip) + 3) / 4) *
                                  ((Math.Max(1, Height >> mip) + 3) / 4) * block;
        }
    }

    sealed class Slot
    {
        internal readonly Material Material;
        internal readonly int Property;
        internal readonly Entry Entry;
        internal readonly HashSet<GameObject> Roots = new HashSet<GameObject>();

        internal Slot(Material material, int property, Entry entry)
        {
            Material = material;
            Property = property;
            Entry = entry;
        }
    }
}

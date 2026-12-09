using System;
using System.Collections.Generic;
using Upgradeables;
using UnityEngine;

// Matches stock geometry to the subsystem that can activate it.
internal static class StockSceneryRenderers
{
    internal static Dictionary<Renderer, HashSet<string>> Find(bool includeFacilities = false,
                                                               bool includeDetachedCities = false,
                                                               bool includeFacilityEffects = false)
    {
        var roots = new Dictionary<Renderer, HashSet<string>>();
        foreach (var step in Populate(roots, includeFacilities, includeDetachedCities, includeFacilityEffects))
        {
        }
        return roots;
    }

    internal static IEnumerable<int> Populate(Dictionary<Renderer, HashSet<string>> roots,
                                               bool includeFacilities, bool includeDetachedCities,
                                               bool includeFacilityEffects, GameObject waterEffect = null)
    {
        // Each yield marks a boundary where the residency scan can pause.
        foreach (var body in FlightGlobals.Bodies)
        {
            AddCities(roots, body.pqsController, "city:" + body.bodyName);
            if (waterEffect != null && body.ocean)
                AddRoot(roots, waterEffect, "water:" + body.bodyName);
            yield return 0;
        }
        foreach (var template in Resources.FindObjectsOfTypeAll<PSystemBody>())
        {
            if (template != null && template.celestialBody != null)
                AddCities(roots, template.pqsVersion, "city:" + template.celestialBody.bodyName);
            yield return 0;
        }
        var manager = ROCManager.Instance;
        if (manager != null && manager.RocTypeObjects != null && manager.rocDefinitions != null)
        {
            foreach (var definition in manager.rocDefinitions)
            {
                GameObject template;
                if (definition.myCelestialBodies == null ||
                    !manager.RocTypeObjects.TryGetValue(definition.type, out template) || template == null)
                    continue;
                var prefab = AssetBase.GetPrefab(definition.prefabName);
                foreach (var body in definition.myCelestialBodies)
                {
                    AddRoot(roots, template, "roc:" + body.name);
                    AddRoot(roots, prefab, "roc:" + body.name);
                }
                yield return 0;
            }
        }
        foreach (var instance in Resources.FindObjectsOfTypeAll<ROC>())
        {
            if (instance != null && instance.myCelestialBodies != null)
                foreach (var body in instance.myCelestialBodies)
                    AddRoot(roots, instance.gameObject, "roc:" + body.name);
            yield return 0;
        }
        if (includeDetachedCities)
        {
            foreach (var city in Resources.FindObjectsOfTypeAll<PQSCity>())
            {
                if (city != null && city.celestialBody != null)
                    AddRoot(roots, city.gameObject, "landmark:" + city.celestialBody.bodyName);
                yield return 0;
            }
            foreach (var city in Resources.FindObjectsOfTypeAll<PQSCity2>())
            {
                if (city != null && city.celestialBody != null)
                    AddRoot(roots, city.gameObject, "landmark:" + city.celestialBody.bodyName);
                yield return 0;
            }
            foreach (var template in Resources.FindObjectsOfTypeAll<PSystemBody>())
            {
                if (template == null || template.celestialBody == null || template.pqsVersion == null)
                    continue;
                string role = "landmark:" + template.celestialBody.bodyName;
                foreach (var city in template.pqsVersion.GetComponentsInChildren<PQSCity>(true))
                    AddRoot(roots, city.gameObject, role);
                foreach (var city in template.pqsVersion.GetComponentsInChildren<PQSCity2>(true))
                    AddRoot(roots, city.gameObject, role);
                yield return 0;
            }
        }
        if (includeFacilities)
            foreach (var step in AddFacilities(roots, includeFacilityEffects))
                yield return step;
    }

    static IEnumerable<int> AddFacilities(Dictionary<Renderer, HashSet<string>> roots, bool includeEffects)
    {
        var setup = PSystemSetup.Instance;
        if (setup == null || setup.SpaceCenterFacilities == null)
            yield break;
        var visited = new HashSet<UpgradeableFacility>();
        foreach (var facility in setup.SpaceCenterFacilities)
        {
            if (facility == null || facility.hostBody == null || facility.facilityTransform == null)
                continue;
            string role = "facility:" + facility.hostBody.bodyName;
            AddFacilityRoot(roots, facility.facilityTransform.gameObject, role, includeEffects);
            yield return 0;
            var building = facility.facilityTransform.GetComponentInParent<UpgradeableFacility>();
            foreach (var step in AddFacilityLevels(roots, visited, building, role, includeEffects))
                yield return step;
            foreach (var child in facility.facilityTransform.GetComponentsInChildren<UpgradeableFacility>(true))
                foreach (var step in AddFacilityLevels(roots, visited, child, role, includeEffects))
                    yield return step;
        }
    }

    static IEnumerable<int> AddFacilityLevels(Dictionary<Renderer, HashSet<string>> roots,
                                               HashSet<UpgradeableFacility> visited,
                                               UpgradeableFacility facility, string role, bool includeEffects)
    {
        if (facility == null || facility.UpgradeLevels == null || !visited.Add(facility))
            yield break;
        foreach (var level in facility.UpgradeLevels)
        {
            if (level == null)
                continue;
            AddFacilityRoot(roots, level.facilityPrefab, role, includeEffects);
            AddFacilityRoot(roots, level.facilityInstance, role, includeEffects);
            yield return 0;
        }
    }

    static void AddFacilityRoot(Dictionary<Renderer, HashSet<string>> roots, GameObject root, string role,
                                bool includeEffects)
    {
        AddRoot(roots, root, role);
        if (!includeEffects || root == null)
            return;
        foreach (var building in root.GetComponentsInChildren<DestructibleBuilding>(true))
        {
            AddEffect(roots, building.DemolitionFXPrefab, role);
            AddEffect(roots, building.RepairFXPrefab, role);
            if (building.CollapsibleObjects == null)
                continue;
            foreach (var piece in building.CollapsibleObjects)
                if (piece != null)
                    AddEffect(roots, piece.SecondaryFXPrefab, role);
        }
    }

    static void AddEffect(Dictionary<Renderer, HashSet<string>> roots, VFXSequencer effect, string role)
    {
        if (effect != null)
            AddRoot(roots, effect.gameObject, role);
    }

    static void AddCities(Dictionary<Renderer, HashSet<string>> roots, PQS sphere, string label)
    {
        if (sphere == null)
            return;
        foreach (var city in sphere.GetComponentsInChildren<PQSCity>(true))
        {
            if (city.lod == null)
                continue;
            foreach (var lod in city.lod)
            {
                if (lod == null)
                    continue;
                AddRoots(roots, lod.renderers, label);
                AddRoots(roots, lod.objects, label);
            }
        }
        foreach (var city in sphere.GetComponentsInChildren<PQSCity2>(true))
        {
            if (city.objects == null)
                continue;
            foreach (var lod in city.objects)
                if (lod != null)
                    AddRoots(roots, lod.objects, label);
        }
    }

    static void AddRoots(Dictionary<Renderer, HashSet<string>> roots, GameObject[] objects, string label)
    {
        if (objects == null)
            return;
        foreach (var obj in objects)
            AddRoot(roots, obj, label);
    }

    static void AddRoot(Dictionary<Renderer, HashSet<string>> roots, GameObject obj, string label)
    {
        if (obj == null)
            return;
        foreach (var renderer in obj.GetComponentsInChildren<Renderer>(true))
        {
            HashSet<string> labels;
            if (!roots.TryGetValue(renderer, out labels))
            {
                labels = new HashSet<string>(StringComparer.Ordinal);
                roots.Add(renderer, labels);
            }
            labels.Add(label);
        }
    }
}

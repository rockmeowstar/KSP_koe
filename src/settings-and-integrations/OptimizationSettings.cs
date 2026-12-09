using System;

namespace Soe.Menu
{
    internal enum OptimizationPreset { Custom, Low, Medium, High, Ultra }

    internal sealed class ModuleOption
    {
        internal readonly string Name, Category, Label, Description;
        internal readonly OptimizationPreset Minimum;
        internal readonly string Requires;
        internal string Key { get { return "module." + Name; } }

        internal ModuleOption(string name, string category, string label, string description,
            OptimizationPreset minimum, string requires = null)
        {
            Name = name;
            Category = category;
            Label = label;
            Description = description;
            Minimum = minimum;
            Requires = requires;
        }
    }

    internal static class OptimizationSettings
    {
        internal static readonly OptimizationPreset[] Presets = {
            OptimizationPreset.Low, OptimizationPreset.Medium, OptimizationPreset.High,
            OptimizationPreset.Ultra, OptimizationPreset.Custom
        };

        internal static readonly ModuleOption[] Modules = {
            new ModuleOption("drag-cube", "physics", "Part drag", "Speeds up air resistance calculations for each part.", OptimizationPreset.Low),
            new ModuleOption("buoyancy-pose", "physics", "Water buoyancy", "Reuses the part position when KSP calculates how it floats.", OptimizationPreset.Medium),
            new ModuleOption("origin-velocity", "physics", "Part velocity updates", "Defers repeated velocity updates when KSP shifts the world around your vessel.", OptimizationPreset.High),
            new ModuleOption("drag-axis-area", "physics", "Directional drag area", "Speeds up checks for how much of a part faces the airflow.", OptimizationPreset.Medium),
            new ModuleOption("thermal-corners", "physics", "Heat shielding geometry", "Speeds up checks for which parts shield others from heat.", OptimizationPreset.High),
            new ModuleOption("thermal-basis", "physics", "Repeated heat shielding checks", "Reuses the direction of heat shielding checks.", OptimizationPreset.Ultra, "thermal-corners"),
            new ModuleOption("sync-gate", "physics", "Physics position updates", "Skips repeated requests to update physics positions.", OptimizationPreset.Ultra),
            new ModuleOption("lift-projection", "physics", "Lift direction", "Reduces repeated math when working out the direction of lift.", OptimizationPreset.High),
            new ModuleOption("priority-fuel", "parts", "Fuel routing", "Speeds up drawing fuel from tanks in priority order.", OptimizationPreset.Medium),
            new ModuleOption("resource-mass", "parts", "Fuel and resource mass", "Speeds up adding up the mass of resources on a vessel.", OptimizationPreset.Low),
            new ModuleOption("engine-groups", "parts", "Delta-v for matching engines", "Combines repeated calculations for engines with the same fuel setup.", OptimizationPreset.Medium),
            new ModuleOption("fuel-index", "parts", "Delta-v resource lookups", "Speeds up finding the resources needed for delta-v calculations.", OptimizationPreset.High),
            new ModuleOption("fuel-totals-array", "parts", "Fuel totals", "Speeds up counting resources available to engines.", OptimizationPreset.High),
            new ModuleOption("module-slot", "parts", "Part module updates", "Speeds up finding the modules attached to a part.", OptimizationPreset.High),
            new ModuleOption("engine-pose", "parts", "Engine positions", "Speeds up updating the positions and directions of engines.", OptimizationPreset.Ultra),
            new ModuleOption("vertex-bindings", "rendering", "Mesh setup", "Reuses information the graphics card needs to draw meshes.", OptimizationPreset.High),
            new ModuleOption("particle-effect", "rendering", "Particle movement", "Reduces work when active particle effects move with the world.", OptimizationPreset.High),
            new ModuleOption("prefab-fx-unused-velocity", "rendering", "Particle setup", "Skips an unused velocity calculation for visual effects.", OptimizationPreset.Ultra),
            new ModuleOption("partset-lifetime", "loading", "Unused part groups", "Releases part groups left over from a flight.", OptimizationPreset.Medium),
            new ModuleOption("commnet-lifetime", "loading", "CommNet cleanup", "Releases old communications network callbacks after scene changes.", OptimizationPreset.Medium),
            new ModuleOption("scene-lifetime", "loading", "Scene cleanup", "Releases callbacks belonging to a scene after you leave it.", OptimizationPreset.Low),
            new ModuleOption("config-compaction", "loading", "Configuration memory", "Uses less memory for lists of part and game settings.", OptimizationPreset.Medium),
            new ModuleOption("static-font-atlas", "loading", "Font texture memory", "Reduces memory used by supported font textures.", OptimizationPreset.High),
            new ModuleOption("pqs-pool", "terrain", "Unused terrain buffers", "Frees temporary terrain data when it is no longer needed.", OptimizationPreset.Medium),
            new ModuleOption("terrain-blend", "terrain", "Terrain texture blending", "Speeds up how KSP combines ground textures.", OptimizationPreset.High),
            new ModuleOption("maps-cached", "terrain", "Map data reuse", "Reuses map data that KSP has already read.", OptimizationPreset.Medium)
        };

        internal static OptimizationPreset MinimumFor(string key)
        {
            switch (key)
            {
                case "physics": case "parts": case "loading": case "save-load":
                    return OptimizationPreset.Low;
                case "rendering": case "terrain": case "portraits":
                case "community-loading": case "far-aerodynamics": case "waterfall-effects":
                    return OptimizationPreset.Medium;
                case "community-textures": case "far-geometry": case "far-integration":
                case "firefly-effects": case "parallax-memory": case "planetshine-lighting":
                    return OptimizationPreset.High;
                default:
                    return OptimizationPreset.Ultra;
            }
        }

        internal static string Description(OptimizationPreset preset)
        {
            switch (preset)
            {
                case OptimizationPreset.Low: return "Core flight, parts, and loading improvements.";
                case OptimizationPreset.Medium: return "Adds improvements for rendering, terrain, and supported mods.";
                case OptimizationPreset.High: return "Enables more optimizations across the game and installed mods.";
                case OptimizationPreset.Ultra: return "Enables all available optimizations in the preset.";
                default: return "Use Fine-tune to adjust individual optimizations.";
            }
        }

        internal static bool ParsePreset(string text, out OptimizationPreset preset)
        {
            foreach (OptimizationPreset candidate in Presets)
            {
                if (!string.Equals(text, candidate.ToString(), StringComparison.OrdinalIgnoreCase)) continue;
                preset = candidate;
                return true;
            }
            preset = OptimizationPreset.Custom;
            return false;
        }
    }
}

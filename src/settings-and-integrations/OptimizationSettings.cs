using System;
using System.Collections.Generic;
using System.Linq;

namespace Soe.Menu
{
    internal enum OptimizationPreset { Custom, Low, Medium, High, Ultra }
#if !KOE_RETOOLED
    public enum PotatoProfile { Off, V512R2048, V256R1024, V128R1024 }
#endif

    internal sealed class ModuleOption
    {
        internal readonly string Name, Category, Label;
        internal readonly OptimizationPreset Minimum;
        internal string Key { get { return "module." + Name; } }

        internal ModuleOption(string name, string category, string label, OptimizationPreset minimum)
        {
            Name = name;
            Category = category;
            Label = label;
            Minimum = minimum;
        }
    }

    internal sealed class OptimizationSettings
    {
        internal const string PresetKey = "preset";
        internal const string PhysicsAccelerationKey = "physics-acceleration";
        internal const string FarAccelerationKey = "far-acceleration";
#if !KOE_RETOOLED
        internal const string LinuxPng = "linux-png-cache";
        internal const string LinuxZink = "linux-zink";
        private const string PotatoKey = "potato-mode";
        internal PotatoProfile Potato { get; set; }
#endif
        private const string CustomPrefix = "custom.";
        internal static readonly OptimizationPreset[] Presets = {
            OptimizationPreset.Low, OptimizationPreset.Medium, OptimizationPreset.High,
            OptimizationPreset.Ultra, OptimizationPreset.Custom
        };

        // Only independent CPU optimizations belong here. Memory and bugfix settings
        // remain outside the preset table and keep their existing values.
        internal static readonly ModuleOption[] Modules = {
            new ModuleOption("resource-mass", "parts", "Faster resource mass totals", OptimizationPreset.Low),
            new ModuleOption("buoyancy-pose", "physics", "Reuse part position for buoyancy", OptimizationPreset.Medium),
            new ModuleOption("priority-fuel", "parts", "Faster priority fuel routing", OptimizationPreset.Medium),
            new ModuleOption("origin-velocity", "physics", "Faster velocity updates", OptimizationPreset.High),
            new ModuleOption("prefab-fx-unused-velocity", "rendering", "Skip unused particle setup work", OptimizationPreset.Ultra)
        };

        internal readonly Dictionary<string, bool> Values;
        private readonly Dictionary<string, bool> custom = new Dictionary<string, bool>(StringComparer.Ordinal);
        internal OptimizationPreset Preset { get; private set; }

        internal static bool IsTunable(string name)
        {
            return Array.Exists(Modules, module => module.Name == name);
        }

        internal OptimizationSettings(Dictionary<string, bool> defaults, IEnumerable<string> lines)
        {
            Values = defaults;
#if !KOE_RETOOLED
            if (UnityEngine.Application.platform == UnityEngine.RuntimePlatform.LinuxPlayer)
            {
                Values[LinuxPng] = false;
                Values[LinuxZink] = false;
            }
#endif
            Preset = OptimizationPreset.Custom;
            bool hasFarAcceleration = false;
            foreach (var module in Modules) Values.Add(module.Key, true);
            foreach (string line in lines)
            {
                string value;
                string key = ReadKey(line, out value);
                bool enabled;
                if (key == PresetKey)
                {
                    OptimizationPreset preset;
                    if (Enum.TryParse(value, true, out preset) && Array.IndexOf(Presets, preset) >= 0)
                        Preset = preset;
                }
#if !KOE_RETOOLED
                else if (key == PotatoKey)
                {
                    if (value == nameof(PotatoProfile.V512R2048))
                        Potato = PotatoProfile.V512R2048;
                    else if (value == nameof(PotatoProfile.V256R1024))
                        Potato = PotatoProfile.V256R1024;
                    else if (value == nameof(PotatoProfile.V128R1024))
                        Potato = PotatoProfile.V128R1024;
                    else
                        Potato = PotatoProfile.Off;
                }
#endif
                else if (bool.TryParse(value, out enabled))
                {
                    if (Values.ContainsKey(key))
                    {
                        Values[key] = enabled;
                        if (key == FarAccelerationKey) hasFarAcceleration = true;
                    }
                    else if (key.StartsWith(CustomPrefix, StringComparison.Ordinal))
                        custom[key.Substring(CustomPrefix.Length)] = enabled;
                }
            }
            // Earlier 0.18.1 builds used a single switch for both groups.
            bool previousAcceleration;
            if (!hasFarAcceleration && Values.ContainsKey(FarAccelerationKey) &&
                Values.TryGetValue(PhysicsAccelerationKey, out previousAcceleration))
                Values[FarAccelerationKey] = previousAcceleration;
            foreach (var module in Modules)
                if (Preset == OptimizationPreset.Custom || !custom.ContainsKey(module.Key))
                    custom[module.Key] = Values[module.Key];
        }

        internal void SelectPreset(OptimizationPreset preset, ISet<string> installedModules)
        {
            foreach (var module in Modules)
            {
                if (!installedModules.Contains(module.Name)) continue;
                Values[module.Key] = preset == OptimizationPreset.Custom
                    ? custom[module.Key] : preset >= module.Minimum;
            }
            Preset = preset;
        }

        internal void SetCustom(ModuleOption module, bool enabled)
        {
            Values[module.Key] = enabled;
            custom[module.Key] = enabled;
        }

        internal IEnumerable<string> SaveLines(IEnumerable<string> existing)
        {
            var entries = new Dictionary<string, string>(StringComparer.Ordinal) { { PresetKey, Preset.ToString() } };
#if !KOE_RETOOLED
            entries.Add(PotatoKey, Potato.ToString());
#endif
            foreach (var setting in Values) entries.Add(setting.Key, setting.Value ? "true" : "false");
            foreach (var module in Modules) entries.Add(CustomPrefix + module.Key, custom[module.Key] ? "true" : "false");
            foreach (string line in existing)
            {
                string value;
                if (!entries.ContainsKey(ReadKey(line, out value))) yield return line;
            }
            foreach (var item in entries.OrderBy(entry => entry.Key, StringComparer.Ordinal))
                yield return item.Key + " = " + item.Value;
        }

        private static string ReadKey(string line, out string value)
        {
            int separator = line.IndexOf('=');
            value = separator > 0 ? line.Substring(separator + 1).Trim() : "";
            return separator > 0 ? line.Substring(0, separator).Trim() : "";
        }
    }
}

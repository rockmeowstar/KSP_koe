using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Xml.Serialization;
using HarmonyLib;
using Soe.Menu;
using UnityEngine;

namespace KerbalOverEngineering
{
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    internal sealed class KerbalEngineerSettingsLifetime : MonoBehaviour
    {
        private static readonly ConstructorInfo SerializerConstructor = typeof(XmlSerializer)
            .GetConstructor(new[] { typeof(Type), typeof(Type[]) });
        private static readonly List<SerializerEntry> Serializers = new List<SerializerEntry>();
        private static int cacheHits;

        private sealed class SerializerEntry
        {
            internal readonly Type Root;
            internal readonly Type[] ExtraTypes;
            internal readonly XmlSerializer Serializer;

            internal SerializerEntry(Type root, Type[] extraTypes)
            {
                Root = root;
                ExtraTypes = extraTypes == null ? null : (Type[])extraTypes.Clone();
                Serializer = new XmlSerializer(Root, ExtraTypes);
            }

            internal bool Matches(Type root, Type[] extraTypes)
            {
                return Root == root && (ExtraTypes == null
                    ? extraTypes == null
                    : extraTypes != null && ExtraTypes.SequenceEqual(extraTypes));
            }
        }

        private void Awake()
        {
            var assembly = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(item => item.GetName().Name == "KerbalEngineer");
            if (assembly == null || !StartupOptions.Enabled("loading"))
            {
                Destroy(this);
                return;
            }
            var handler = assembly.GetType("KerbalEngineer.Settings.SettingHandler", false);
            if (handler == null || SerializerConstructor == null)
            {
                Destroy(this);
                return;
            }
            const BindingFlags visibility = BindingFlags.Public | BindingFlags.NonPublic;
            var read = handler.GetMethod("Deserialise", visibility | BindingFlags.Static,
                null, new[] { typeof(string), typeof(Type[]) }, null);
            var write = handler.GetMethod("Serialise", visibility | BindingFlags.Instance,
                null, new[] { typeof(string) }, null);
            if (read == null || read.ReturnType != handler || write == null || write.ReturnType != typeof(void))
            {
                Debug.LogWarning("[KOE KerbalEngineer XML] Settings serialization contract unavailable.");
                Destroy(this);
                return;
            }
            var harmony = new Harmony("koe.kerbalengineer.settings-serializers");
            var transpiler = new HarmonyMethod(typeof(KerbalEngineerSettingsLifetime), "ReuseSerializerConstructor");
            try
            {
                harmony.Patch(read, transpiler: transpiler);
                harmony.Patch(write, transpiler: transpiler);
                Debug.Log("[KOE KerbalEngineer XML] Settings serializer reuse installed.");
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(harmony.Id);
                Debug.LogWarning("[KOE KerbalEngineer XML] Settings serializer reuse unavailable: " + error);
            }
            Destroy(this);
        }

        private static IEnumerable<CodeInstruction> ReuseSerializerConstructor(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var factory = code.Single(instruction => instruction.opcode == OpCodes.Newobj &&
                SerializerConstructor.Equals(instruction.operand));
            factory.opcode = OpCodes.Call;
            factory.operand = AccessTools.Method(typeof(KerbalEngineerSettingsLifetime), "GetSerializer");
            return code;
        }

        internal static XmlSerializer GetSerializer(Type root, Type[] extraTypes)
        {
            lock (Serializers)
            {
                foreach (var entry in Serializers)
                {
                    if (!entry.Matches(root, extraTypes)) continue;
                    ++cacheHits;
                    return entry.Serializer;
                }
                var created = new SerializerEntry(root, extraTypes);
                Serializers.Add(created);
                return created.Serializer;
            }
        }
    }
}

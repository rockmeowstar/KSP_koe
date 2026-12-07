using System;
using System.Collections;
using System.IO;
using System.Security.Cryptography;
using HarmonyLib;
using UnityEngine;

namespace Soe.Menu
{
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class CloudTextureLookup : MonoBehaviour
    {
        private const string PatchId = "StockOverEngineering.Eve.TextureLookup";
        private static readonly char[] InvalidPathCharacters = Path.GetInvalidPathChars();
        private static IDictionary loaded;
        private static string gameData;
        private static bool prioritizeResident;
        internal static string UnavailableReason { get; private set; }

        private void Awake()
        {
            Harmony harmony = null;
            try
            {
                var loader = CloudDdsUpload.FindLoader();
                var type = loader == null ? null : loader.DeclaringType.Assembly.GetType("Utils.TextureOnDemandLoader", false);
                if (type == null)
                {
                    UnavailableReason = "Requires the EVE texture lookup.";
                    return;
                }
                if (!StartupOptions.Enabled(StartupOptions.EveTextureLookup)) return;
                var method = AccessTools.DeclaredMethod(type, "ExistsTexture", new[] { typeof(string) });
                var dictionary = AccessTools.Field(type, "textureOnDemandDictionary");
                if (method == null || method.ReturnType != typeof(bool) || dictionary == null || !dictionary.IsStatic ||
                    !typeof(IDictionary).IsAssignableFrom(dictionary.FieldType) || Harmony.GetPatchInfo(method) != null)
                    throw new NotSupportedException("EVE texture lookup has changed.");
                string hash;
                using (var sha = SHA256.Create())
                using (var stream = File.OpenRead(type.Assembly.Location))
                    hash = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
                if (hash != "0f0cc775b4c3ef02416435bdafd0fe2812b1ba5af7c4c744c576b181bba18485")
                    throw new NotSupportedException("This EVE texture lookup is unreviewed.");
                loaded = (IDictionary)dictionary.GetValue(null);
                gameData = Path.Combine(KSPUtil.ApplicationRootPath, "GameData");
                var stockLookup = AccessTools.DeclaredMethod(typeof(GameDatabase), "ExistsTexture", new[] { typeof(string) });
                prioritizeResident = stockLookup != null && Harmony.GetPatchInfo(stockLookup) == null;
                harmony = new Harmony(PatchId);
                harmony.Patch(method, prefix: new HarmonyMethod(typeof(CloudTextureLookup), "Check"));
                Debug.Log("[SOE EVE Lookup] Defers file paths; stock resident fast path=" + prioritizeResident);
            }
            catch (Exception error)
            {
                if (harmony != null) harmony.UnpatchAll(PatchId);
                UnavailableReason = error.Message;
                Debug.LogWarning("[SOE EVE Lookup] " + error.Message);
            }
            finally
            {
                StartupOptions.Disarm(this);
            }
        }

        private static bool Check(string textureName, ref bool __result)
        {
            if (textureName == null || textureName.IndexOfAny(InvalidPathCharacters) >= 0) return true;
            var database = GameDatabase.Instance;
            if (ReferenceEquals(database, null)) return true;
            if (prioritizeResident && loaded.Contains(textureName))
            {
                __result = true;
                return false;
            }
            __result = database.ExistsTexture(textureName) || (!prioritizeResident && loaded.Contains(textureName)) ||
                File.Exists(Path.Combine(gameData, textureName + ".png")) ||
                File.Exists(Path.Combine(gameData, textureName + ".truecolor")) ||
                File.Exists(Path.Combine(gameData, textureName + ".dds"));
            if (!__result) Debug.LogError("[EVE OnDemand] " + textureName + " not found.");
            return false;
        }
    }
}

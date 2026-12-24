using System;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using HarmonyLib;
using KSPTextureLoader;
using Parallax.Scaled_System;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

// The pack consists of the six reviewed stock mip chains in CubemapFace order.
internal static class StockGalaxyCubemap
{
    const int Width = 4096;
    const int MipCount = 13;
    const int CubeBytes = 134217888;
#if KOE_RETOOLED && !KOE_RETOOLED_SKYBOX_BC7
    const TextureFormat FaceFormat = TextureFormat.BC6H;
#else
    const TextureFormat FaceFormat = TextureFormat.BC7;
#endif
    static readonly string ExperimentalPack = Environment.GetEnvironmentVariable("SOE_PARALLAX_STOCK_CUBEMAP");
    internal static string PreparedPack;
#if KOE_RETOOLED_STABLE_SKYBOX
    internal static string PreparedHdrPack;
#endif
    internal static bool HasPreparedPack
    {
        get
        {
#if KOE_RETOOLED_STABLE_SKYBOX
            return PreparedPack != null || PreparedHdrPack != null;
#else
            return PreparedPack != null;
#endif
        }
    }
    static WeakReference ownedCube;
    static string ownedPack;
    static readonly MethodInfo Persistent = AccessTools.DeclaredMethod(typeof(UnityEngine.Object), "IsPersistent");
    static readonly string[] FaceObjects = { "XP", "XN", "YP", "YN", "ZP", "ZN" };
    static readonly string[] FaceTextures =
    {
        "GalaxyTex_PositiveX", "GalaxyTex_NegativeX", "GalaxyTex_NegativeY",
        "GalaxyTex_PositiveY", "GalaxyTex_PositiveZ", "GalaxyTex_NegativeZ"
    };

    internal static bool TryUse(GameObject skybox)
    {
        string pack = ExperimentalPack ?? PreparedPack;
        bool mainMenu = HighLogic.LoadedScene == GameScenes.MAINMENU;
#if KOE_RETOOLED_STABLE_SKYBOX
        if ((!HasPreparedPack && ExperimentalPack == null) || skybox == null || Persistent == null ||
            !(mainMenu || HighLogic.LoadedSceneIsFlight || HighLogic.LoadedScene == GameScenes.TRACKSTATION))
            return false;
#else
        if (String.IsNullOrEmpty(pack) || skybox == null || Persistent == null ||
            !(mainMenu || HighLogic.LoadedSceneIsFlight || HighLogic.LoadedScene == GameScenes.TRACKSTATION))
            return false;
        if (!mainMenu && SkyboxControl.alreadyGenerated)
            return true;
#endif

        Cubemap cube = null;
        try
        {
            TextureFormat faceFormat;
            var format = IdentifyStockFaces(skybox, out faceFormat);
            if (format == GraphicsFormat.None)
                return false;
            if (Application.platform != RuntimePlatform.WindowsPlayer &&
                (!SystemInfo.SupportsTextureFormat(faceFormat) ||
                 !SystemInfo.IsFormatSupported(format, FormatUsage.Sample)))
                return false;
#if KOE_RETOOLED_STABLE_SKYBOX
            pack = ExperimentalPack ?? (faceFormat == TextureFormat.BC6H ? PreparedHdrPack : PreparedPack);
            if (String.IsNullOrEmpty(pack)) return false;
#endif
            var current = SkyboxControl.cubeMap;
            if (current != null && ownedCube != null && ReferenceEquals(ownedCube.Target, current) &&
                String.Equals(ownedPack, pack, StringComparison.OrdinalIgnoreCase) && current.graphicsFormat == format)
            {
                if (mainMenu) Resources.UnloadUnusedAssets();
                else SkyboxControl.alreadyGenerated = true;
                Debug.Log("[SOE Parallax] Stock skybox reused in " + HighLogic.LoadedScene +
                    "; texture=" + current.GetInstanceID());
                return true;
            }
            if (!File.Exists(pack) || new FileInfo(pack).Length != CubeBytes)
            {
                Debug.LogWarning("[SOE Parallax] Stock cubemap payload missing or incomplete");
                return false;
            }
            if (mainMenu) Resources.UnloadUnusedAssets();
            var config = new CubemapConfig
            {
                Size = Width,
                MipCount = MipCount,
                Format = (ExtendedTextureFormat)faceFormat,
                Linear = !GraphicsFormatUtility.IsSRGBFormat(format),
                Readable = false
            };
            cube = TextureLoader.LoadOwnedCubemap(config, pack, 0, CubeBytes).GetTexture();
            if (cube == null || cube.width != Width || cube.mipmapCount != MipCount ||
                cube.graphicsFormat != format || cube.isReadable)
                throw new InvalidDataException("Stock skybox cube format changed during GPU upload");
            UnityEngine.Object.DontDestroyOnLoad(cube);
            SkyboxControl.cubeMap = cube;
#if KOE_RETOOLED_STABLE_SKYBOX
            if (current != null && ownedCube != null && ReferenceEquals(ownedCube.Target, current))
                UnityEngine.Object.Destroy(current);
#endif
            ownedCube = new WeakReference(cube);
            ownedPack = pack;
            if (!mainMenu) SkyboxControl.alreadyGenerated = true;
            Debug.Log("[SOE Parallax] Stock skybox uploaded in " + HighLogic.LoadedScene + " with texture limit " +
                QualitySettings.masterTextureLimit + "; texture=" + cube.GetInstanceID());
            return true;
        }
        catch (Exception exception)
        {
            UnityEngine.Object.Destroy(cube);
            Debug.LogWarning("[SOE Parallax] Stock cubemap uses original route: " + exception.GetBaseException().Message);
            return false;
        }
    }

    internal static string PrepareStockPack(string data, string directory, string manifest, bool hdr = false)
    {
        const int FaceBytes = CubeBytes / 6;
        string temporary = null;
        try
        {
            string[] lines = File.ReadAllLines(manifest);
            if (lines.Length != FaceObjects.Length + 1)
                throw new InvalidDataException("Unexpected stock galaxy index length");
#if KOE_RETOOLED
            string cache = SoeParallaxRelease.CacheDirectory(directory);
#else
            string cache = Path.Combine(directory, "Cache");
#endif
            Directory.CreateDirectory(cache);
            TextureFormat faceFormat = FaceFormat;
            string sourceName = "sharedassets2.assets.resS";
#if KOE_RETOOLED_STABLE_SKYBOX
            faceFormat = hdr ? TextureFormat.BC6H : TextureFormat.BC7;
            if (hdr) sourceName = "resources.assets.resS";
#endif
            var path = Path.Combine(cache, "stock-galaxy-4096." + faceFormat.ToString().ToLowerInvariant());
            using (var sha = SHA256.Create())
                if (File.Exists(path) && new FileInfo(path).Length == CubeBytes)
                    using (var existing = File.OpenRead(path))
                        if (Matches(sha.ComputeHash(existing), lines[0]))
                            return path;

            temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            var buffer = new byte[1024 * 1024];
            using (var source = File.OpenRead(Path.Combine(data, sourceName)))
            using (var target = File.Open(temporary, FileMode.CreateNew))
            {
                for (int face = 0; face < FaceObjects.Length; face++)
                {
                    var row = lines[face + 1].Split('\t');
                    long offset;
                    if (row.Length != 2 || !long.TryParse(row[0], out offset) ||
                        offset < 0 || offset > source.Length - FaceBytes)
                        throw new InvalidDataException("Invalid stock galaxy face range");
                    source.Position = offset;
                    using (var sha = SHA256.Create())
                    {
                        int remaining = FaceBytes;
                        while (remaining > 0)
                        {
                            int read = source.Read(buffer, 0, Math.Min(buffer.Length, remaining));
                            if (read == 0)
                                throw new EndOfStreamException(source.Name);
                            sha.TransformBlock(buffer, 0, read, buffer, 0);
                            target.Write(buffer, 0, read);
                            remaining -= read;
                        }
                        sha.TransformFinalBlock(buffer, 0, 0);
                        if (!Matches(sha.Hash, row[1]))
                            throw new InvalidDataException("Stock galaxy face data differs");
                    }
                }
            }
            using (var sha = SHA256.Create())
            using (var prepared = File.OpenRead(temporary))
                if (!Matches(sha.ComputeHash(prepared), lines[0]))
                    throw new InvalidDataException("Stock galaxy face ordering differs");
            if (File.Exists(path)) File.Replace(temporary, path, null);
            else File.Move(temporary, path);
            return path;
        }
        catch (Exception error)
        {
            if (!(error is IOException || error is UnauthorizedAccessException || error is InvalidDataException))
                throw;
            Debug.LogWarning("[SOE Parallax] Stock skybox cache unavailable: " + error.Message);
            return null;
        }
        finally
        {
            if (temporary != null && File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    static bool Matches(byte[] hash, string expected)
    {
        return String.Equals(BitConverter.ToString(hash).Replace("-", ""), expected,
                             StringComparison.OrdinalIgnoreCase);
    }

    static GraphicsFormat IdentifyStockFaces(GameObject skybox, out TextureFormat faceFormat)
    {
        const int AllFaces = 0x3f;
        int seen = 0;
        var format = GraphicsFormat.None;
        faceFormat = FaceFormat;
        foreach (var renderer in skybox.GetComponentsInChildren<Renderer>(true))
        {
            int face = Array.IndexOf(FaceObjects, renderer.name);
            if (face < 0)
                continue;
            var material = renderer.sharedMaterial;
            var texture = material == null ? null : material.mainTexture as Texture2D;
            int bit = 1 << face;
            bool persistent = texture != null && (bool)Persistent.Invoke(null, new object[] { texture });
#if KOE_RETOOLED_STABLE_SKYBOX
            if (seen == 0 && texture != null) faceFormat = texture.format;
            bool expectedFace = texture != null &&
                ((faceFormat == TextureFormat.BC7 && texture.name == FaceTextures[face]) ||
                 (faceFormat == TextureFormat.BC6H && texture.name == FaceTextures[face].Replace("GalaxyTex_", "GalaxyTexHdr_")));
#else
            bool expectedFace = texture != null && texture.name == FaceTextures[face];
#endif
            if ((seen & bit) != 0 || !persistent || !expectedFace ||
                texture.width != Width || texture.height != Width || texture.mipmapCount != MipCount ||
                texture.format != faceFormat || (seen != 0 && texture.graphicsFormat != format))
            {
                Debug.Log("[SOE Parallax] Stock cubemap face " + renderer.name + " unresolved: " +
                          (texture == null ? "missing" : texture.name + " " + texture.width + "x" + texture.height +
                           " mips=" + texture.mipmapCount + " format=" + texture.graphicsFormat + " stock=" + persistent));
                return GraphicsFormat.None;
            }
            format = texture.graphicsFormat;
            seen |= bit;
        }
        return seen == AllFaces ? format : GraphicsFormat.None;
    }
}

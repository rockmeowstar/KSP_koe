// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace Koe.Rendering
{
    // A lease covers one mip chain. The caller still owns the source until all
    // consumers are known and have been rebound. Never infer ownership by name.
    internal sealed class RingAtlasLease : IDisposable
    {
        private readonly List<Material> bound = new List<Material>();
        private readonly Vector4[] levels = new Vector4[16];
        private readonly Vector4 info, sampling;
        private readonly Texture2D tiles, pages;
        private readonly WeakReference original;
        private bool released;
        internal long SourceBytes { get; private set; }
        internal long AtlasBytes { get; private set; }

        internal RingAtlasLease(Texture2D source, RingTileAtlas atlas)
        {
            if (source == null || atlas == null || atlas.Levels.Count == 0 ||
                source.wrapModeU != (atlas.RepeatX ? TextureWrapMode.Repeat : TextureWrapMode.Clamp) ||
                source.wrapModeV != (atlas.RepeatY ? TextureWrapMode.Repeat : TextureWrapMode.Clamp) ||
                atlas.Levels.Count != source.mipmapCount || atlas.Levels.Count > levels.Length ||
                source.format != TextureFormat.RGBA32 || source.anisoLevel > 1 ||
                source.filterMode == FilterMode.Point || !BitConverter.IsLittleEndian ||
                !SystemInfo.IsFormatSupported(GraphicsFormat.R8G8_UNorm, FormatUsage.Sample))
                throw new NotSupportedException("Unsupported ring layout: " + (source == null ? "missing" :
                    source.width + "x" + source.height + " mips=" + source.mipmapCount + " format=" + source.format +
                    " filter=" + source.filterMode + " aniso=" + source.anisoLevel + " R16=" +
                    SystemInfo.IsFormatSupported(GraphicsFormat.R8G8_UNorm, FormatUsage.Sample)));
            for (int i = 0; i < atlas.Levels.Count; i++)
            {
                var mip = atlas.Levels[i];
                if (mip.Width != Math.Max(1, source.width >> i) || mip.Height != Math.Max(1, source.height >> i))
                    throw new ArgumentException("Ring input dimensions changed");
                SourceBytes += (long)mip.Width * mip.Height * 4;
                levels[i] = new Vector4(mip.Width, mip.Height, mip.FirstPage, 0);
            }
            original = new WeakReference(source);
            const int pageWidth = 512;
            int limit = Math.Min(1024, SystemInfo.maxTextureSize);
            int width, height, rows;
            var colors = atlas.PackTiles(limit, limit, out width, out height);
            var table = atlas.PackPages(pageWidth, limit, out rows);
            AtlasBytes = colors.LongLength + table.LongLength * 2;
            if (AtlasBytes >= SourceBytes) throw new InvalidOperationException("The original texture is smaller");
            info = new Vector4(width, height, pageWidth, atlas.Levels.Count);
            sampling = new Vector4(source.wrapModeU == TextureWrapMode.Repeat ? 1 : 0,
                source.wrapModeV == TextureWrapMode.Repeat ? 1 : 0,
                source.mipMapBias, source.filterMode == FilterMode.Trilinear ? 1 : 0);
            try
            {
                tiles = new Texture2D(width, height, TextureFormat.RGBA32, false,
                    !GraphicsFormatUtility.IsSRGBFormat(source.graphicsFormat));
                if (tiles.graphicsFormat != source.graphicsFormat)
                    throw new NotSupportedException("Unexpected tile color space");
                tiles.name = source.name + " tiles";
                tiles.filterMode = FilterMode.Bilinear;
                tiles.wrapMode = TextureWrapMode.Clamp;
                tiles.anisoLevel = 0;
                tiles.LoadRawTextureData(colors);
                tiles.Apply(false, true);
                pages = new Texture2D(pageWidth, rows, GraphicsFormat.R8G8_UNorm, TextureCreationFlags.None);
                if (pages.graphicsFormat != GraphicsFormat.R8G8_UNorm)
                    throw new NotSupportedException("Linear page format was substituted");
                pages.name = source.name + " pages";
                pages.filterMode = FilterMode.Point;
                pages.wrapMode = TextureWrapMode.Clamp;
                pages.anisoLevel = 0;
                var pageData = new byte[table.Length * 2];
                Buffer.BlockCopy(table, 0, pageData, 0, pageData.Length);
                pages.LoadRawTextureData(pageData);
                pages.Apply(false, true);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        internal void Attach(Material material)
        {
            if (released || material == null || material.shader == null || !material.shader.isSupported ||
                !material.HasProperty("_KoeTileAtlas") || !material.HasProperty("_KoeTilePages"))
                throw new InvalidOperationException("Missing verified ring material");
            if (!bound.Contains(material)) bound.Add(material);
            material.SetTexture("_KoeTileAtlas", tiles);
            material.SetTexture("_KoeTilePages", pages);
            material.SetVector("_KoeAtlasInfo", info);
            material.SetVectorArray("_KoeMipTable", levels);
            material.SetVector("_KoeWrapFilter", sampling);
        }

        // Commit only once the caller has verified all non-material owners.
        // This only clears the audited sampler slot. Ownership of the source
        // (including the decision to retire it) always stays with the caller.
        internal bool DetachSource(Texture2D source, int property, Shader reviewed)
        {
            if (released || source == null || !ReferenceEquals(original.Target, source) || reviewed == null || bound.Count == 0) return false;
            var owners = new List<Material>();
            var slots = new List<int>();
            foreach (var owner in Resources.FindObjectsOfTypeAll<Material>())
            {
                if (owner == null || owner.shader == null) continue;
                slots.Clear();
                owner.GetTexturePropertyNameIDs(slots);
                foreach (int slot in slots)
                {
                    if (owner.GetTexture(slot) != source) continue;
                    if (slot != property || owner.shader != reviewed || !bound.Contains(owner) ||
                        owner.GetTexture("_KoeTileAtlas") != tiles || owner.GetTexture("_KoeTilePages") != pages)
                        return false;
                    owners.Add(owner);
                }
            }
            if (owners.Count == 0) return false;
            try
            {
                foreach (var owner in owners) owner.SetTexture(property, null);
                foreach (var owner in owners)
                    if (owner.GetTexture(property) == source)
                        throw new InvalidOperationException("Ring source still attached");
                return true;
            }
            catch
            {
                foreach (var owner in owners) if (owner != null) owner.SetTexture(property, source);
                throw;
            }
        }

        public void Dispose()
        {
            if (released) return;
            released = true;
            foreach (var material in bound)
            {
                if (material == null) continue;
                if (material.GetTexture("_KoeTileAtlas") == tiles) material.SetTexture("_KoeTileAtlas", null);
                if (material.GetTexture("_KoeTilePages") == pages) material.SetTexture("_KoeTilePages", null);
            }
            bound.Clear();
            if (tiles != null) UnityEngine.Object.Destroy(tiles);
            if (pages != null) UnityEngine.Object.Destroy(pages);
        }
    }
}

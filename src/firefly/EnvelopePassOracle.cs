#if KOE_FIREFLY_ORACLE
using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using UnityEngine;
using UnityEngine.Rendering;

namespace FireflyIdleFix
{
    public sealed class EnvelopePassOracle : MonoBehaviour
    {
        private const CameraEvent Stage = CameraEvent.AfterForwardAlpha;

        internal static void Run(string bufferName, Material original, Action<CommandBuffer, Material, int> record,
            Func<float, bool, int> passCount)
        {
            var camera = Camera.allCameras.FirstOrDefault(item =>
                item.GetCommandBuffers(Stage).Any(buffer => buffer.name == bufferName));
            if (camera == null) throw new InvalidOperationException("Missing Firefly command buffer camera");
            var owner = new GameObject("KOE Firefly render audit");
            owner.AddComponent<EnvelopePassOracle>().StartCoroutine(Compare(camera, original, record, passCount, owner));
        }

        private static IEnumerator Compare(Camera camera, Material original, Action<CommandBuffer, Material, int> record,
            Func<float, bool, int> passCount, GameObject owner)
        {
            const int width = 512, height = 288;
            var baseline = new RenderTexture(width, height, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            var candidate = new RenderTexture(width, height, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            var clear = new RenderTexture(width, height, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            var read = new Texture2D(width, height, TextureFormat.RGBAHalf, false, true);
            var material = new Material(original);
            string report = Environment.GetEnvironmentVariable("KOE_COMPATIBILITY_REPORT");
            try
            {
                baseline.Create();
                candidate.Create();
                clear.Create();
                using (var log = new StreamWriter(Path.Combine(report, "firefly-pass-oracle.tsv")))
                using (var hasher = SHA256.Create())
                {
                    log.WriteLine("strength\tbowshock_disabled\tpasses\tbaseline\tcandidate\tchanged_clear");
                    bool exercised = false;
                    material.SetFloat("_FxState", 1f);
                    foreach (bool disable in new[] { false, true })
                    foreach (float strength in new[] { -1f, 0f, 1f, 49.99f, 50f, 999.99f, 1000f, 2500f })
                    {
                        material.SetFloat("_EntryStrength", strength);
                        material.SetInt("_DisableBowshock", disable ? 1 : 0);
                        int passes = passCount(strength, disable);
                        using (var buffer = new CommandBuffer { name = "KOE parity draws" })
                        {
                            Record(buffer, clear, material, record, -1);
                            Record(buffer, baseline, material, record, 3);
                            Record(buffer, candidate, material, record, passes);
                            buffer.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
                            buffer.SetViewport(camera.pixelRect);
                            camera.AddCommandBuffer(Stage, buffer);
                            try { yield return new WaitForEndOfFrame(); }
                            finally { if (camera != null) camera.RemoveCommandBuffer(Stage, buffer); }
                        }
                        byte[] reference = Pixels(baseline, read, hasher);
                        byte[] variant = Pixels(candidate, read, hasher);
                        bool changed = !reference.SequenceEqual(Pixels(clear, read, hasher));
                        exercised |= changed && passes < 3;
                        log.WriteLine("{0:R}\t{1}\t{2}\t{3}\t{4}\t{5}", strength, disable, passes,
                            BitConverter.ToString(reference).Replace("-", ""), BitConverter.ToString(variant).Replace("-", ""),
                            changed);
                        if (!reference.SequenceEqual(variant))
                            throw new InvalidDataException("Firefly pass changes the color target at strength " + strength);
                    }
                    if (!exercised) throw new InvalidDataException("No eligible draw changed the target");
                }
            }
            finally
            {
                baseline.Release();
                candidate.Release();
                clear.Release();
                Destroy(baseline);
                Destroy(candidate);
                Destroy(clear);
                Destroy(read);
                Destroy(material);
                Destroy(owner);
            }
        }

        private static void Record(CommandBuffer buffer, RenderTexture target, Material material,
            Action<CommandBuffer, Material, int> record, int passes)
        {
            buffer.SetRenderTarget(target);
            buffer.SetViewport(new Rect(0, 0, target.width, target.height));
            buffer.ClearRenderTarget(true, true, new Color(.1f, .2f, .3f, 1f));
            if (passes >= 0) record(buffer, material, passes);
        }

        private static byte[] Pixels(RenderTexture target, Texture2D read, HashAlgorithm hash)
        {
            var restore = RenderTexture.active;
            try
            {
                RenderTexture.active = target;
                read.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0, false);
                return hash.ComputeHash(read.GetRawTextureData());
            }
            finally { RenderTexture.active = restore; }
        }
    }
}
#endif

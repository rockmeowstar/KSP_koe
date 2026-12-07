using System;
using UnityEngine;

[KSPAddon(KSPAddon.Startup.Instantly, true)]
public sealed class StockAssetCpuLifetime : MonoBehaviour
{
    private bool prepareTextures;

    private void Awake()
    {
        if (Environment.GetEnvironmentVariable("SOE_STOCK_ASSET_CPU_LIFETIME") == "0")
        {
            Destroy(this);
            return;
        }

        bool wasRetained = QualitySettings.asyncUploadPersistentBuffer;
        QualitySettings.asyncUploadPersistentBuffer = false;
        Debug.Log("[SOE AssetLifetime] upload_buffer_persistent=" + QualitySettings.asyncUploadPersistentBuffer +
            " previous=" + wasRetained + " configured_mib=" + QualitySettings.asyncUploadBufferSize);
        prepareTextures = true;
        DontDestroyOnLoad(gameObject);
        GameEvents.onGameSceneLoadRequested.Add(AfterAssetLoad);
    }

    private void AfterAssetLoad(GameScenes scene)
    {
        if (!prepareTextures || scene != GameScenes.MAINMENU && scene != GameScenes.FLIGHT) return;
        prepareTextures = false;
        try
        {
            var result = PartTextureMemory.Install();
            Debug.Log("[SOE AssetLifetime] part_texture_memory=" + result);
            if (result == "Installed") PartTextureMemory.SetEnabled(true);
        }
        catch (Exception error) { Debug.LogWarning("[SOE AssetLifetime] " + error); }
    }

    private void OnDestroy()
    {
        GameEvents.onGameSceneLoadRequested.Remove(AfterAssetLoad);
    }
}

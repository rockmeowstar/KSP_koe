using System;
#if KOE_RETOOLED_D3D11_CACHE
using System.Collections;
#endif
using UnityEngine;

[KSPAddon(KSPAddon.Startup.Instantly, true)]
public sealed class StockAssetCpuLifetime : MonoBehaviour
{
#if !KOE_RETOOLED
    private bool prepareTextures;
#endif

    private void Awake()
    {
        if (Environment.GetEnvironmentVariable("SOE_STOCK_ASSET_CPU_LIFETIME") == "0")
        {
            Destroy(this);
            return;
        }

#if KOE_RETOOLED
        if (!Koe.Retooled.RetooledRuntime.IsSupported(Versioning.version_major, Versioning.version_minor,
                Application.unityVersion, AppDomain.CurrentDomain.GetAssemblies()) ||
            !Koe.Retooled.RetooledOptions.Enabled("loading"))
        {
            Destroy(this);
            return;
        }
#endif
#if KOE_RETOOLED_D3D11_CACHE
        DontDestroyOnLoad(gameObject);
        StartCoroutine(AfterCacheStartup());
#else
        UseTemporaryUploadBuffer();
#endif
    }

#if KOE_RETOOLED_D3D11_CACHE
    private IEnumerator AfterCacheStartup()
    {
        while (HighLogic.LoadedScene < GameScenes.MAINMENU || !Koe.Retooled.RetooledTextureCache.StartupComplete)
            yield return null;
        UseTemporaryUploadBuffer();
    }
#endif

    private void UseTemporaryUploadBuffer()
    {
        bool wasRetained = QualitySettings.asyncUploadPersistentBuffer;
        QualitySettings.asyncUploadPersistentBuffer = false;
        Debug.Log("[SOE AssetLifetime] upload_buffer_persistent=" + QualitySettings.asyncUploadPersistentBuffer +
            " previous=" + wasRetained + " configured_mib=" + QualitySettings.asyncUploadBufferSize);
#if KOE_RETOOLED_D3D11_CACHE
        Destroy(gameObject);
#elif KOE_RETOOLED
        Destroy(this);
#else
        prepareTextures = true;
        DontDestroyOnLoad(gameObject);
        GameEvents.onGameSceneLoadRequested.Add(AfterAssetLoad);
#endif
    }

#if !KOE_RETOOLED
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
#endif
}

using UnityEngine;
using UnityEngine.Rendering;

internal static class DesktopGraphics
{
    internal static bool SupportsTextureUploads(RuntimePlatform platform, GraphicsDeviceType device)
    {
        switch (platform)
        {
            case RuntimePlatform.WindowsPlayer: return device == GraphicsDeviceType.Direct3D11;
            case RuntimePlatform.OSXPlayer:
                return device == GraphicsDeviceType.Metal || device == GraphicsDeviceType.OpenGLCore;
            case RuntimePlatform.LinuxPlayer:
                return device == GraphicsDeviceType.Vulkan || device == GraphicsDeviceType.OpenGLCore;
            default: return false;
        }
    }
}

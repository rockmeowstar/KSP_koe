# Native Linux launch (stock KSP 1.12.5, x86-64)

We recommend starting KSP through **KoeLinuxLaunch.sh** every time. From the
game directory, run:

```sh
sh GameData/KerbalOverEngineering/KoeLinuxLaunch.sh
```

You can also set a desktop shortcut to run `sh` with the absolute path to
this script in quotes. No executable bit is required when using sh. The
script locates KSP relative to its installation and forwards your game arguments.

In the KOE window, choose **Stock**. Under **Loading & Memory**, enable the
category and select **PNG cache (Linux launcher)** to reuse stock part icons
after the first load. Under **Rendering & Effects**, select **Zink (Linux
launcher)** only if your Mesa installation supports Zink and has a working
Vulkan driver. Save, quit and use the same script again. Both switches start
off and are independent of presets. The script reads the current stock
configuration at each launch. It never rewrites the settings.

Zink translates OpenGL to Vulkan. The script leaves Unity on its supported
renderer and loads the bundled Vulkan layer when requested. If the graphics
driver fails to initialize, run KSP.x86_64 directly, untick Zink in KOE and
save. A direct launch bypasses the script. Neither option requires Steam
configuration, a Harmony relaunch patch or replacing the game executable.

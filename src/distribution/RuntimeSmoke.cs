var retail = Versioning.version_minor == 12;
var expected = retail ? "1.12.5" : "Retooled-1.13";
string runtimeRoot = System.IO.Path.Combine(KSPUtil.ApplicationRootPath, "KOE-cache");
string selectedPath = System.IO.Path.GetFullPath(System.IO.Path.Combine(runtimeRoot, retail ? "stock" : "retooled"))
    + System.IO.Path.DirectorySeparatorChar;
string otherPath = System.IO.Path.GetFullPath(System.IO.Path.Combine(runtimeRoot, retail ? "retooled" : "stock"))
    + System.IO.Path.DirectorySeparatorChar;
var registered = AssemblyLoader.loadedAssemblies.Where(entry => entry.assembly != null).ToArray();
var active = registered.Where(entry => entry.assembly.Location.StartsWith(selectedPath, StringComparison.OrdinalIgnoreCase)).ToArray();
if (registered.Any(entry => entry.assembly.Location.StartsWith(otherPath, StringComparison.OrdinalIgnoreCase)))
    throw new InvalidOperationException("The other KOE runtime was registered.");
string required = Versioning.version_minor == 12 ? "StockOverEngineering" : "KOE.Retooled";
if (!active.Any(entry => entry.assembly.GetName().Name == required))
    throw new InvalidOperationException("The selected core plugin was not registered: " + required);
if (AppDomain.CurrentDomain.GetAssemblies().Any(assembly => !assembly.IsDynamic &&
    assembly.Location.StartsWith(otherPath, StringComparison.OrdinalIgnoreCase)))
    throw new InvalidOperationException("The other KOE runtime was loaded.");
if (retail && !System.IO.File.Exists(System.IO.Path.Combine(KSPUtil.ApplicationRootPath, "GameData",
    "KerbalOverEngineering", "PluginData", "RingTiles", "KOE.SharedTextureTiles.dll.bin")))
    throw new InvalidOperationException("The stock cloud and ring tile module was not published.");
return new { game = Versioning.GetVersionStringWithPrerelease(), unity = Application.unityVersion,
    lane = expected, plugins = active.Select(entry => entry.assembly.GetName().Name).OrderBy(name => name).ToArray() };

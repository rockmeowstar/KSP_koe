if (HighLogic.LoadedScene != GameScenes.FLIGHT || FlightGlobals.ActiveVessel == null)
    throw new InvalidOperationException("Load a test craft in unpacked flight with active buoyancy.");

var vessel = FlightGlobals.ActiveVessel;
var feature = AppDomain.CurrentDomain.GetAssemblies()
    .Select(assembly => assembly.GetType("BuoyancyPoseFeature"))
    .FirstOrDefault(type => type != null);
var applications = feature?.GetMethod("Applications");
if (applications == null)
    throw new InvalidOperationException("The Retooled buoyancy payload is missing.");

// Activate the real water path. The ascent fixture stays clear of the ocean.
var body = vessel.mainBody;
if (body == null || !body.ocean)
    throw new InvalidOperationException("The buoyancy test requires an ocean.");
FlightInputHandler.state.mainThrottle = 0f;
var splash = body.GetWorldSurfacePosition(0d, -70d, -4d);
vessel.SetPosition(splash, true);
vessel.SetWorldVelocity(body.getRFrmVel(splash));
FloatingOrigin.ResetTerrainShaderOffset();

long before = (long)applications.Invoke(null, null);
int checks = 0;
for (int frame = 0; frame < 30; frame++)
{
    await Wait.Frames(1);
    if (FlightGlobals.ActiveVessel != vessel || vessel.packed)
        throw new InvalidOperationException("The test craft left unpacked flight.");
    foreach (var part in vessel.parts)
    {
        var transform = part.partTransform;
        if (transform == null)
            continue;
        var position = transform.position;
        var rotation = transform.rotation;
        transform.GetPositionAndRotation(out Vector3 combinedPosition, out Quaternion combinedRotation);
        if (!SameBits(position.x, combinedPosition.x) || !SameBits(position.y, combinedPosition.y) ||
            !SameBits(position.z, combinedPosition.z) || !SameBits(rotation.x, combinedRotation.x) ||
            !SameBits(rotation.y, combinedRotation.y) || !SameBits(rotation.z, combinedRotation.z) ||
            !SameBits(rotation.w, combinedRotation.w))
            throw new InvalidOperationException("Combined pose changed Transform getter bits on " + part.name);
        checks++;
    }
    if ((long)applications.Invoke(null, null) > before) break;
}
long applied = (long)applications.Invoke(null, null) - before;
if (checks == 0 || applied == 0)
    throw new InvalidOperationException("The scenario produced no poses or patched buoyancy calculations.");
return new { checks, applied, parts = vessel.parts.Count };

bool SameBits(float first, float second)
{
    return BitConverter.GetBytes(first).SequenceEqual(BitConverter.GetBytes(second));
}

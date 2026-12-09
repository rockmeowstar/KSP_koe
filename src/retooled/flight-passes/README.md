# FlightPasses on Retooled RC41

The shipped KOE 0.17.3 `SOE.FlightPasses.dll` gates its 13 entry points on the
`physics` option and the KSP 1.12.5 gameplay MVID `4b449f28-41f8-4227-adfa-ad3149c8fdba`.
It transfers ownership only from recognized KSPCF routes, in four groups, and
restores removed patches if an installation fails. RC41 has the gameplay MVID
`b2313680-0888-48c4-9adc-311fd0c0126e`. Its bundled `KSPCommunityFixes.dll` is
a placeholder consisting of `<Module>`. RC41 delivers the corresponding fixes
through its own gameplay assembly.

| Retail route | KSP 1.12.5 → RC41 CIL instructions | RC41 path |
| --- | ---: | --- |
| `VesselPrecalculate.CalculatePhysicsStats` | 721 → 502 | Uses Unity 6 `linearVelocity` and Rigidbody `worldCenterOfMass`. Retain vessel state, physics mass and orbit fallback order. |
| `FlightIntegrator.Integrate` | 147 → 113 | Applies cached integration acceleration and preserves servo and queued-force handling. |
| `FlightIntegrator.UpdateAerodynamics` | 554 → 413 | Uses cached frame velocity, drag curves and lift response in the step. `DragCubeList.SetDrag` consumes `DragCurveSample`. |
| `FlightIntegrator.UpdateMassStats` | 181 → 166 | Keeps RC41 iteration, `Part.GetResourceMass`, thermal mass and Rigidbody updates. The resource-loop adapter is independently scoped to `Part.GetResourceMass`. |
| `FlightIntegrator.UpdateOcclusionSolar` | 197 → 95 | `UpdateOcclusionProjections` checks the graph, shares directional projection and sorts only when the order changes. |
| `FlightIntegrator.UpdateOcclusionBody` | 206 → 98 | Uses the same shared projection and conditional sort. |
| `FlightIntegrator.UpdateOcclusionConvection` | 341 → 189 | Uses the shared projection and consumes `OcclusionCone.shockTan`, calculated once per cone setup. |
| `FlightIntegrator.PrecalcRadiation` | 281 → 230 | Keeps exposure branches, precision, shielding checks and virtual calls to both area methods. |
| `FlightIntegrator.GetSunArea` | 40 → 24 | Calls RC41's `GetCubeAreaDir`, which accumulates in `float` with separate positive and negative tests. |
| `FlightIntegrator.GetBodyArea` | 47 → 27 | Uses the same face calculation and RC41 body direction. |
| `ModuleSurfaceFX.Update` | 367 → 237 | Calls `KSP.Retooled.Fixes.ModuleRaycasts.Raycast`. |
| `ModuleEngines.EngineExhaustDamage` | 256 → 174 | Calls the same helper and includes RC41's layer mask. |
| `ModuleDeployableSolarPanel.CalculateTrackingLOS` | 303 → 130 | Both casts use the helper. The scaled blocker cache compares step, vessel EntityId and light EntityId. |

The raycast helper coordinates `Physics.SyncTransforms` by rendered frame,
fixed-step context and fixed time. RC41 has three relevant stock orbit paths.
`Orbit.solveEccentricAnomaly` uses `KeplerOrbitBurst`, `PatchedConicSolver`
uses `AsyncPatchSolve` when scheduling is available, and `OrbitLineBatchSystem`
updates the job-backed rendering batch. The retail FlightPasses package owns
zero orbit entry points. The RC41 pilot keeps these paths and all 13 full methods.

The table uses the shipped assemblies, decoded with Mono.Cecil and checked with
ILSpy. REA records the shipped FlightPasses module and method inventory under
`ev_275c4885cb6ad3c2aca0e5258ccfd80e4500e847111d1bd3263e04a1f402abc7`.

## Opt-in tangent pilot

The adapter changes the single `Math.Tan` call whose argument comes from
`OcclusionCone.shockAngle` and whose result is stored in `shockTan`. Admission
requires the exact RC41 MVID, exact 617-byte method body, exclusive Harmony
ownership and matching call context. A fixed 128-entry cache per calling thread
keys the result by the angle's double bits.

Build with `Build-RetooledFlightPasses.ps1 -Managed $Managed -Harmony $Harmony
-Output $Payloads/KOE.Retooled.FlightPasses.dll.koepayload`. For an isolated pilot, append
the following tab-separated entry to `PluginData/retooled-modules.tsv` and set
`flight-shock-tangent=true` in `PluginData/options.cfg`.

```tsv
flight-shock-tangent	KOE.Retooled.FlightPasses.dll.koepayload	Koe.Retooled.RetooledShockTangent	options.cfg
```

`ShockTangentReplay.cs` compiles together with `ShockTangentCache.cs` against
the RC41 gameplay and core Unity references. Run the executable with the
development stand's `RunUnityMono.py`, passing the RC41 game directory followed
by the executable, payload DLL, output TSV and `fleet_coast-inputs.shs` and
`heavy_coast-inputs.shs` from `stock-shock-capture-01`. Place `0Harmony.dll`
beside the executable.

RC41's embedded Mono executed the installed cache on 172,500 actual
`OcclusionCone.Setup` fixture calls with bit-identical angles and results.
The cache also matched 524,288 retail-recorded angles and 172,510 control
and boundary inputs. The fixture uses 500 changing Mach values with 345 cones
per value and repeated part geometry. Median tangent time from 50 alternating
pairs was 8.52 → 3.80 ns on the retail capture and 7.63 → 4.64 ns on the RC41
fixture, with all 50 pairs faster in both cases. A distinct-angle control took
6.91 → 12.87 ns, with all 50 pairs slower. These figures cover the tangent call.
Live RC41 angle reuse, convection time and flight FPS still need measurement.

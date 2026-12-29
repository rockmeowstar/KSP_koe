using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading.Tasks;
using HarmonyLib;
using Soe.Menu;
using UnityEngine;

namespace KerbalOverEngineering
{
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    internal sealed class ScattererNativeMotionMode : MonoBehaviour
    {
        private const string Owner = "koe.scatterer.native-motion-mode";
        private const string MatrixOwner = "StockOverEngineering.Scatterer.MotionMatrix";
        private const string UnityPlayerSha256 = "E661981F033E2F1D32DB6E44D43C0E0C1783B4CB3115CAF393E7722673473317";
        // Renderer_Get_Custom_PropMotionVectorGenerationMode in the reviewed KSP player.
        private const int RendererFlagsOffset = 0x128;
        private const int MotionModeShift = 10;
        [ThreadStatic] private static bool onUnityThread;
        private static DynamicMethod readMode;
        private static MethodInfo original;
#if KOE_SCATTERER_NATIVE_MATRIX
        // Renderer_CUSTOM_get_localToWorldMatrix_Injected calls this native function.
        private const int MatrixReadRva = 0x6AA9A0;
        private static MethodInfo originalMatrix;
        private static DynamicMethod readMatrix;
        private static ReadMatrixInto nativeMatrix;
        private delegate void MatrixReader(Renderer renderer, out Matrix4x4 matrix);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr ReadMatrixInto(IntPtr renderer, out Matrix4x4 matrix);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern IntPtr GetModuleHandleW(string name);
#endif

        private IEnumerator Start()
        {
            try
            {
                if (!StartupOptions.Enabled("scatterer-motion-matrices") || IntPtr.Size != 8 ||
                    Application.platform != RuntimePlatform.WindowsPlayer) yield break;
                var taa = AccessTools.TypeByName("Scatterer.TemporalAntiAliasing");
                if (taa == null) yield break;

                DontDestroyOnLoad(gameObject);
                string playerPath = Path.Combine(KSPUtil.ApplicationRootPath, "UnityPlayer.dll");
                var verification = Task.Run(() => MatchesReviewedPlayer(playerPath));
                while (!verification.IsCompleted) yield return null;
                if (verification.IsFaulted)
                    Debug.LogWarning("[KOE Scatterer] Native motion-mode read unavailable: " +
                        verification.Exception.GetBaseException().Message);
                else if (verification.Result && StartupOptions.Enabled("scatterer-motion-matrices"))
                    Install(taa);
            }
            finally { Destroy(gameObject); }
        }

        private static bool MatchesReviewedPlayer(string path)
        {
            using (var file = File.OpenRead(path))
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "") == UnityPlayerSha256;
        }

        private static void Install(Type taa)
        {
            Harmony harmony = null;
            try
            {
                var update = AccessTools.DeclaredMethod(taa, "UpdateVesselRendererMotionModes", Type.EmptyTypes);
                original = AccessTools.PropertyGetter(typeof(Renderer), "motionVectorGenerationMode");
                var cachedPointer = AccessTools.Field(typeof(UnityEngine.Object), "m_CachedPtr");
                if (update == null || original == null || cachedPointer == null ||
                    cachedPointer.FieldType != typeof(IntPtr) || cachedPointer.IsStatic ||
                    (original.GetMethodImplementationFlags() & MethodImplAttributes.InternalCall) == 0 ||
                    Harmony.GetPatchInfo(original) != null) return;
                var prior = Harmony.GetPatchInfo(update);
                if (prior != null && prior.Owners.Any(owner => owner != MatrixOwner)) return;
                onUnityThread = true;
                readMode = MakeReader(cachedPointer, original);
#if KOE_SCATTERER_NATIVE_MATRIX
                originalMatrix = AccessTools.PropertyGetter(typeof(Renderer), "localToWorldMatrix");
                var player = GetModuleHandleW("UnityPlayer.dll");
                if (player == IntPtr.Zero || originalMatrix == null ||
                    Harmony.GetPatchInfo(originalMatrix) != null || Marshal.SizeOf(typeof(Matrix4x4)) != 64) return;
                nativeMatrix = (ReadMatrixInto)Marshal.GetDelegateForFunctionPointer(
                    IntPtr.Add(player, MatrixReadRva), typeof(ReadMatrixInto));
                readMatrix = MakeMatrixReader(cachedPointer);
#endif
                if (!VerifyReader() || !Rewrite(PatchProcessor.GetOriginalInstructions(update)).Any(i => i.Calls(readMode)))
                    return;
                harmony = new Harmony(Owner);
                harmony.Patch(update, transpiler: new HarmonyMethod(typeof(ScattererNativeMotionMode), "Rewrite")
                    { priority = Priority.Last });
#if KOE_SCATTERER_NATIVE_MATRIX
                Debug.Log("[KOE Scatterer] Uses verified native renderer matrix and motion-mode reads.");
#else
                Debug.Log("[KOE Scatterer] Uses the verified native motion-mode read.");
#endif
            }
            catch (Exception error)
            {
                if (harmony != null) harmony.UnpatchAll(Owner);
                Debug.LogWarning("[KOE Scatterer] Native motion-mode read unavailable: " + error.Message);
            }
        }

        private static DynamicMethod MakeReader(FieldInfo cachedPointer, MethodInfo getter)
        {
            var method = new DynamicMethod("ReadMotionMode", getter.ReturnType,
                new[] { getter.DeclaringType }, typeof(ScattererNativeMotionMode).Module, true);
            var il = method.GetILGenerator();
            var fallback = il.DefineLabel();
            var noPointer = il.DefineLabel();
            il.Emit(OpCodes.Ldsfld, AccessTools.Field(typeof(ScattererNativeMotionMode), "onUnityThread"));
            il.Emit(OpCodes.Brfalse_S, fallback);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, cachedPointer);
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Brfalse_S, noPointer);
            il.Emit(OpCodes.Ldc_I4, RendererFlagsOffset);
            il.Emit(OpCodes.Conv_I);
            il.Emit(OpCodes.Add);
            il.Emit(OpCodes.Ldind_I4);
            il.Emit(OpCodes.Ldc_I4_S, (sbyte)MotionModeShift);
            il.Emit(OpCodes.Shr_Un);
            il.Emit(OpCodes.Ldc_I4_3);
            il.Emit(OpCodes.And);
            il.Emit(OpCodes.Ret);
            il.MarkLabel(noPointer);
            il.Emit(OpCodes.Pop);
            il.MarkLabel(fallback);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Callvirt, getter);
            il.Emit(OpCodes.Ret);
            return method;
        }

#if KOE_SCATTERER_NATIVE_MATRIX
        private static DynamicMethod MakeMatrixReader(FieldInfo cachedPointer)
        {
            var method = new DynamicMethod("ReadRendererMatrix", typeof(void),
                new[] { typeof(Renderer), typeof(Matrix4x4).MakeByRefType() },
                typeof(ScattererNativeMotionMode).Module, true);
            var il = method.GetILGenerator();
            var renderer = il.DeclareLocal(typeof(IntPtr));
            var fallback = il.DefineLabel();
            var noPointer = il.DefineLabel();
            il.Emit(OpCodes.Ldsfld, AccessTools.Field(typeof(ScattererNativeMotionMode), "onUnityThread"));
            il.Emit(OpCodes.Brfalse_S, fallback);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, cachedPointer);
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Brfalse_S, noPointer);
            il.Emit(OpCodes.Stloc, renderer);
            il.Emit(OpCodes.Ldsfld, AccessTools.Field(typeof(ScattererNativeMotionMode), "nativeMatrix"));
            il.Emit(OpCodes.Ldloc, renderer);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Callvirt, typeof(ReadMatrixInto).GetMethod("Invoke"));
            il.Emit(OpCodes.Pop);
            il.Emit(OpCodes.Ret);
            il.MarkLabel(noPointer);
            il.Emit(OpCodes.Pop);
            il.MarkLabel(fallback);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Callvirt, originalMatrix);
            il.Emit(OpCodes.Stobj, typeof(Matrix4x4));
            il.Emit(OpCodes.Ret);
            return method;
        }
#endif

        private static bool VerifyReader()
        {
            if (!onUnityThread) return false;
            var read = (Func<Renderer, MotionVectorGenerationMode>)readMode.CreateDelegate(
                typeof(Func<Renderer, MotionVectorGenerationMode>));
            var testObject = new GameObject("KOE motion mode self-check");
            try
            {
                testObject.SetActive(false);
                var renderer = testObject.AddComponent<MeshRenderer>();
                foreach (MotionVectorGenerationMode mode in Enum.GetValues(typeof(MotionVectorGenerationMode)))
                {
                    renderer.motionVectorGenerationMode = mode;
                    if (read(renderer) != renderer.motionVectorGenerationMode) return false;
                }
#if KOE_SCATTERER_NATIVE_MATRIX
                var matrixReader = (MatrixReader)readMatrix.CreateDelegate(typeof(MatrixReader));
                testObject.transform.position = new Vector3(-34.25f, 28.75f, 243.125f);
                testObject.transform.rotation = Quaternion.Euler(33f, -9f, 216f);
                testObject.transform.localScale = new Vector3(-2.5f, 1.75f, 0.625f);
                Matrix4x4 actual;
                matrixReader(renderer, out actual);
                if (!SameMatrixBits(actual, renderer.localToWorldMatrix)) return false;
#endif
                return true;
            }
            finally
            {
                DestroyImmediate(testObject);
            }
        }

#if KOE_SCATTERER_NATIVE_MATRIX
        private static unsafe bool SameMatrixBits(Matrix4x4 actual, Matrix4x4 expected)
        {
            var first = (long*)&actual;
            var second = (long*)&expected;
            for (int i = 0; i < 8; i++)
                if (first[i] != second[i]) return false;
            return true;
        }
#endif

        private static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.Select(i => new CodeInstruction(i)).ToList();
            int index = code.FindIndex(i => i.opcode == OpCodes.Callvirt && i.Calls(original));
            if (index < 1 || code.Count(i => i.Calls(original)) != 1 ||
                code[index - 1].opcode != OpCodes.Ldfld || !(code[index - 1].operand is FieldInfo) ||
                ((FieldInfo)code[index - 1].operand).FieldType != typeof(Renderer)) return code;
            code[index].opcode = OpCodes.Call;
            code[index].operand = readMode;
#if KOE_SCATTERER_NATIVE_MATRIX
            int matrix = code.FindIndex(i => i.opcode == OpCodes.Callvirt && i.Calls(originalMatrix));
            if (matrix < 1 || matrix + 1 >= code.Count || code.Count(i => i.Calls(originalMatrix)) != 1 ||
                code[matrix - 1].opcode != OpCodes.Ldfld || !(code[matrix - 1].operand is FieldInfo) ||
                ((FieldInfo)code[matrix - 1].operand).FieldType != typeof(Renderer))
                throw new NotSupportedException("The Scatterer matrix read site changed shape.");
            var store = code[matrix + 1];
            var target = store.operand as LocalBuilder;
            if ((store.opcode != OpCodes.Stloc && store.opcode != OpCodes.Stloc_S) || target == null ||
                target.LocalType != typeof(Matrix4x4) || store.labels.Count != 0 || store.blocks.Count != 0)
                throw new NotSupportedException("The Scatterer matrix destination changed shape.");
            code[matrix].opcode = OpCodes.Ldloca;
            code[matrix].operand = target;
            store.opcode = OpCodes.Call;
            store.operand = readMatrix;
#endif
            return code;
        }
    }
}

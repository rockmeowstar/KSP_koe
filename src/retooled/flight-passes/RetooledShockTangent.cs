using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using HarmonyLib;

namespace Koe.Retooled
{
    public static class RetooledShockTangent
    {
        private const string Owner = "koe.retooled.flight-passes.shock-tangent";
        private const string ReviewedIl = "2584979A4BBCFF678C8AE116BF58F9DF8ED78496F2ED758439B22ED8C2CC2BA7";
        private static readonly Type[] Parameters =
            { typeof(OcclusionData), typeof(double), typeof(double), typeof(double) };
        private static readonly FieldInfo Angle = AccessTools.DeclaredField(typeof(OcclusionCone), "shockAngle");
        private static readonly FieldInfo Tangent = AccessTools.DeclaredField(typeof(OcclusionCone), "shockTan");
        private static readonly MethodInfo StockTan = AccessTools.DeclaredMethod(typeof(Math), "Tan", new[] { typeof(double) });
        private static readonly MethodInfo CachedTan = AccessTools.DeclaredMethod(typeof(ShockTangentCache), "Tan");
        private static readonly MethodInfo Transpiler = AccessTools.DeclaredMethod(typeof(RetooledShockTangent), "ReplaceTangent");

        public static string Install(string optionsPath)
        {
            if (!OptedIn(optionsPath))
                return "Enable flight-shock-tangent=true to test";
            if (!RetooledRuntime.IsReviewedAssembly(typeof(OcclusionCone).Assembly))
                return "Unreviewed game assembly";

            var setup = AccessTools.DeclaredMethod(typeof(OcclusionCone), "Setup", Parameters);
            if (setup == null || setup.ReturnType != typeof(void) || !MatchesReviewedBody(setup))
                return "Unreviewed convection method";
            var existing = Harmony.GetPatchInfo(setup);
            if (existing != null && existing.Owners.Count != 0)
                return "Existing convection patch";

            var harmony = new Harmony(Owner);
            try
            {
                harmony.Patch(setup, transpiler: new HarmonyMethod(Transpiler));
                var applied = Harmony.GetPatchInfo(setup);
                if (applied == null || applied.Transpilers.Count != 1 || applied.Transpilers[0].PatchMethod != Transpiler)
                    throw new InvalidOperationException("Convection transpiler was not installed");
            }
            catch
            {
                harmony.Unpatch(setup, HarmonyPatchType.All, Owner);
                throw;
            }
            return "Installed";
        }

        private static bool OptedIn(string path)
        {
            bool enabled = false;
            if (!File.Exists(path))
                return enabled;
            foreach (string line in File.ReadLines(path))
            {
                int separator = line.IndexOf('=');
                bool value;
                if (separator > 0 && line.Substring(0, separator).Trim() == "flight-shock-tangent" &&
                    bool.TryParse(line.Substring(separator + 1).Trim(), out value))
                    enabled = value;
            }
            return enabled;
        }

        private static bool MatchesReviewedBody(MethodInfo setup)
        {
            var body = setup.GetMethodBody();
            if (body == null)
                return false;
            using (var hash = SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(body.GetILAsByteArray())).Replace("-", "") == ReviewedIl;
        }

        private static IEnumerable<CodeInstruction> ReplaceTangent(IEnumerable<CodeInstruction> instructions)
        {
            var body = new List<CodeInstruction>(instructions);
            int match = -1;
            for (int i = 0; i < body.Count; i++)
            {
                if (!body[i].Calls(StockTan))
                    continue;
                if (match >= 0 || i == 0 || i + 1 == body.Count ||
                    body[i - 1].opcode != OpCodes.Ldfld || !Equals(body[i - 1].operand, Angle) ||
                    body[i + 1].opcode != OpCodes.Stfld || !Equals(body[i + 1].operand, Tangent))
                    throw new InvalidOperationException("Unexpected convection tangent call");
                match = i;
            }
            if (match < 0)
                throw new InvalidOperationException("Convection tangent call missing");
            body[match].operand = CachedTan;
            return body;
        }
    }
}

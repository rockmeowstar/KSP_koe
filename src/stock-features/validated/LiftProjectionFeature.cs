using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

public static class LiftProjectionFeature
{
    const string Owner = "soe.stock.lift-projection";
    static readonly MethodInfo StockProject = AccessTools.DeclaredMethod(typeof(Vector3), "ProjectOnPlane");
    static readonly MethodInfo StockNegation = AccessTools.DeclaredMethod(typeof(Vector3), "op_UnaryNegation");
    static readonly MethodInfo StockDot = AccessTools.DeclaredMethod(typeof(Vector3), "Dot");
    static Harmony harmony;
    static MethodInfo target;
    static bool enabled, verify, rejected;
    static int checkedVectors;

    public static string Install()
    {
        target = AccessTools.DeclaredMethod(typeof(FlightIntegrator), "ApplyAeroLift",
            new[]{typeof(Part),typeof(Rigidbody),typeof(ForceMode)});
        if (target==null || StockProject==null || StockNegation==null || StockDot==null)
            return "Aero projection methods unavailable";
        foreach(var method in new[]{target,StockProject,StockNegation,StockDot})
            if(Harmony.GetPatchInfo(method)!=null)return "Aero projection already owned";
        var body=PatchProcessor.GetOriginalInstructions(target);
        if(FindProjection(body)<0)return "Unrecognized stock lift sequence";
        harmony=new Harmony(Owner);
        verify=Environment.GetEnvironmentVariable("SOE_VERIFY_LIFT_PROJECTION")=="1";
        return "Installed";
    }

    public static void SetEnabled(bool value)
    {
        if(enabled==value)return;
        if(value)harmony.Patch(target,transpiler:new HarmonyMethod(typeof(LiftProjectionFeature),"Rewrite"));
        else harmony.Unpatch(target,HarmonyPatchType.Transpiler,Owner);
        enabled=value;
    }

    static int FindProjection(List<CodeInstruction> body)
    {
        var direction=AccessTools.DeclaredField(typeof(Part),"dragVectorDir");
        int index=body.FindIndex(i=>i.Calls(StockProject));
        if(direction==null || index<6 || index!=body.FindLastIndex(i=>i.Calls(StockProject)) ||
            body[index-6].opcode!=OpCodes.Ldloc_1 || body[index-5].opcode!=OpCodes.Ldarg_1 ||
            !body[index-4].LoadsField(direction) || !body[index-3].Calls(StockNegation) ||
            body[index-2].opcode!=OpCodes.Dup || body[index-1].opcode!=OpCodes.Pop)
            return -1;
        for(int i=index-3;i<=index;++i)
            if(body[i].labels.Count!=0||body[i].blocks.Count!=0)return -1;
        return index-3;
    }

    static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> original)
    {
        var body=new List<CodeInstruction>(original);
        int index=FindProjection(body);
        if(index<0)return body;
        var method=verify?AccessTools.DeclaredMethod(typeof(LiftProjectionFeature),"ProjectVerified"):
            AccessTools.DeclaredMethod(typeof(LiftProjectionMath),"Project");
        body.RemoveRange(index,4);
        body.Insert(index,new CodeInstruction(OpCodes.Call,method));
        return body;
    }

    static unsafe int Bits(float value) { return *(int*)&value; }

    static Vector3 ProjectVerified(Vector3 vector,Vector3 drag)
    {
        if(rejected)return Vector3.ProjectOnPlane(vector,-drag);
        var exact=LiftProjectionMath.Project(vector,drag);
        if(checkedVectors>=4096)return exact;
        var stock=Vector3.ProjectOnPlane(vector,-drag);
        if(Bits(exact.x)!=Bits(stock.x)||Bits(exact.y)!=Bits(stock.y)||Bits(exact.z)!=Bits(stock.z))
        {
            rejected=true;
            UnityEngine.Debug.LogError("[SOE LiftProjection] Arithmetic mismatch. Falling back to stock.");
            return stock;
        }
        if(++checkedVectors==4096)UnityEngine.Debug.Log("[SOE LiftProjection] 4096 live bit-identical projections");
        return exact;
    }
}

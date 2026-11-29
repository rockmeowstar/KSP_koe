using System;
using System.Reflection.Emit;
using HarmonyLib;
using KSP.UI.Screens.Flight;

namespace KerbalOverEngineering.Portraits
{
    internal static class PortraitFieldReader
    {
        internal static Func<object, KerbalPortrait> Bind(Type ownerType)
        {
            var field = AccessTools.Field(ownerType, "portrait");
            if (field == null || field.IsStatic || !typeof(KerbalPortrait).IsAssignableFrom(field.FieldType))
                throw new MissingFieldException(ownerType.FullName, "portrait");

            var method = new DynamicMethod("KOE_ReadPortrait", typeof(KerbalPortrait), new[] { typeof(object) }, typeof(PortraitFieldReader), true);
            var il = method.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Castclass, field.DeclaringType);
            il.Emit(OpCodes.Ldfld, field);
            il.Emit(OpCodes.Ret);
            return (Func<object, KerbalPortrait>)method.CreateDelegate(typeof(Func<object, KerbalPortrait>));
        }
    }
}

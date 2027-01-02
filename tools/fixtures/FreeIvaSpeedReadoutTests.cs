using System;
using System.Collections.Generic;
using System.Globalization;

using System.Reflection;
using System.Linq;

using System.Reflection.Emit;
using Soe.Menu;

namespace UnityEngine { class Time { public static int frameCount; } }
namespace KSP.Localization { class Localizer {public static Localizer Instance=new Localizer();public static string CurrentLanguage="en-us";} }
namespace HarmonyLib {
  class HarmonyMethod {public HarmonyMethod(Type t,string key){}}
  class Harmony {public static object GetPatchInfo(MethodInfo m)=>null; public void Patch(MethodInfo a,HarmonyMethod transpiler){} }
  class CodeInstruction
  {
    public object operand;
    public CodeInstruction(CodeInstruction sample){ operand=sample.operand;}
    public bool Calls(MethodInfo m)=>false;
  }
  class AccessTools {public static MethodInfo DeclaredMethod(Type type,string name,Type[] signature=null){return type.GetMethod(name,BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic);} }
}
class FreeIvaInteriorBlock {public static bool Walking;}
class InternalSpeed {}
class MethodContract {public static bool Matches(MethodInfo m,string hash)=>false;}
class KSPUtil
{
    public static int calls;
    public static string LocalizeNumber(double x,string pattern)
    {
        calls++;
        return KSP.Localization.Localizer.CurrentLanguage+":"+x.ToString(pattern,CultureInfo.CurrentCulture);
    }
}
class CabinFormat
{
    static readonly Func<double,string,string> F=(Func<double,string,string>)Delegate.CreateDelegate(
        typeof(Func<double,string,string>),typeof(FreeIvaSpeedReadout).GetMethod("Format",BindingFlags.Static|BindingFlags.NonPublic));
    static void Verify(bool b){if(!b)throw new Exception("readout drift");}
    static void Compare(double x,string fmt)
    {
        var expected=KSPUtil.LocalizeNumber(x,fmt);
        Verify(F(x,fmt)==expected);
    }
    static void Main()
    {
        var old=CultureInfo.CurrentCulture;
        try
        {
            FreeIvaInteriorBlock.Walking=true;
            var r=new Random(801);
            foreach(string lang in new[]{"en-US","ru-RU","fr-FR","de-DE","ja-JP"})
            {
                CultureInfo.CurrentCulture=CultureInfo.GetCultureInfo(lang);
                KSP.Localization.Localizer.CurrentLanguage=lang;
                for(int k=0;k<500;k++)
                {
                    var x=(r.NextDouble()-.5)*1e7;
                    foreach(var fmt in new[]{"0.00","N1","0.0","G8","R"})
                    {
                        Compare(x,fmt);int c=KSPUtil.calls;
                        Compare(x,fmt);Verify(KSPUtil.calls==c+1);
                        UnityEngine.Time.frameCount++;Compare(x,fmt);Verify(KSPUtil.calls==c+3);
                    }
                }
                foreach(var x in new[]{0.0,-0.0,double.PositiveInfinity,double.NaN,double.NegativeInfinity,1e-10,1e12,1.234567,1.234568})
                    Compare(x,"R");
            }
            KSP.Localization.Localizer.CurrentLanguage="a";Compare(15,"0.0");
            KSP.Localization.Localizer.CurrentLanguage="b";Compare(15,"0.0");
            CultureInfo.CurrentCulture=new CultureInfo("fr-FR");
            Compare(25,"N1");CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator="!";
            Compare(25,"N1");Verify(F(25,"N1").Contains("!"));
            var nfi=CultureInfo.CurrentCulture.NumberFormat;
            foreach (var fmt in new[]{"N0","F1","F2"})
            {
                Compare(1123456.13,fmt);
                var count=KSPUtil.calls;Compare(1123456.13,fmt);Verify(KSPUtil.calls==count+1);
                nfi.NumberDecimalSeparator=fmt+"~";
                nfi.NumberGroupSeparator=fmt+"#";
                Compare(1123456.13,fmt);
                nfi.NumberGroupSizes=new[]{2,3,0};
                Compare(1123456.13,fmt);
                nfi.NumberNegativePattern=2;
                Compare(-1123456.13,fmt);
                nfi.NegativeSign="neg";
                Compare(-1123456.13,fmt);
            }
            FreeIvaInteriorBlock.Walking=false;
            int before=KSPUtil.calls;F(25,"N1");F(25,"N1");Verify(KSPUtil.calls==before+2);
            FreeIvaInteriorBlock.Walking=true;
            CultureInfo.CurrentCulture=CultureInfo.GetCultureInfo("en-US");
            Console.WriteLine("Numeric parity and invalidation passed.");
        }
        finally {CultureInfo.CurrentCulture=old;FreeIvaSpeedReadout.Clear();}
    }
}

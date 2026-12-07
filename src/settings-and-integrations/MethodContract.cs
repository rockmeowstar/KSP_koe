using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using System.Text;

namespace Soe.Menu
{
    // This identifies the audited implementation of one method across assembly
    // version changes and metadata token renumbering.
    internal static class MethodContract
    {
        private static readonly Dictionary<short, OpCode> Opcodes = typeof(OpCodes)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.FieldType == typeof(OpCode))
            .Select(field => (OpCode)field.GetValue(null)).ToDictionary(opcode => opcode.Value);

        internal static string Fingerprint(MethodInfo method)
        {
            var body = method.GetMethodBody();
            var code = body.GetILAsByteArray();
            var canonical = new StringBuilder();
            foreach (var local in body.LocalVariables)
                canonical.Append("local:").Append(TypeName(local.LocalType)).Append(':').Append(local.IsPinned).Append('\n');
            foreach (var clause in body.ExceptionHandlingClauses)
                canonical.Append(clause.Flags).Append(':').Append(clause.TryOffset).Append(':').Append(clause.TryLength)
                    .Append(':').Append(clause.HandlerOffset).Append(':').Append(clause.HandlerLength).Append(':')
                    .Append(clause.Flags == ExceptionHandlingClauseOptions.Clause ? TypeName(clause.CatchType) :
                            clause.Flags == ExceptionHandlingClauseOptions.Filter ? clause.FilterOffset.ToString(CultureInfo.InvariantCulture) : "-")
                    .Append('\n');

            for (int at = 0; at < code.Length;)
            {
                short key = code[at++];
                if (key == 0xfe) key = (short)(0xfe00 | code[at++]);
                var opcode = Opcodes[key];
                canonical.Append(opcode.Name).Append(':');
                switch (opcode.OperandType)
                {
                    case OperandType.InlineNone:
                        break;
                    case OperandType.InlineField:
                    case OperandType.InlineMethod:
                    case OperandType.InlineTok:
                    case OperandType.InlineType:
                        canonical.Append(MemberName(method.Module.ResolveMember(BitConverter.ToInt32(code, at),
                            method.DeclaringType.GetGenericArguments(), method.GetGenericArguments())));
                        at += 4;
                        break;
                    case OperandType.InlineString:
                        string value = method.Module.ResolveString(BitConverter.ToInt32(code, at));
                        canonical.Append(value.Length).Append(':').Append(value);
                        at += 4;
                        break;
                    case OperandType.InlineSwitch:
                        AppendBytes(canonical, code, ref at, 4 + BitConverter.ToInt32(code, at) * 4);
                        break;
                    case OperandType.InlineI8:
                    case OperandType.InlineR:
                        AppendBytes(canonical, code, ref at, 8);
                        break;
                    case OperandType.InlineVar:
                        AppendBytes(canonical, code, ref at, 2);
                        break;
                    case OperandType.ShortInlineBrTarget:
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar:
                        AppendBytes(canonical, code, ref at, 1);
                        break;
                    case OperandType.InlineSig:
                        throw new NotSupportedException("Cannot verify an indirect signature in " + method.Name);
                    default:
                        AppendBytes(canonical, code, ref at, 4);
                        break;
                }
                canonical.Append('\n');
            }
            using (var hash = SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(canonical.ToString()))).Replace("-", "");
        }

        internal static bool Matches(MethodInfo method, string expected)
        {
            try { return method != null && method.GetMethodBody() != null && Fingerprint(method) == expected; }
            catch (ArgumentException) { return false; }
            catch (TypeLoadException) { return false; }
            catch (System.IO.FileNotFoundException) { return false; }
            catch (NotSupportedException) { return false; }
        }

        private static void AppendBytes(StringBuilder output, byte[] code, ref int offset, int length)
        {
            output.Append(BitConverter.ToString(code, offset, length));
            offset += length;
        }

        private static string MemberName(MemberInfo member)
        {
            var type = member as Type;
            if (type != null) return TypeName(type);
            var field = member as FieldInfo;
            if (field != null)
                return TypeName(field.DeclaringType) + "." + field.Name + ":" + TypeName(field.FieldType);
            var method = (MethodBase)member;
            var result = method as MethodInfo;
            return TypeName(method.DeclaringType) + "." + method.Name + "(" +
                string.Join(",", method.GetParameters().Select(parameter => TypeName(parameter.ParameterType))) + ")" +
                (result == null ? "" : ":" + TypeName(result.ReturnType)) +
                (method.IsGenericMethod ? "<" + string.Join(",", method.GetGenericArguments().Select(TypeName)) + ">" : "");
        }

        private static string TypeName(Type type)
        {
            if (type.IsByRef) return TypeName(type.GetElementType()) + "&";
            if (type.IsPointer) return TypeName(type.GetElementType()) + "*";
            if (type.IsArray) return TypeName(type.GetElementType()) + "[" + new string(',', type.GetArrayRank() - 1) + "]";
            if (type.IsGenericParameter) return (type.DeclaringMethod != null ? "!!" : "!") + type.GenericParameterPosition;
            if (!type.IsGenericType) return type.FullName;
            return type.GetGenericTypeDefinition().FullName + "<" +
                string.Join(",", type.GetGenericArguments().Select(TypeName)) + ">";
        }
    }
}

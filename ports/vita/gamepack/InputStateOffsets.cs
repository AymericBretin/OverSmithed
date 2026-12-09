using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class InputStateOffsets
{
    private const string StateInterface = "UnityEngine.InputSystem.LowLevel.IInputStateTypeInfo";

    public static int Run(ModuleDefinition module, List<string> log, List<string> errors)
    {
        var layout = module.GetType("UnityEngine.InputSystem.Layouts.InputControlLayout");
        var callSites = layout.Methods.Where(method => method.HasBody)
            .SelectMany(method => method.Body.Instructions)
            .Where(IsDynamicOffsetOf).ToArray();
        if (callSites.Length != 2)
        {
            errors.Add("Expected the two InputControlLayout offset call sites from Input System 1.20.");
            return 0;
        }

        var states = module.GetTypes().Where(type => type.IsValueType &&
            type.Interfaces.Any(implementation => implementation.InterfaceType.FullName == StateInterface))
            .OrderBy(type => type.FullName, StringComparer.Ordinal).ToArray();
        if (states.Length == 0)
        {
            errors.Add("No built-in Input System state layouts found.");
            return 0;
        }

        var original = Assembly.LoadFrom(module.FileName);
        var offsetMethod = MakeOffsetMethod(module, layout);
        var il = offsetMethod.Body.GetILProcessor();
        var fullName = module.ImportReference(typeof(Type).GetProperty("FullName").GetGetMethod());
        var equals = module.ImportReference(typeof(string).GetMethod("op_Equality", new[] { typeof(string), typeof(string) }));
        var intptr = module.ImportReference(typeof(IntPtr).GetConstructor(new[] { typeof(int) }));
        var fieldCount = 0;
        foreach (var state in states)
        {
            var name = state.FullName.Replace('/', '+');
            var originalState = original.GetType(name, true);
            if (!state.IsExplicitLayout && !ArmLayoutMatchesHost(originalState))
            {
                errors.Add("Input state has an architecture-dependent layout: " + name);
                continue;
            }
            var fields = originalState.GetFields(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            var nextType = Instruction.Create(OpCodes.Nop);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Callvirt, fullName);
            il.Emit(OpCodes.Ldstr, name);
            il.Emit(OpCodes.Call, equals);
            il.Emit(OpCodes.Brfalse, nextType);
            foreach (var field in fields.OrderBy(item => item.Name, StringComparer.Ordinal))
            {
                var offset = Marshal.OffsetOf(originalState, field.Name).ToInt32();
                if (state.IsExplicitLayout && state.Fields.Single(item => item.Name == field.Name).Offset != offset)
                {
                    errors.Add("Host marshalling disagrees with the declared field offset: " + name + "." + field.Name);
                    continue;
                }
                var nextField = Instruction.Create(OpCodes.Nop);
                il.Emit(OpCodes.Ldarg_1);
                il.Emit(OpCodes.Ldstr, field.Name);
                il.Emit(OpCodes.Call, equals);
                il.Emit(OpCodes.Brfalse, nextField);
                il.Emit(OpCodes.Ldc_I4, offset);
                il.Emit(OpCodes.Newobj, intptr);
                il.Emit(OpCodes.Ret);
                il.Append(nextField);
                ++fieldCount;
            }
            il.Append(nextType);
        }
        if (errors.Count > 0)
            return 0;

        il.Emit(OpCodes.Ldstr, "No ARMv7 offset was verified for this input state field.");
        il.Emit(OpCodes.Newobj, module.ImportReference(typeof(ArgumentException).GetConstructor(new[] { typeof(string) })));
        il.Emit(OpCodes.Throw);
        foreach (var call in callSites)
            call.Operand = offsetMethod;
        log.Add("Pinned " + fieldCount + " fields across " + states.Length + " built-in Input System state layouts.");
        return callSites.Length;
    }

    private static bool IsDynamicOffsetOf(Instruction instruction)
    {
        var target = instruction.Operand as MethodReference;
        return instruction.OpCode == OpCodes.Call && target != null &&
            target.DeclaringType.FullName == "System.Runtime.InteropServices.Marshal" &&
            target.Name == "OffsetOf" && target.Parameters.Count == 2 &&
            target.Parameters[0].ParameterType.FullName == "System.Type";
    }

    private static MethodDefinition MakeOffsetMethod(ModuleDefinition module, TypeDefinition layout)
    {
        var method = new MethodDefinition("GetVitaStateFieldOffset",
            Mono.Cecil.MethodAttributes.Private | Mono.Cecil.MethodAttributes.Static, module.TypeSystem.IntPtr);
        method.Parameters.Add(new ParameterDefinition("state", Mono.Cecil.ParameterAttributes.None, module.ImportReference(typeof(Type))));
        method.Parameters.Add(new ParameterDefinition("field", Mono.Cecil.ParameterAttributes.None, module.TypeSystem.String));
        layout.Methods.Add(method);
        return method;
    }

    private static bool ArmLayoutMatchesHost(Type type)
    {
        if (type.IsEnum)
            return ArmLayoutMatchesHost(Enum.GetUnderlyingType(type));
        if (type == typeof(byte) || type == typeof(sbyte) || type == typeof(short) || type == typeof(ushort) ||
            type == typeof(int) || type == typeof(uint) || type == typeof(float))
            return true;
        return type.IsValueType && !type.IsPrimitive && (type.IsLayoutSequential || type.IsExplicitLayout) &&
               type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                   .All(field => ArmLayoutMatchesHost(field.FieldType));
    }
}

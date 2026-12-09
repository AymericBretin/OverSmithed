using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class VitaInputStateFormats
{
    public static int Run(ModuleDefinition module, List<string> log, List<string> errors)
    {
        var layout = module.GetType("UnityEngine.InputSystem.Layouts.InputControlLayout");
        var fromType = layout.Methods.Single(method => method.Name == "FromType" && method.Parameters.Count == 2);
        var instructions = fromType.Body.Instructions;
        var activation = instructions.Single(instruction => IsCall(instruction, "System.Activator", "CreateInstance"));
        var cast = activation.Next;
        var format = cast.Next;
        var stateInterface = module.GetType("UnityEngine.InputSystem.LowLevel.IInputStateTypeInfo");
        if (cast.OpCode != OpCodes.Castclass || ((TypeReference)cast.Operand).FullName != stateInterface.FullName ||
            !IsCall(format, stateInterface.FullName, "get_format"))
        {
            errors.Add("InputControlLayout.FromType changed its reflected state format lookup.");
            return 0;
        }

        var originalCreate = (MethodReference)activation.Operand;
        var originalFormat = (MethodReference)format.Operand;
        var systemType = originalCreate.Parameters[0].ParameterType;
        var getType = (MethodReference)instructions.First(instruction => IsCall(instruction, "System.Type", "GetTypeFromHandle")).Operand;
        var compareTypes = new MethodReference("op_Equality", module.TypeSystem.Boolean, systemType);
        compareTypes.Parameters.Add(new ParameterDefinition(systemType));
        compareTypes.Parameters.Add(new ParameterDefinition(systemType));
        var getter = new MethodDefinition("ReadStateFormatForVita", MethodAttributes.Static | MethodAttributes.Private, originalFormat.ReturnType);
        getter.Parameters.Add(new ParameterDefinition("stateType", ParameterAttributes.None, systemType));
        layout.Methods.Add(getter);
        var il = getter.Body.GetILProcessor();

        // These default states return their static format getter unchanged. Keep
        // the original reflected construction for any other registered device state.
        foreach (var name in new[] { "GamepadState", "MouseState", "KeyboardState" })
        {
            var concrete = module.GetType("UnityEngine.InputSystem.LowLevel." + name);
            var direct = concrete.Methods.Single(method => method.Name == "get_Format" && method.IsStatic && !method.HasParameters);
            var nextType = Instruction.Create(OpCodes.Nop);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldtoken, concrete);
            il.Emit(OpCodes.Call, getType);
            il.Emit(OpCodes.Call, compareTypes);
            il.Emit(OpCodes.Brfalse, nextType);
            il.Emit(OpCodes.Call, direct);
            il.Emit(OpCodes.Ret);
            il.Append(nextType);
        }
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call, originalCreate);
        il.Emit(OpCodes.Castclass, stateInterface);
        il.Emit(OpCodes.Callvirt, originalFormat);
        il.Emit(OpCodes.Ret);
        activation.Operand = getter;
        cast.OpCode = OpCodes.Nop;
        cast.Operand = null;
        format.OpCode = OpCodes.Nop;
        format.Operand = null;
        log.Add("Read the original GamepadState, MouseState and KeyboardState format getters without reflection boxing.");
        return 1;
    }

    private static bool IsCall(Instruction instruction, string owner, string name)
    {
        var method = instruction.Operand as MethodReference;
        return (instruction.OpCode == OpCodes.Call || instruction.OpCode == OpCodes.Callvirt) &&
               method != null && method.DeclaringType.FullName == owner && method.Name == name;
    }
}

using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class MonoStringPinning
{
    private const string MonoOffset = "System.Int32 System.Runtime.CompilerServices.RuntimeHelpers::get_OffsetToStringData()";

    public static int Run(ModuleDefinition module, List<string> log, List<string> errors)
    {
        var getChars = new MethodReference("GetPinnableReference",
            new ByReferenceType(module.TypeSystem.Char), module.TypeSystem.String) { HasThis = true };
        var count = 0;
        foreach (var method in module.GetTypes().SelectMany(type => type.Methods).Where(method => method.HasBody))
        {
            foreach (var offset in method.Body.Instructions.Where(IsMonoOffset).ToArray())
            {
                var loadPointer = offset.Previous;
                var branch = loadPointer.Previous;
                var testPointer = branch.Previous;
                var initializePointer = testPointer.Previous;
                var toPointer = initializePointer.Previous;
                var loadString = toPointer.Previous;
                var add = offset.Next;
                var setPointer = add.Next;
                var pointer = Local(method.Body, loadPointer, false);
                var pinned = Local(method.Body, loadString, false);

                if (pointer == null || pinned == null
                    || pinned.VariableType.GetElementType().FullName != "System.String"
                    || toPointer.OpCode != OpCodes.Conv_U || add.OpCode != OpCodes.Add
                    || (branch.OpCode != OpCodes.Brfalse && branch.OpCode != OpCodes.Brfalse_S)
                    || branch.Operand != setPointer.Next
                    || Local(method.Body, testPointer, false) != pointer
                    || Local(method.Body, initializePointer, true) != pointer
                    || Local(method.Body, setPointer, true) != pointer)
                {
                    errors.Add(method.FullName + ": unrecognized Mono string pinning sequence");
                    continue;
                }

                // dn2cpp's UTF-16 buffer is separate from the managed string's object header.
                loadPointer.OpCode = OpCodes.Ldloc;
                loadPointer.Operand = pinned;
                offset.Operand = getChars;
                add.OpCode = OpCodes.Conv_U;
                log.Add("String pinning: " + method.FullName);
                count++;
            }
        }
        return count;
    }

    private static bool IsMonoOffset(Instruction instruction)
    {
        var method = instruction.Operand as MethodReference;
        return instruction.OpCode == OpCodes.Call && method != null && method.FullName == MonoOffset;
    }

    private static VariableDefinition Local(MethodBody body, Instruction instruction, bool store)
    {
        var code = instruction.OpCode.Code;
        if (store && (code == Code.Stloc || code == Code.Stloc_S)
            || !store && (code == Code.Ldloc || code == Code.Ldloc_S))
            return instruction.Operand as VariableDefinition;
        var first = store ? Code.Stloc_0 : Code.Ldloc_0;
        var last = store ? Code.Stloc_3 : Code.Ldloc_3;
        if (code < first || code > last)
            return null;
        var index = code - first;
        return index < body.Variables.Count ? body.Variables[index] : null;
    }
}

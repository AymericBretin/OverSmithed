using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class InputPointerIds
{
    private const string ToolkitAssembly = "UnityEngine.UIElementsModule";
    private const string PointerIdType = "UnityEngine.UIElements.PointerId";

    public static int Run(ModuleDefinition module, List<string> log, List<string> errors)
    {
        var toolkit = module.AssemblyReferences.SingleOrDefault(reference => reference.Name == ToolkitAssembly);
        if (toolkit == null)
            return 0;

        var reads = new List<Instruction>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var method in module.GetTypes().SelectMany(type => type.Methods).Where(method => method.HasBody))
        {
            foreach (var instruction in method.Body.Instructions)
            {
                var field = instruction.Operand as FieldReference;
                if (instruction.OpCode != OpCodes.Ldsfld || field == null ||
                    field.DeclaringType.FullName != PointerIdType || field.FieldType.FullName != "System.Int32")
                    continue;
                reads.Add(instruction);
                names.Add(field.Name);
            }
        }

        var path = Path.Combine(Path.GetDirectoryName(module.FileName), ToolkitAssembly + ".dll");
        Dictionary<string, int> constants;
        using (var ui = ModuleDefinition.ReadModule(path))
            constants = ReadConstants(ui.GetType(PointerIdType), names);
        if (reads.Count == 0 || constants == null)
        {
            errors.Add("Unable to derive Input System pointer IDs from the pinned Unity runtime.");
            return 0;
        }

        foreach (var instruction in reads)
        {
            var field = (FieldReference)instruction.Operand;
            instruction.OpCode = OpCodes.Ldc_I4;
            instruction.Operand = constants[field.Name];
        }
        module.AssemblyReferences.Remove(toolkit);
        log.Add("Inlined Unity pointer IDs in " + reads.Count + " Input System field reads.");
        return reads.Count;
    }

    private static Dictionary<string, int> ReadConstants(TypeDefinition type, HashSet<string> names)
    {
        var initializer = type.Methods.Single(method => method.IsConstructor && method.IsStatic);
        var values = new Dictionary<string, int>(StringComparer.Ordinal);
        var stack = new Stack<int>();
        foreach (var instruction in initializer.Body.Instructions)
        {
            var code = instruction.OpCode.Code;
            if (code >= Code.Ldc_I4_0 && code <= Code.Ldc_I4_8)
                stack.Push(code - Code.Ldc_I4_0);
            else if (code == Code.Ldc_I4_M1)
                stack.Push(-1);
            else if (code == Code.Ldc_I4_S)
                stack.Push((sbyte)instruction.Operand);
            else if (code == Code.Ldc_I4)
                stack.Push((int)instruction.Operand);
            else if (code == Code.Add)
                stack.Push(stack.Pop() + stack.Pop());
            else if (code == Code.Ldsfld || code == Code.Stsfld)
            {
                var field = (FieldDefinition)instruction.Operand;
                if (field.DeclaringType != type || !field.IsInitOnly || field.FieldType.FullName != "System.Int32")
                    return null;
                if (code == Code.Ldsfld)
                    stack.Push(values[field.Name]);
                else
                    values.Add(field.Name, stack.Pop());
            }
            else
                return null;

            if (stack.Count == 0 && names.All(values.ContainsKey))
                return values;
        }
        return null;
    }
}

using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class PlayerBodySpring
{
    public static int Run(ModuleDefinition module, List<string> log, List<string> errors)
    {
        var motion = module.GetType("OverSmithed.Players.PlayerBodyMotion");
        var method = motion.Methods.Single(candidate => candidate.Name == "LateUpdate");
        var body = method.Body;
        var markDashing = body.Instructions.Single(instruction => Stores(instruction, "_wasDashing"));
        var first = markDashing.Next;
        var spring = body.Instructions.SkipWhile(instruction => instruction != first)
            .TakeWhile(instruction => !Stores(instruction, "_squash")).ToArray();
        var stores = spring.Where(instruction => instruction.OpCode == OpCodes.Stfld).ToArray();
        var deltaLoads = spring.Where(instruction => instruction.OpCode == OpCodes.Ldloc_0).ToArray();
        var last = spring.Last().Next;
        if (last == null || stores.Length != 1 || !Stores(stores[0], "_squashSpeed") || deltaLoads.Length != 2 ||
            spring.Any(instruction => instruction.Operand is Instruction || instruction.Operand is Instruction[]) ||
            body.Variables[0].VariableType.MetadataType != MetadataType.Single)
        {
            errors.Add("PlayerBodyMotion.LateUpdate changed its original spring integration.");
            return 0;
        }

        var steps = new VariableDefinition(module.TypeSystem.Int32);
        var stepTime = new VariableDefinition(module.TypeSystem.Single);
        body.Variables.Add(steps);
        body.Variables.Add(stepTime);
        foreach (var loadDelta in deltaLoads)
        {
            loadDelta.OpCode = OpCodes.Ldloc;
            loadDelta.Operand = stepTime;
        }

        // At normal frame times the original spring runs once. Subdivide long
        // frames so only this integration is decoupled from slow rendering.
        var il = body.GetILProcessor();
        var check = Instruction.Create(OpCodes.Ldloc, stepTime);
        foreach (var instruction in new[]
        {
            Instruction.Create(OpCodes.Ldloc_0),
            Instruction.Create(OpCodes.Stloc, stepTime),
            Instruction.Create(OpCodes.Ldc_I4_1),
            Instruction.Create(OpCodes.Stloc, steps),
            check,
            Instruction.Create(OpCodes.Ldc_R4, 1f / 15f),
            Instruction.Create(OpCodes.Ble_Un, first),
            Instruction.Create(OpCodes.Ldloc, stepTime),
            Instruction.Create(OpCodes.Ldc_R4, .5f),
            Instruction.Create(OpCodes.Mul),
            Instruction.Create(OpCodes.Stloc, stepTime),
            Instruction.Create(OpCodes.Ldloc, steps),
            Instruction.Create(OpCodes.Ldc_I4_2),
            Instruction.Create(OpCodes.Mul),
            Instruction.Create(OpCodes.Stloc, steps),
            Instruction.Create(OpCodes.Br, check)
        })
            il.InsertBefore(first, instruction);

        foreach (var instruction in new[]
        {
            Instruction.Create(OpCodes.Ldloc, steps),
            Instruction.Create(OpCodes.Ldc_I4_1),
            Instruction.Create(OpCodes.Sub),
            Instruction.Create(OpCodes.Dup),
            Instruction.Create(OpCodes.Stloc, steps),
            Instruction.Create(OpCodes.Brtrue, first)
        })
        {
            il.InsertAfter(last, instruction);
            last = instruction;
        }
        log.Add("Kept the original player squash spring stable during long frames.");
        return 1;
    }

    private static bool Stores(Instruction instruction, string field)
    {
        var reference = instruction.Operand as FieldReference;
        return instruction.OpCode == OpCodes.Stfld && reference != null && reference.Name == field;
    }
}

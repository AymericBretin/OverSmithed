using System;
using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class VitaSyncContextTaskSchedulerPass
{
    private static readonly Dictionary<string, int> ExpectedSites = new Dictionary<string, int>
    {
        { "Unity.Services.Core", 1 },
        { "Unity.Services.Core.Internal", 1 },
        { "Unity.Services.Multiplayer", 4 },
        { "Unity.Services.QoS", 2 },
    };

    public static int Run(ModuleDefinition module, List<string> log, List<string> errors)
    {
        const string schedulerName = "System.Threading.Tasks.TaskScheduler";
        var sites = (from type in module.GetTypes()
                     from method in type.Methods
                     where method.HasBody
                     from instruction in method.Body.Instructions
                     where instruction.OpCode == OpCodes.Call
                     let target = instruction.Operand as MethodReference
                     where target != null && target.DeclaringType.FullName == schedulerName &&
                           target.Name == "FromCurrentSynchronizationContext" && !target.HasThis &&
                           target.Parameters.Count == 0 && target.ReturnType.FullName == schedulerName
                     select instruction).ToList();
        int expected;
        if (!ExpectedSites.TryGetValue(module.Assembly.Name.Name, out expected) || sites.Count != expected)
        {
            errors.Add("Unexpected Unity Services synchronization-context scheduler calls in " + module.Name + ": " + sites.Count);
            return 0;
        }

        const string companionName = "OverSmithed.VitaTransport";
        var companion = module.AssemblyReferences.SingleOrDefault(reference => reference.Name == companionName);
        if (companion == null)
        {
            companion = new AssemblyNameReference(companionName, new Version(0, 0, 0, 0));
            module.AssemblyReferences.Add(companion);
        }
        var scheduler = new TypeReference("Radical", "VitaSyncContextTaskScheduler", module, companion);
        var capture = new MethodReference("Capture", ((MethodReference)sites[0].Operand).ReturnType, scheduler);
        foreach (var site in sites) site.Operand = capture;
        log.Add("Keep Unity Services task scheduling on the original Unity synchronization context (" + sites.Count + " calls).");
        return sites.Count;
    }
}

using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class CollectionsDebugLayout
{
    public static int Run(ModuleDefinition module, List<string> log, List<string> errors)
    {
        var helper = module.GetType("Unity.Collections.CollectionHelper");
        var writeLayout = helper.Methods.SingleOrDefault(method => method.Name == "WriteLayout" && method.IsAssembly &&
            method.IsStatic && method.Parameters.Count == 1 && method.Parameters[0].ParameterType.FullName == "System.Type");
        if (writeLayout == null || !writeLayout.HasBody ||
            !writeLayout.CustomAttributes.Any(attribute => attribute.AttributeType.Name == "ExcludeFromBurstCompatTestingAttribute"))
        {
            errors.Add("The Collections layout diagnostic has changed.");
            return 0;
        }

        foreach (var method in module.GetTypes().SelectMany(type => type.Methods).Where(method => method.HasBody))
        {
            if (method.Body.Instructions.Select(instruction => instruction.Operand).OfType<MethodReference>()
                .Any(called => called.FullName == writeLayout.FullName))
            {
                errors.Add("The Collections layout diagnostic is referenced by " + method.FullName);
                return 0;
            }
        }

        helper.Methods.Remove(writeLayout);
        log.Add("Removed the unused Collections layout printer from the Vita build.");
        return 1;
    }
}

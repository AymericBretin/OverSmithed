using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class VitaUgsJsonPass
{
    public static int Run(ModuleDefinition module, List<string> log, List<string> issues)
    {
        var config = module.GetType("Unity.Services.Core.Configuration.SerializableProjectConfiguration");
        var entry = module.GetType("Unity.Services.Core.Configuration.ConfigurationEntry");
        var valuesField = config == null ? null : config.Fields.SingleOrDefault(field => field.Name == "Values");
        var values = valuesField == null ? null : valuesField.FieldType as ArrayType;
        if (entry == null || values == null || values.Rank != 1 || values.ElementType.FullName != entry.FullName)
        {
            issues.Add("The Unity Services project configuration does not have the expected ConfigurationEntry array.");
            return 0;
        }

        // Json.NET closes List<T> at runtime before allocating the destination array.
        // Preserve this method as an AOT root so that the closed constructor and interface dispatch are compiled.
        var list = new TypeReference("System.Collections.Generic", "List`1", module, module.TypeSystem.CoreLibrary);
        var closedList = new GenericInstanceType(list);
        closedList.GenericArguments.Add(entry);
        var constructor = new MethodReference(".ctor", module.TypeSystem.Void, closedList) { HasThis = true };
        var listInterface = new TypeReference("System.Collections", "IList", module, module.TypeSystem.CoreLibrary);
        var rootType = new TypeDefinition("Radical", "UgsJsonRoots",
            TypeAttributes.NotPublic | TypeAttributes.Abstract | TypeAttributes.Sealed, module.TypeSystem.Object);
        var rootMethod = new MethodDefinition("ProjectConfigurationValues",
            MethodAttributes.Assembly | MethodAttributes.Static | MethodAttributes.HideBySig, listInterface);
        module.Types.Add(rootType);
        rootType.Methods.Add(rootMethod);
        var il = rootMethod.Body.GetILProcessor();
        il.Emit(OpCodes.Newobj, constructor);
        il.Emit(OpCodes.Ret);
        log.Add("Rooted the closed JSON list for Unity Services project configuration.");
        return 1;
    }
}

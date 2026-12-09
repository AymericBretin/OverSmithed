using System;
using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class VitaControlHintCachePass
{
    public static int Run(ModuleDefinition module, List<string> log, List<string> errors)
    {
        var hints = module.GetType("OverSmithed.UI.ControlHints");
        var original = hints.Methods.Single(method => method.Name == "NameOfPath");
        var keyName = hints.Methods.Single(method => method.Name == "KeyName");
        var callSite = keyName.Body.Instructions.Single(instruction =>
        {
            var called = instruction.Operand as MethodReference;
            return instruction.OpCode == OpCodes.Call && called != null && called.FullName == original.FullName;
        });
        if (!original.IsStatic || original.Parameters.Count != 2 ||
            original.Parameters[0].ParameterType.MetadataType != MetadataType.String ||
            original.Parameters[1].ParameterType.FullName != "UnityEngine.InputSystem.InputDevice" ||
            original.ReturnType.MetadataType != MetadataType.String || hints.Methods.Any(method => method.IsConstructor))
        {
            errors.Add("ControlHints changed its original path display resolver.");
            return 0;
        }

        var deviceType = original.Parameters[1].ParameterType;
        var text = module.TypeSystem.String;
        var openFunc = new TypeReference("System", "Func`3", module, module.TypeSystem.CoreLibrary);
        var resolver = new GenericInstanceType(openFunc);
        resolver.GenericArguments.Add(text);
        resolver.GenericArguments.Add(deviceType);
        resolver.GenericArguments.Add(text);
        var newDelegate = new MethodReference(".ctor", module.TypeSystem.Void, resolver) { HasThis = true };
        newDelegate.Parameters.Add(new ParameterDefinition(module.TypeSystem.Object));
        newDelegate.Parameters.Add(new ParameterDefinition(module.TypeSystem.IntPtr));

        var inputAssembly = new AssemblyNameReference("OverSmithed.VitaInput", new Version(0, 0, 0, 0));
        module.AssemblyReferences.Add(inputAssembly);
        var cacheType = new TypeReference("Radical", "VitaControlHintCache", module, inputAssembly);
        var resolve = new MethodReference("Resolve", text, cacheType);
        resolve.Parameters.Add(new ParameterDefinition(text));
        resolve.Parameters.Add(new ParameterDefinition(deviceType));
        resolve.Parameters.Add(new ParameterDefinition(resolver));

        var resolverField = new FieldDefinition("VitaPathResolver",
            FieldAttributes.Private | FieldAttributes.Static | FieldAttributes.InitOnly, resolver);
        hints.Fields.Add(resolverField);
        var initialize = new MethodDefinition(".cctor",
            MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.HideBySig |
            MethodAttributes.SpecialName | MethodAttributes.RTSpecialName, module.TypeSystem.Void);
        hints.Methods.Add(initialize);
        var init = initialize.Body.GetILProcessor();
        init.Emit(OpCodes.Ldnull);
        init.Emit(OpCodes.Ldftn, original);
        init.Emit(OpCodes.Newobj, newDelegate);
        init.Emit(OpCodes.Stsfld, resolverField);
        init.Emit(OpCodes.Ret);

        var cache = new MethodDefinition("VitaNameOfPath",
            MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.HideBySig, text);
        cache.Parameters.Add(new ParameterDefinition(text));
        cache.Parameters.Add(new ParameterDefinition(deviceType));
        hints.Methods.Add(cache);
        var il = cache.Body.GetILProcessor();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Ldsfld, resolverField);
        il.Emit(OpCodes.Call, resolve);
        il.Emit(OpCodes.Ret);
        callSite.Operand = cache;
        log.Add("Memoized the original control path name; device and layout changes invalidate the cache.");
        return 1;
    }
}

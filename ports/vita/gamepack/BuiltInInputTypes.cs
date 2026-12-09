using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class BuiltInInputTypes
{
    private static readonly HashSet<string> CustomTypeRoots = new HashSet<string>(StringComparer.Ordinal)
    {
        "UnityEngine.InputSystem.InputProcessor",
        "UnityEngine.InputSystem.InputBindingComposite",
        "UnityEngine.InputSystem.IInputInteraction"
    };

    public static int Run(ModuleDefinition module, List<string> log, List<string> errors)
    {
        var manager = module.GetType("UnityEngine.InputSystem.InputManager");
        if (manager == null)
        {
            errors.Add("The Input System does not contain InputManager.");
            return 0;
        }
        var field = manager.Fields.SingleOrDefault(item => item.Name == "m_CustomTypesRegistered");
        var register = manager.Methods.SingleOrDefault(method => method.Name == "RegisterCustomTypes" && !method.HasParameters);
        if (field == null || register == null || !register.HasBody)
        {
            errors.Add("The Input System custom registration method has changed.");
            return 0;
        }

        var resolver = new DefaultAssemblyResolver();
        var directory = Path.GetDirectoryName(module.FileName);
        resolver.AddSearchDirectory(directory);
        var parameters = new ReaderParameters { AssemblyResolver = resolver };
        foreach (var filename in Directory.GetFiles(directory, "*.dll"))
        {
            if (Path.GetFileNameWithoutExtension(filename) == module.Assembly.Name.Name)
                continue;
            using (var dependency = ModuleDefinition.ReadModule(filename, parameters))
            {
                if (!dependency.AssemblyReferences.Any(reference => reference.Name == module.Assembly.Name.Name))
                    continue;
                foreach (var type in dependency.GetTypes().Where(type => type.IsClass && !type.IsAbstract && !type.HasGenericParameters))
                {
                    if (IsCustomInputType(type))
                        errors.Add("Input System custom registration required for " + type.FullName);
                }
            }
        }
        if (errors.Count > 0)
            return 0;

        // All script assemblies were inspected. The runtime still registers its own built-in types.
        register.Body = new MethodBody(register);
        var il = register.Body.GetILProcessor();
        var firstRegistration = Instruction.Create(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, field);
        il.Emit(OpCodes.Brfalse, firstRegistration);
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Ret);
        il.Append(firstRegistration);
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Stfld, field);
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Ret);
        log.Add("Uses only built-in Input System registration.");
        return 1;
    }

    private static bool IsCustomInputType(TypeDefinition type)
    {
        for (var current = type; current != null;)
        {
            if (CustomTypeRoots.Contains(current.FullName) ||
                current.Interfaces.Any(implementation => CustomTypeRoots.Contains(implementation.InterfaceType.FullName)))
                return true;
            if (current.BaseType == null || current.BaseType.FullName == "System.Object")
                return false;
            current = current.BaseType.Resolve();
        }
        return false;
    }
}

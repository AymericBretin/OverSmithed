using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class VitaKeyboardSupport
{
    public static int Run(ModuleDefinition module, List<string> log, List<string> errors)
    {
        var getter = module.GetType("UnityEngine.TouchScreenKeyboard").Methods.Single(method => method.Name == "get_isSupported");
        if (!VitaTmpKeyboardPolicy.UsesPlatform(getter))
        {
            errors.Add("TouchScreenKeyboard support property is no longer platform-gated.");
            return 0;
        }
        getter.Body = new MethodBody(getter);
        var il = getter.Body.GetILProcessor();
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Ret);
        log.Add("Enable TouchScreenKeyboard through Vita's native dialog.");
        return 1;
    }
}

internal static class VitaTmpKeyboardPolicy
{
    public static int Run(ModuleDefinition module, List<string> log, List<string> errors)
    {
        var input = module.GetType("TMPro.TMP_InputField");
        var pairs = new[] { new[] { "get_shouldHideSoftKeyboard", "m_HideSoftKeyboard" },
                            new[] { "get_shouldHideMobileInput", "m_HideMobileInput" } };
        foreach (var pair in pairs)
        {
            var getter = input.Methods.Single(method => method.Name == pair[0]);
            var field = input.Fields.Single(candidate => candidate.Name == pair[1]);
            if (!UsesPlatform(getter) || field.FieldType.FullName != "System.Boolean")
            {
                errors.Add("Original TMP keyboard policy changed: " + pair[0]);
                continue;
            }
            getter.Body = new MethodBody(getter);
            var il = getter.Body.GetILProcessor();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, field);
            il.Emit(OpCodes.Ret);
        }
        log.Add("Vita uses the original serialized TMP keyboard visibility preferences.");
        return pairs.Length;
    }

    internal static bool UsesPlatform(MethodDefinition method)
    {
        return method.HasBody && method.Body.Instructions.Select(instruction => instruction.Operand)
            .OfType<MethodReference>().Any(called => called.DeclaringType.FullName == "UnityEngine.Application" &&
                                                 called.Name == "get_platform");
    }
}

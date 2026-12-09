using System;
using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class VitaInputLayouts
{
    public static int Run(ModuleDefinition module, List<string> log, List<string> errors)
    {
        var support = module.GetType("UnityEngine.InputSystem.UI.UISupport");
        var initialize = support == null ? null :
            support.Methods.SingleOrDefault(method => method.Name == "Initialize" && !method.HasParameters);
        var json = initialize == null || !initialize.HasBody ? null :
            initialize.Body.Instructions.SingleOrDefault(instruction => instruction.OpCode == OpCodes.Ldstr);
        var layoutJson = json == null ? null : json.Operand as string;
        if (layoutJson == null || !layoutJson.Contains("\"VirtualMouse\"")
            || !layoutJson.Contains("\"Mouse\"") || !layoutJson.Contains("\"extend\""))
        {
            errors.Add("Input System virtual mouse layout no longer matches the original Mouse alias.");
            return 0;
        }

        var inputSystem = module.GetType("UnityEngine.InputSystem.InputSystem");
        var layout = module.GetType("UnityEngine.InputSystem.Layouts.InputControlLayout");
        var builder = layout.NestedTypes.Single(type => type.Name == "Builder");
        var mouse = module.GetType("UnityEngine.InputSystem.Mouse");
        var register = inputSystem.Methods.Single(method =>
            method.Name == "RegisterLayoutBuilder" && method.Parameters.Count == 4);
        var create = builder.Methods.Single(method => method.IsConstructor && !method.HasParameters);
        var withName = builder.Methods.Single(method => method.Name == "WithName");
        var withType = new GenericInstanceMethod(builder.Methods.Single(method => method.Name == "WithType"));
        withType.GenericArguments.Add(mouse);
        var extend = builder.Methods.Single(method => method.Name == "Extend");
        var build = builder.Methods.Single(method => method.Name == "Build" && !method.HasParameters);
        var buildMouse = new MethodDefinition("BuildVitaVirtualMouseLayout", MethodAttributes.Private |
            MethodAttributes.Static | MethodAttributes.HideBySig, layout);
        support.Methods.Add(buildMouse);
        var il = buildMouse.Body.GetILProcessor();
        il.Emit(OpCodes.Newobj, create);
        il.Emit(OpCodes.Ldstr, "VirtualMouse");
        il.Emit(OpCodes.Callvirt, withName);
        il.Emit(OpCodes.Callvirt, withType);
        il.Emit(OpCodes.Ldstr, "Mouse");
        il.Emit(OpCodes.Callvirt, extend);
        il.Emit(OpCodes.Callvirt, build);
        il.Emit(OpCodes.Ret);

        var closure = new MethodReference(".ctor", module.TypeSystem.Void, register.Parameters[0].ParameterType)
        {
            HasThis = true
        };
        closure.Parameters.Add(new ParameterDefinition(module.TypeSystem.Object));
        closure.Parameters.Add(new ParameterDefinition(module.TypeSystem.IntPtr));

        // The original JSON layout has no custom controls, size, format, or matcher. The
        // package's builder preserves its name and inherits all controls from Mouse.
        initialize.Body = new MethodBody(initialize) { InitLocals = true };
        var matcher = new VariableDefinition(register.Parameters[3].ParameterType);
        initialize.Body.Variables.Add(matcher);
        il = initialize.Body.GetILProcessor();
        il.Emit(OpCodes.Ldnull);
        il.Emit(OpCodes.Ldftn, buildMouse);
        il.Emit(OpCodes.Newobj, closure);
        il.Emit(OpCodes.Ldstr, "VirtualMouse");
        il.Emit(OpCodes.Ldstr, "Mouse");
        il.Emit(OpCodes.Ldloca, matcher);
        il.Emit(OpCodes.Initobj, matcher.VariableType);
        il.Emit(OpCodes.Ldloc, matcher);
        il.Emit(OpCodes.Call, register);
        il.Emit(OpCodes.Ret);
        log.Add("Registers the original VirtualMouse alias through InputControlLayout.Builder.");
        return 1;
    }
}

using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;

internal static class VitaPackedLayouts
{
    public static int Run(ModuleDefinition module, List<string> log, List<string> errors)
    {
        if (module.Assembly.Name.Name == "Unity.Networking.Transport")
            return SetLayout(module, log, errors, "Unity.Networking.Transport.IPCManager/IPCData",
                -1, "length", 2, MetadataType.Int32, 1480, 2);

        // Sizes and field offsets match the pinned build in Unity's bundled Mono. C++
        // must cap alignment to hold those sizes without moving explicit-layout fields.
        const string input = "UnityEngine.InputSystem.";
        return SetLayout(module, log, errors, input + "InputActionState/TriggerState",
                   56, "frameCompleted", 64, MetadataType.Int32, 68, 4)
             + SetLayout(module, log, errors, input + "Switch.LowLevel.SwitchProControllerHIDInputState",
                   7, "buttons1", 4, MetadataType.UInt16, 7, 1)
             + SetLayout(module, log, errors, input + "Utilities.PrimitiveValue",
                   -1, "m_LongValue", 4, MetadataType.Int64, 16, 4)
             + SetLayout(module, log, errors, input + "DualShock.LowLevel.DualSenseHIDBluetoothOutputReport",
                   86, "crc32", 82, MetadataType.UInt32, 86, 1)
             + SetLayout(module, log, errors, input + "LowLevel.ActionEvent",
                   37, "m_StartTime", 28, MetadataType.Double, 37, 1)
             + SetLayout(module, log, errors, input + "Switch.SwitchProControllerHID/SwitchMagicOutputHIDBluetooth",
                   57, "report", 8, MetadataType.ValueType, 57, 1)
             + SetLayout(module, log, errors, input + "LowLevel.EnableIMECompositionCommand",
                   9, "m_ImeEnabled", 8, MetadataType.Byte, 9, 1)
             + SetLayout(module, log, errors, input + "LowLevel.QueryCanRunInBackground",
                   9, "canRunInBackground", 8, MetadataType.Boolean, 9, 1)
             + SetLayout(module, log, errors, input + "LowLevel.QueryEnabledStateCommand",
                   9, "isEnabled", 8, MetadataType.Boolean, 9, 1)
             + SetLayout(module, log, errors, input + "LowLevel.MouseState",
                   30, "clickCount", 28, MetadataType.UInt16, 30, 2);
    }

    private static int SetLayout(ModuleDefinition module, List<string> log, List<string> errors, string typeName,
        int originalSize, string fieldName, int offset, MetadataType fieldType, int size, short packing)
    {
        var type = module.GetType(typeName);
        if (type == null || !type.IsExplicitLayout || type.ClassSize != originalSize || type.PackingSize > 0 ||
            !type.Fields.Any(field => field.Name == fieldName && field.Offset == offset && field.FieldType.MetadataType == fieldType))
        {
            errors.Add("The explicit layout of " + typeName + " has changed.");
            return 0;
        }

        type.ClassSize = size;
        type.PackingSize = packing;
        log.Add("Preserved the " + size + "-byte managed size and explicit offsets of " + typeName + ".");
        return 1;
    }
}

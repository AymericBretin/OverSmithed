using System;
using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class VitaRelayTransportPass
{
    public static int Run(ModuleDefinition module, List<string> log, List<string> issues)
    {
        if (module.Assembly.Name.Name == "Unity.Networking.Transport")
            return RouteRelayResolver(module, log, issues);
        if (module.Assembly.Name.Name == "Unity.Services.Multiplayer")
            return SelectLobbyPolling(module, log, issues);

        var transport = module.GetType("Unity.Netcode.Transports.UTP.UnityTransport");
        if (transport == null)
        {
            issues.Add("UnityTransport not found in the original Netcode DLL.");
            return 0;
        }

        var client = Find(transport, "StartClient", 0);
        var host = Find(transport, "StartServer", 0);
        var destroy = Find(transport, "OnDestroy", 0);
        var send = Find(transport, "Send", 3);
        var poll = Find(transport, "PollEvent", 3);
        var id = Find(transport, "get_ServerClientId", 0);
        var disconnect = Find(transport, "DisconnectLocalClient", 0);
        var shutdown = Find(transport, "Shutdown", 0);
        var relay = transport.Fields.FirstOrDefault(field => field.Name == "m_RelayServerData");
        var protocol = transport.Fields.FirstOrDefault(field => field.Name == "m_ProtocolType");
        var connection = transport.Fields.FirstOrDefault(field => field.Name == "ConnectionData");
        var connectionType = transport.NestedTypes.FirstOrDefault(type => type.Name == "ConnectionAddressData");
        var address = connectionType == null ? null : connectionType.Fields.FirstOrDefault(field => field.Name == "Address");
        var listen = connectionType == null ? null : connectionType.Fields.FirstOrDefault(field => field.Name == "ServerListenAddress");
        var port = connectionType == null ? null : connectionType.Fields.FirstOrDefault(field => field.Name == "Port");
        var protocolType = transport.NestedTypes.FirstOrDefault(type => type.Name == "ProtocolType");
        var relayValue = protocolType == null ? null : protocolType.Fields.FirstOrDefault(field => field.Name == "RelayUnityTransport");
        var directValue = protocolType == null ? null : protocolType.Fields.FirstOrDefault(field => field.Name == "UnityTransport");
        if (client == null || host == null || destroy == null || send == null || poll == null || id == null ||
            disconnect == null || shutdown == null || relay == null || protocol == null || relayValue == null ||
            !relayValue.HasConstant || directValue == null || !directValue.HasConstant || connection == null ||
            address == null || listen == null || port == null || connection.FieldType.FullName != connectionType.FullName ||
            address.FieldType.FullName != "System.String" || listen.FieldType.FullName != "System.String" ||
            port.FieldType.FullName != "System.UInt16" || client.ReturnType.FullName != "System.Boolean" ||
            host.ReturnType.FullName != "System.Boolean" || send.Parameters[2].ParameterType.FullName != "Unity.Netcode.NetworkDelivery" ||
            poll.ReturnType.FullName != "Unity.Netcode.NetworkEvent" || id.ReturnType.FullName != "System.UInt64")
        {
            issues.Add("UnityTransport does not match the expected NGO 2.13.3 transport API.");
            return 0;
        }

        var shim = TransportShim(module);
        var active = Reference(shim, "get_IsActive", module.TypeSystem.Boolean);
        var newClient = Reference(shim, "StartClient", module.TypeSystem.Boolean, relay.FieldType);
        var newSend = Reference(shim, "Send", module.TypeSystem.Void,
            send.Parameters[0].ParameterType, send.Parameters[1].ParameterType, module.TypeSystem.Int32);
        var newPoll = Reference(shim, "PollEvent", module.TypeSystem.Int32,
            poll.Parameters[0].ParameterType, poll.Parameters[1].ParameterType, poll.Parameters[2].ParameterType);
        var newDisconnect = Reference(shim, "DisconnectClient", module.TypeSystem.Void);
        var newShutdown = Reference(shim, "Close", module.TypeSystem.Void);
        var engine = module.AssemblyReferences.FirstOrDefault(reference => reference.Name == "UnityEngine.CoreModule");
        if (engine == null)
        {
            issues.Add("UnityTransport has no UnityEngine.CoreModule reference.");
            return 0;
        }
        var owner = new TypeReference("UnityEngine", "Object", module, engine);
        var loopbackCheck = Reference(shim, "IsLoopbackHost", module.TypeSystem.Boolean,
            module.TypeSystem.String, module.TypeSystem.String);
        var startLocal = Reference(shim, "StartLocal", module.TypeSystem.Boolean, owner, module.TypeSystem.UInt16);
        var closeLocal = Reference(shim, "CloseLocal", module.TypeSystem.Void, owner);

        Insert(client,
            Instruction.Create(OpCodes.Ldarg_0),
            Instruction.Create(OpCodes.Ldfld, protocol),
            Instruction.Create(OpCodes.Ldc_I4, Convert.ToInt32(relayValue.Constant)),
            Instruction.Create(OpCodes.Bne_Un, client.Body.Instructions[0]),
            Instruction.Create(OpCodes.Ldarg_0),
            Instruction.Create(OpCodes.Ldfld, relay),
            Instruction.Create(OpCodes.Call, newClient),
            Instruction.Create(OpCodes.Ret));
        Insert(host,
            Instruction.Create(OpCodes.Ldarg_0),
            Instruction.Create(OpCodes.Ldfld, protocol),
            Instruction.Create(OpCodes.Ldc_I4, Convert.ToInt32(directValue.Constant)),
            Instruction.Create(OpCodes.Bne_Un, host.Body.Instructions[0]),
            Instruction.Create(OpCodes.Ldarg_0),
            Instruction.Create(OpCodes.Ldflda, connection),
            Instruction.Create(OpCodes.Ldfld, address),
            Instruction.Create(OpCodes.Ldarg_0),
            Instruction.Create(OpCodes.Ldflda, connection),
            Instruction.Create(OpCodes.Ldfld, listen),
            Instruction.Create(OpCodes.Call, loopbackCheck),
            Instruction.Create(OpCodes.Brfalse, host.Body.Instructions[0]),
            Instruction.Create(OpCodes.Ldarg_0),
            Instruction.Create(OpCodes.Ldarg_0),
            Instruction.Create(OpCodes.Ldflda, connection),
            Instruction.Create(OpCodes.Ldfld, port),
            Instruction.Create(OpCodes.Call, startLocal),
            Instruction.Create(OpCodes.Ret));
        GuardedCall(send, active, newSend, 3);
        GuardedCall(poll, active, newPoll, 3);
        GuardedCall(disconnect, active, newDisconnect, 0);
        GuardedCall(shutdown, active, newShutdown, 0);
        Insert(shutdown, Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Call, closeLocal));
        Insert(destroy, Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Call, closeLocal));
        Insert(id,
            Instruction.Create(OpCodes.Call, active),
            Instruction.Create(OpCodes.Brfalse, id.Body.Instructions[0]),
            Instruction.Create(OpCodes.Ldc_I8, 1L),
            Instruction.Create(OpCodes.Ret));
        log.Add("Routed Vita Relay client data and the original local host's loopback bind.");
        return 8;
    }

    private static int RouteRelayResolver(ModuleDefinition module, List<string> log, List<string> issues)
    {
        var relay = module.GetType("Unity.Networking.Transport.Relay.RelayServerData");
        var resolve = relay == null ? null : Find(relay, "HostToEndpoint", 2);
        if (resolve == null || !resolve.IsStatic || resolve.ReturnType.FullName != "Unity.Networking.Transport.NetworkEndpoint" ||
            resolve.Parameters[0].ParameterType.FullName != "System.String" ||
            resolve.Parameters[1].ParameterType.FullName != "System.UInt16")
        {
            issues.Add("RelayServerData does not match the expected endpoint resolver API.");
            return 0;
        }
        var target = Reference(TransportShim(module), "ResolveEndpoint", resolve.ReturnType,
            resolve.Parameters[0].ParameterType, resolve.Parameters[1].ParameterType);
        resolve.Body = new MethodBody(resolve);
        var il = resolve.Body.GetILProcessor();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Call, target);
        il.Emit(OpCodes.Ret);
        log.Add("Selected Vita IPv4 DNS for the Relay endpoint.");
        return 1;
    }

    private static int SelectLobbyPolling(ModuleDefinition module, List<string> log, List<string> issues)
    {
        var initializer = module.GetType("Unity.Services.Multiplayer.MultiplayerInitializer");
        var initialize = initializer == null ? null : Find(initializer, "InitializeServices", 2);
        var lobbyBuilder = initialize == null ? null : initialize.Body.Instructions.SingleOrDefault(instruction =>
        {
            var target = instruction.Operand as MethodReference;
            return instruction.OpCode == OpCodes.Newobj && target != null &&
                target.DeclaringType.FullName == "Unity.Services.Multiplayer.LobbyBuilder" &&
                target.Parameters.Count == 7 && target.Parameters[6].ParameterType.FullName == "System.Boolean";
        });
        if (lobbyBuilder == null || lobbyBuilder.Previous.OpCode != OpCodes.Ldc_I4_0)
        {
            issues.Add("MultiplayerInitializer does not match the expected lobby polling selector.");
            return 0;
        }
        lobbyBuilder.Previous.OpCode = OpCodes.Ldc_I4_1;
        log.Add("Selected the original Multiplayer SDK HTTPS lobby polling option.");
        return 1;
    }

    private static TypeReference TransportShim(ModuleDefinition module)
    {
        var companion = new AssemblyNameReference("OverSmithed.VitaTransport", new Version(0, 0, 0, 0));
        module.AssemblyReferences.Add(companion);
        return new TypeReference("Radical", "VitaUnityTransport", module, companion);
    }

    private static MethodDefinition Find(TypeDefinition type, string name, int parameters)
    {
        return type.Methods.SingleOrDefault(method => method.Name == name && method.HasBody && method.Parameters.Count == parameters);
    }

    private static MethodReference Reference(TypeReference type, string name, TypeReference result, params TypeReference[] parameters)
    {
        var method = new MethodReference(name, result, type);
        foreach (var parameter in parameters)
            method.Parameters.Add(new ParameterDefinition(parameter));
        return method;
    }

    private static void GuardedCall(MethodDefinition method, MethodReference active, MethodReference replacement, int arguments)
    {
        var body = new List<Instruction>
        {
            Instruction.Create(OpCodes.Call, active),
            Instruction.Create(OpCodes.Brfalse, method.Body.Instructions[0])
        };
        for (var index = 0; index < arguments; ++index)
            body.Add(Instruction.Create(OpCodes.Ldarg, method.Parameters[index]));
        body.Add(Instruction.Create(OpCodes.Call, replacement));
        body.Add(Instruction.Create(OpCodes.Ret));
        Insert(method, body.ToArray());
    }

    private static void Insert(MethodDefinition method, params Instruction[] instructions)
    {
        var first = method.Body.Instructions[0];
        var il = method.Body.GetILProcessor();
        foreach (var instruction in instructions)
            il.InsertBefore(first, instruction);
    }
}

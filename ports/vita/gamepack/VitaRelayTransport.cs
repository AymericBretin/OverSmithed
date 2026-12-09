using System;
using System.Runtime.CompilerServices;
using Unity.Collections;
using Unity.Networking.Transport;
using Unity.Networking.Transport.Relay;
using UnityEngine;

namespace Radical
{
    internal static class RelayTransport
    {
        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern bool ResolveIpv4(string host, out uint address);

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern bool OpenLoopback(ushort port);

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern void CloseLoopback();

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern bool Start(string host, int port, int nonce, byte[] key, byte[] identity,
            byte[] connection, byte[] hostConnection);

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern bool Send(byte[] payload, int offset, int count, int delivery);

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern int Poll(byte[] payload, out int count);

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern void Close();
    }

    public static class VitaUnityTransport
    {
        private const int EventData = 0;
        private const int EventConnect = 1;
        private const int EventDisconnect = 2;
        private const int EventTransportFailure = 3;
        private const int EventNothing = 4;

        private static byte[] _buffer;
        private static bool _failed;
        private static bool _disconnectQueued;
        private static UnityEngine.Object _loopbackOwner;

        public static bool IsActive { get; private set; }

        public static bool IsLoopbackHost(string address, string listenAddress)
        {
            return address == "127.0.0.1" && listenAddress == "127.0.0.1";
        }

        public static bool StartLocal(UnityEngine.Object owner, ushort port)
        {
            if (IsActive || !ReferenceEquals(_loopbackOwner, null) || !RelayTransport.OpenLoopback(port))
                return false;
            // NGO handles the local host and its player in-process. The socket only reserves this port.
            _loopbackOwner = owner;
            return true;
        }

        public static void CloseLocal(UnityEngine.Object owner)
        {
            if (!ReferenceEquals(_loopbackOwner, owner))
                return;
            RelayTransport.CloseLoopback();
            _loopbackOwner = null;
        }

        public static NetworkEndpoint ResolveEndpoint(string host, ushort port)
        {
            uint address;
            if (!RelayTransport.ResolveIpv4(host, out address))
                return default(NetworkEndpoint);

            var bytes = new NativeArray<byte>(4, Allocator.Temp);
            try
            {
                for (var i = 0; i < bytes.Length; i++)
                    bytes[i] = (byte)(address >> (i * 8));
                var endpoint = default(NetworkEndpoint);
                endpoint.SetRawAddressBytes(bytes);
                endpoint.Port = port;
                return endpoint;
            }
            finally
            {
                bytes.Dispose();
            }
        }

        public static unsafe bool StartClient(RelayServerData server)
        {
            if (IsActive || !ReferenceEquals(_loopbackOwner, null) || server.IsSecure == 0 || server.IsWebSocket != 0)
                return false;
            var key = server.HMACKey;
            var identity = server.AllocationId;
            var connection = server.ConnectionData;
            var hostConnection = server.HostConnectionData;
            var host = server.Endpoint.ToFixedStringNoPort().ToString();
            if (host.Length > 2 && host[0] == '[' && host[host.Length - 1] == ']')
                host = host.Substring(1, host.Length - 2);
            IsActive = RelayTransport.Start(host, server.Endpoint.Port, server.Nonce,
                Copy(key.Value, RelayHMACKey.k_Length), Copy(identity.Value, RelayAllocationId.k_Length),
                Copy(connection.Value, RelayConnectionData.k_Length), Copy(hostConnection.Value, RelayConnectionData.k_Length));
            if (IsActive)
                _buffer = new byte[256 * 1024];
            _failed = false;
            _disconnectQueued = false;
            return IsActive;
        }

        private static unsafe byte[] Copy(byte* source, int count)
        {
            var output = new byte[count];
            for (var index = 0; index < count; ++index)
                output[index] = source[index];
            return output;
        }

        public static void Send(ulong clientId, ArraySegment<byte> payload, int delivery)
        {
            if (clientId != 1 || _failed || _disconnectQueued || payload.Count == 0)
                return;
            if (!RelayTransport.Send(payload.Array, payload.Offset, payload.Count, delivery) && delivery >= 2)
            {
                RelayTransport.Close();
                _failed = true;
            }
        }

        public static int PollEvent(out ulong clientId, out ArraySegment<byte> payload, out float receiveTime)
        {
            clientId = 1;
            payload = default(ArraySegment<byte>);
            receiveTime = Time.realtimeSinceStartup;
            if (_disconnectQueued)
            {
                _disconnectQueued = false;
                return EventDisconnect;
            }
            if (_failed)
            {
                _failed = false;
                return EventTransportFailure;
            }
            int count;
            switch (RelayTransport.Poll(_buffer, out count))
            {
                case 1:
                    return EventConnect;
                case 2:
                    var packet = new byte[count];
                    Array.Copy(_buffer, packet, count);
                    payload = new ArraySegment<byte>(packet);
                    return EventData;
                case 3:
                    return EventDisconnect;
                case 4:
                case 5:
                    return EventTransportFailure;
                default:
                    return EventNothing;
            }
        }

        public static void DisconnectClient()
        {
            RelayTransport.Close();
            _disconnectQueued = true;
        }

        public static void Close()
        {
            RelayTransport.Close();
            _buffer = null;
            IsActive = false;
            _failed = false;
            _disconnectQueued = false;
        }
    }
}

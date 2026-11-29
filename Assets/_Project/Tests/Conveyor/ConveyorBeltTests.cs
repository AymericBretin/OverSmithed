#if UNITY_EDITOR
using System;
using System.Collections;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using NUnit.Framework;
using OverSmithed.Counters;
using OverSmithed.Interaction;
using OverSmithed.Items;
using OverSmithed.Networking;
using OverSmithed.Players;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OverSmithed.Tests
{
    public class ConveyorBeltTests
    {
        private const string Prefabs = "Assets/_Project/Prefabs/";
        private NetworkManager _host;
        private NetworkManager _client;
        private GameObject _beltPrefab;
        private GameObject _playerPrefab;
        private NetworkItem _itemPrefab;
        private ItemDefinition _wood;
        private Scene _previousScene;
        private Scene _testScene;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _previousScene = SceneManager.GetActiveScene();
            _testScene = SceneManager.CreateScene("Conveyor integration test");
            SceneManager.SetActiveScene(_testScene);
            _beltPrefab = Load<GameObject>(Prefabs + "Graybox/ConveyorBelt_Graybox.prefab");
            _playerPrefab = Load<GameObject>(Prefabs + "NetworkPlayer.prefab");
            _itemPrefab = Load<GameObject>(Prefabs + "NetworkItem.prefab").GetComponent<NetworkItem>();
            _wood = Load<ItemDefinition>("Assets/_Project/Settings/Items/Item_Wood.asset");

            ushort port;
            using (var socket = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
            {
                port = (ushort)((IPEndPoint)socket.Client.LocalEndPoint).Port;
            }
            _host = CreatePeer("Conveyor host", port);
            _host.SetSingleton();
            Assert.That(_host.StartHost(), Is.True);
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_client != null)
            {
                _client.Shutdown();
                yield return Until(() => !_client.IsListening, "client shutdown");
                Object.Destroy(_client.gameObject);
            }

            if (_host != null)
            {
                _host.Shutdown();
                yield return Until(() => !_host.IsListening, "host shutdown");
                Object.Destroy(_host.gameObject);
            }
            yield return null;
            if (_previousScene.IsValid() && _previousScene.isLoaded)
            {
                SceneManager.SetActiveScene(_previousScene);
            }
            if (_testScene.IsValid() && _testScene.isLoaded)
            {
                yield return SceneManager.UnloadSceneAsync(_testScene);
            }
        }

        [UnityTest]
        public IEnumerator KeepsOneItemAndStopsItAtTheEnd()
        {
            var belt = SpawnBelt();
            var start = belt.ItemPoint.position;
            var end = Exit(belt);
            var item = NetworkItem.Create(_itemPrefab, _wood, start, Quaternion.identity);
            var other = NetworkItem.Create(_itemPrefab, _wood, start + Vector3.right * 5, Quaternion.identity);
            Assert.That(belt.TryPlace(item), Is.True);
            Assert.That(belt.TryPlace(other), Is.False, "An occupied belt must not swallow another item.");
            Assert.That(item.HasPhysics, Is.False);
            Assert.That(Vector3.Distance(item.transform.position, start), Is.LessThan(0.0001f));

            yield return Until(() => Vector3.Distance(item.transform.position, end) < 0.001f, "arrival at the end");
            yield return new WaitForSeconds(0.15f);
            Assert.That(Vector3.Distance(item.transform.position, end), Is.LessThan(0.001f));
            Assert.That(belt.Item, Is.SameAs(item));
            item.NetworkObject.Despawn();
            Assert.That(belt.IsEmpty, Is.True);
            Assert.That(belt.TryPlace(other), Is.True, "Despawn must free the belt.");
        }

        [UnityTest]
        public IEnumerator ClientSeesMovementAndCanPickUpTheSameItemDuringTravel()
        {
            var port = _host.GetComponent<UnityTransport>().ConnectionData.Port;
            _client = CreatePeer("Conveyor client", port);
            Assert.That(_client.StartClient(), Is.True);
            yield return Until(() => _client.IsConnectedClient, "loopback client connection");

            var belt = SpawnBelt();
            var start = belt.ItemPoint.position;
            var end = Exit(belt);
            var axis = (end - start).normalized;
            var length = Vector3.Distance(start, end);
            var hostHands = SpawnPlayer(_host.LocalClientId, 1, new Vector3(-0.85f, 0, 0));
            var serverRemoteHands = SpawnPlayer(_client.LocalClientId, 2, new Vector3(0.85f, 0, 0));
            var item = NetworkItem.Create(_itemPrefab, _wood, start, Quaternion.identity);
            Assert.That(item, Is.Not.Null);
            Assert.That(belt.TryPlace(item), Is.True);

            yield return Until(() => IsOnClient(belt) && IsOnClient(serverRemoteHands) && IsOnClient(item),
                "belt, player and item replication");
            var clientBelt = OnClient<ConveyorBelt>(belt);
            var clientHands = OnClient<PlayerHands>(serverRemoteHands);
            var clientItem = OnClient<NetworkItem>(item);
            Assert.That(clientBelt.IsServer, Is.False);
            Assert.That(clientHands.IsOwner, Is.True);
            var target = clientBelt.GetComponent<Interactable>();
            yield return Until(() =>
            {
                var distance = Vector3.Dot(clientItem.transform.position - start, axis);
                return clientBelt.Item == clientItem && distance > 0.33f && distance < length - 0.33f;
            }, "client seeing the same item travel on the belt");
            Assert.That(Vector3.Distance(clientItem.transform.position, item.transform.position), Is.LessThan(0.35f));
            Assert.That(target.ClosestPoint(Vector3.zero), Is.EqualTo(clientItem.transform.position));

            InteractAsOwner(clientHands, clientBelt);
            yield return Until(() => clientHands.HeldItem == clientItem && clientBelt.IsEmpty, "remote pickup RPC");
            Assert.That(serverRemoteHands.HeldItem, Is.SameAs(item));
            Assert.That(belt.IsEmpty, Is.True);
            Assert.That(item.transform.parent, Is.EqualTo(serverRemoteHands.transform));

            InteractAsOwner(clientHands, clientBelt);
            yield return Until(() => clientBelt.Item == clientItem && clientHands.HeldItem == null, "remote put-down RPC");
            yield return Until(() => Vector3.Distance(item.transform.position, end) < 0.001f
                && Vector3.Distance(clientItem.transform.position, end) < 0.08f, "host and client seeing end stop",
                () => $"Host {item.transform.position}, client {clientItem.transform.position}, end {end}; " +
                    $"host parent={item.transform.parent}, client parent={clientItem.transform.parent}; " +
                    $"host belt item={belt.Item}, client belt item={clientBelt.Item}");
            // Both ask for the same belt in one frame. At most one set of hands can get the item.
            InteractAsOwner(hostHands, belt);
            InteractAsOwner(clientHands, clientBelt);
            yield return Until(() => OnClient<PlayerHands>(hostHands).HeldItem == clientItem && clientBelt.IsEmpty,
                "seeing the contested pickup on the client");
            yield return new WaitForSeconds(0.2f);
            Assert.That(hostHands.HeldItem, Is.SameAs(item));
            Assert.That(serverRemoteHands.HeldItem, Is.Null);
            Assert.That(clientHands.HeldItem, Is.Null);
            Assert.That(belt.IsEmpty, Is.True);
        }

        [UnityTest]
        public IEnumerator LandsAlongTheTrackAndRespectsTheInspectorSpeed()
        {
            var belt = SpawnBelt();
            var start = belt.ItemPoint.position;
            var end = Exit(belt);
            var middle = Vector3.Lerp(start, end, 0.53f);
            var speed = typeof(ConveyorBelt).GetField("_speed", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(speed, Is.Not.Null);
            speed.SetValue(belt, 0f);
            var item = NetworkItem.Create(_itemPrefab, _wood, middle + Vector3.up * 0.5f, Quaternion.identity);
            Assert.That(item, Is.Not.Null);
            item.StartPhysics(Vector3.zero);
            yield return Until(() => belt.Item == item, "dropped item landing on the belt");
            yield return new WaitForSeconds(0.15f);
            Assert.That(Vector3.Distance(item.transform.position, middle), Is.LessThan(0.02f));
            Assert.That(item.HasPhysics, Is.False);
            speed.SetValue(belt, 2f);
            yield return Until(() => Vector3.Distance(item.transform.position, end) < 0.001f,
                "an item advancing after the speed is raised");
        }

        private NetworkManager CreatePeer(string name, ushort port)
        {
            var go = new GameObject(name);
            var transport = go.AddComponent<UnityTransport>();
            transport.SetConnectionData("127.0.0.1", port, "127.0.0.1");
            var manager = go.AddComponent<NetworkManager>();
            manager.NetworkConfig = new NetworkConfig { NetworkTransport = transport, EnableSceneManagement = false };
            manager.AddNetworkPrefab(_beltPrefab);
            manager.AddNetworkPrefab(_playerPrefab);
            manager.AddNetworkPrefab(_itemPrefab.gameObject);
            return manager;
        }

        private ConveyorBelt SpawnBelt()
        {
            var belt = Object.Instantiate(_beltPrefab).GetComponent<ConveyorBelt>();
            belt.NetworkObject.Spawn();
            return belt;
        }

        private PlayerHands SpawnPlayer(ulong owner, byte number, Vector3 at)
        {
            var player = Object.Instantiate(_playerPrefab, at, Quaternion.identity).GetComponent<NetworkPlayer>();
            player.Setup(new RosterEntry { ClientId = owner, PlayerNumber = number }, canMove: true);
            player.NetworkObject.SpawnWithOwnership(owner);
            return player.GetComponent<PlayerHands>();
        }

        // Invoke the NGO-generated owner RPC send path without requiring a keyboard or local input slots.
        private static void InteractAsOwner(PlayerHands hands, ConveyorBelt belt)
        {
            var rpc = typeof(PlayerHands).GetMethod("InteractRpc", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(rpc, Is.Not.Null);
            rpc.Invoke(hands, new object[] { new NetworkObjectReference(belt.NetworkObject) });
        }

        private bool IsOnClient(NetworkBehaviour value) =>
            _client.SpawnManager.SpawnedObjects.ContainsKey(value.NetworkObjectId);

        private T OnClient<T>(NetworkBehaviour value) =>
            _client.SpawnManager.SpawnedObjects[value.NetworkObjectId].GetComponent<T>();

        private static Vector3 Exit(ConveyorBelt belt) => belt.transform.Find("EndPoint").position;

        private static T Load<T>(string path) where T : Object
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            Assert.That(asset, Is.Not.Null, path);
            return asset;
        }

        private static IEnumerator Until(Func<bool> predicate, string description, Func<string> details = null)
        {
            var deadline = Time.realtimeSinceStartup + 8f;
            while (!predicate() && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }
            Assert.That(predicate(), Is.True, "Timed out: " + description + (details == null ? "" : " | " + details()));
        }
    }
}
#endif

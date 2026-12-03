#if UNITY_EDITOR
using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using OverSmithed.Crafting;
using OverSmithed.Interaction;
using OverSmithed.Items;
using OverSmithed.Networking;
using OverSmithed.Players;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OverSmithed.Tests
{
    // Real NGO host + UDP client, using the shipping prefabs and their RPCs, variables and visuals.
    public class WaterBucketTests
    {
        private NetworkManager _host, _client, _lateClient;
        private GameObject[] _prefabs;
        private StationOverheat _fire;
        private PlayerWork _work;
        private NetworkItem _bucket;
        private InputSettings.BackgroundBehavior _previousBackgroundBehavior;
        private InputSettings.EditorInputBehaviorInPlayMode _previousEditorInputBehavior;
        private bool _previousRunInBackground;
        private InputAction _use;
        private Gamepad _pad;
        private ushort _port;
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

        private static T Asset<T>(string path) where T : Object => AssetDatabase.LoadAssetAtPath<T>(path);
        private static ItemDefinition Item(string name) => Asset<ItemDefinition>($"Assets/_Project/Settings/Items/Item_{name}.asset");
        private static void Set(object obj, string field, object value) => obj.GetType().GetField(field, Private).SetValue(obj, value);
        private static object Call(object obj, string method, params object[] args) => obj.GetType().GetMethod(method, Private).Invoke(obj, args);

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            // Batch mode has no focused Game view: allow the synthetic device to reach the real input action.
            _previousBackgroundBehavior = InputSystem.settings.backgroundBehavior;
            _previousEditorInputBehavior = InputSystem.settings.editorInputBehaviorInPlayMode;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            _previousRunInBackground = Application.runInBackground;
            Application.runInBackground = true;
            _prefabs = new[] { "NetworkPlayer", "NetworkItem", "Stations/Furnace" }
                .Select(path => Asset<GameObject>($"Assets/_Project/Prefabs/{path}.prefab")).ToArray();
            // Reserve a free local UDP port for this run.
            using (var socket = new System.Net.Sockets.UdpClient(0))
                _port = (ushort)((System.Net.IPEndPoint)socket.Client.LocalEndPoint).Port;
            _host = Manager("Bucket test host");
            Assert.That(_host.StartHost(), Is.True);
            _client = Manager("Bucket test client");
            Assert.That(_client.StartClient(), Is.True);
            yield return Until(() => _client.IsConnectedClient, "Client connected");
            _host.SetSingleton();

            var player = Object.Instantiate(_prefabs[0], Vector3.zero, Quaternion.identity);
            player.GetComponent<NetworkPlayer>().Setup(new RosterEntry { PlayerNumber = 1, ClientId = _client.LocalClientId }, true);
            player.GetComponent<NetworkObject>().SpawnWithOwnership(_client.LocalClientId);
            _work = player.GetComponent<PlayerWork>();
            var furnace = Object.Instantiate(_prefabs[2], new Vector3(0, 0, 1.2f), Quaternion.identity);
            furnace.GetComponent<NetworkObject>().Spawn();
            _fire = furnace.GetComponent<StationOverheat>();
            _bucket = CreateItem("WaterBucket");
            Assert.That(_work.GetComponent<PlayerHands>().TryInteract(_bucket.NetworkObject), Is.True);
            Physics.SyncTransforms();
            yield return Until(() => Peer<PlayerWork>(_client, _work.NetworkObjectId) != null
                && Peer<PlayerHands>(_client, _work.NetworkObjectId).IsHolding
                && Peer<StationOverheat>(_client, _fire.NetworkObjectId) != null, "Spawn and held item replicated");
            // Furnaces are static scene objects in production and deliberately do not sync transforms.
            // This test spawns the prefab dynamically, so reproduce the shared scene placement on the client.
            Peer<StationOverheat>(_client, _fire.NetworkObjectId).transform.SetPositionAndRotation(
                _fire.transform.position, _fire.transform.rotation);
            Physics.SyncTransforms();
            // Let the carry blend and the pickup flight finish before measuring the pour.
            yield return new WaitForSeconds(0.35f);
        }

        private NetworkManager Manager(string name)
        {
            var go = new GameObject(name);
            var transport = go.AddComponent<UnityTransport>();
            transport.SetConnectionData("127.0.0.1", _port);
            var manager = go.AddComponent<NetworkManager>();
            manager.NetworkConfig = new NetworkConfig { NetworkTransport = transport, EnableSceneManagement = false, TickRate = 30 };
            foreach (var prefab in _prefabs) manager.AddNetworkPrefab(prefab);
            return manager;
        }

        private NetworkItem CreateItem(string name) => NetworkItem.Create(_prefabs[1].GetComponent<NetworkItem>(),
            Item(name), new Vector3(0.3f, 0.7f, 0), Quaternion.identity);

        private static T Peer<T>(NetworkManager manager, ulong id) where T : Component =>
            manager.SpawnManager.SpawnedObjects.TryGetValue(id, out var obj) ? obj.GetComponent<T>() : null;

        private static IEnumerator Until(Func<bool> condition, string message)
        {
            var end = Time.realtimeSinceStartup + 8;
            while (!condition() && Time.realtimeSinceStartup < end) yield return null;
            Assert.That(condition(), Is.True, message);
        }

        [UnityTest]
        public IEnumerator HostValidatesTargetPossessionFacingAndState_ThenFurnaceWorksAgain()
        {
            var hands = _work.GetComponent<PlayerHands>();
            Assert.That(_work.HostPour(_fire), Is.False, "A cold furnace does not consume a use");
            var ore = CreateItem("MetalOre");
            Assert.That(_fire.Station.TryPlace(ore), Is.True);
            Assert.That(_fire.IgniteNow(), Is.True);
            Assert.That(ore.Definition, Is.EqualTo(Item("BurntIngot")));
            Assert.That(_fire.Station.Take(), Is.Null, "Fire locks the burnt item");
            int pours = 0;
            _work.Poured += _ => pours++;

            _work.transform.rotation = Quaternion.Euler(0, 180, 0);
            Assert.That(_work.HostPour(_fire), Is.False, "Must face the furnace");
            _work.transform.rotation = Quaternion.identity;
            _work.transform.position = new Vector3(0, 0, -5);
            Assert.That(_work.HostPour(_fire), Is.False, "Must be in reach");
            _work.transform.position = new Vector3(0, 5, 0);
            Assert.That(_work.HostPour(_fire), Is.False, "Cannot pour between floors");
            _work.transform.position = Vector3.zero;
            var canMove = (NetworkVariable<bool>)typeof(NetworkPlayer).GetField("_canMove", Private).GetValue(_work.GetComponent<NetworkPlayer>());
            canMove.Value = false;
            Assert.That(_work.HostPour(_fire), Is.False, "No actions during countdown/end");
            canMove.Value = true;
            _fire.enabled = false;
            Assert.That(_work.HostPour(_fire), Is.False, "Disabled target rejected");
            _fire.enabled = true;
            Assert.That(hands.TryDrop(), Is.True);
            Assert.That(_work.HostPour(_fire), Is.False, "Empty hands rejected");
            var wood = CreateItem("Wood");
            Assert.That(hands.TryInteract(wood.NetworkObject), Is.True);
            Assert.That(_work.HostPour(_fire), Is.False, "Wrong item rejected");
            Assert.That(hands.TryDrop(), Is.True);
            Assert.That(hands.TryInteract(_bucket.NetworkObject), Is.True);
            Physics.SyncTransforms();
            Assert.That(_work.HostPour(_fire), Is.True);
            Assert.That(_work.HostPour(_fire), Is.False, "Duplicate request has no second effect");
            Assert.That(pours, Is.EqualTo(1));
            Assert.That(hands.HeldItem, Is.SameAs(_bucket), "Bucket is reusable and remains held");
            Assert.That(_fire.Station.Take(), Is.SameAs(ore));
            var fresh = CreateItem("MetalOre");
            Assert.That(_fire.Station.TryPlace(fresh), Is.True, "Furnace accepts ore again");
            yield return Until(() => _fire.Station.IsWorking, "Furnace resumes heating");
            Assert.That(_fire.IgniteNow(), Is.True);
            Assert.That(_work.HostPour(_fire), Is.True, "Same bucket can extinguish again");
            Assert.That(hands.TryThrow(), Is.True, "Pour does not break throwing");
        }

        [UnityTest]
        public IEnumerator RemoteUseReachesHost_ReplicatesFireSplashAndPour_AndLateJoinSeesSafeFurnace()
        {
            _fire.IgniteNow();
            var remoteFire = Peer<StationOverheat>(_client, _fire.NetworkObjectId);
            var remoteWork = Peer<PlayerWork>(_client, _work.NetworkObjectId);
            yield return Until(() => remoteFire.IsOnFire, "Fire replicated before use");
            int hostPours = 0, clientPours = 0;
            _work.Poured += _ => hostPours++;
            remoteWork.Poured += _ => clientPours++;
            Assert.That(remoteWork.HostPour(remoteFire), Is.False, "Client cannot mutate fire directly");
            // Drive the actual owner Update with a Use press and its selected target.
            remoteWork.enabled = false; // manual Update prevents a second call in the same frame
            Set(remoteWork.GetComponent<PlayerInteractor>(), "<Current>k__BackingField", remoteFire.GetComponent<Interactable>());
            _pad = InputSystem.AddDevice<Gamepad>();
            _use = new InputAction("Use", InputActionType.Button, "<Gamepad>/buttonSouth");
            _use.Enable();
            Set(remoteWork, "_useAction", _use);
            InputSystem.QueueStateEvent(_pad, new UnityEngine.InputSystem.LowLevel.GamepadState().WithButton(UnityEngine.InputSystem.LowLevel.GamepadButton.South));
            InputSystem.Update();
            Assert.That(remoteWork.IsOwner, Is.True);
            Assert.That(_use.WasPressedThisFrame(), Is.True, "Synthetic Use press reached the action");
            Call(remoteWork, "Update");
            yield return Until(() => hostPours == 1 && clientPours == 1 && !remoteFire.IsOnFire, "Use -> server -> both peers");
            Assert.That(_fire.IsOnFire, Is.False);
            Assert.That(_work.GetComponent<PlayerHands>().HeldItem, Is.SameAs(_bucket));
            var remoteBucket = Peer<NetworkItem>(_client, _bucket.NetworkObjectId);
            yield return new WaitForSeconds(0.12f);
            Assert.That(Quaternion.Angle(_bucket.VisualRoot.localRotation, Quaternion.identity), Is.GreaterThan(20), "Host bucket tips");
            Assert.That(Quaternion.Angle(remoteBucket.VisualRoot.localRotation, Quaternion.identity), Is.GreaterThan(20), "Client bucket tips");
            var bursts = Object.FindObjectsByType<ParticleSystem>()
                .Where(p => p.transform.root.name == "WaterSplash(Clone)").ToArray();
            Assert.That(bursts.Length, Is.EqualTo(4), "Splash + steam on each peer");
            yield return new WaitForSeconds(0.12f);
            Assert.That(bursts.All(p => p.particleCount > 0), Is.True, "Both water and steam emit");
            yield return new WaitForSeconds(0.7f);
            Assert.That(Quaternion.Angle(remoteBucket.VisualRoot.localRotation, Quaternion.identity), Is.LessThan(1), "Bucket returns upright");
            _lateClient = Manager("Bucket late join client");
            Assert.That(_lateClient.StartClient(), Is.True);
            yield return Until(() => _lateClient.IsConnectedClient && Peer<StationOverheat>(_lateClient, _fire.NetworkObjectId) != null, "Late join completed");
            Assert.That(Peer<StationOverheat>(_lateClient, _fire.NetworkObjectId).IsOnFire, Is.False);
            Assert.That(Peer<PlayerHands>(_lateClient, _work.NetworkObjectId).IsHolding, Is.True);
            Assert.That(Object.FindObjectsByType<ParticleSystem>()
                .Count(p => p.transform.root.name == "WaterSplash(Clone)"), Is.EqualTo(4), "Late join does not replay old splash");
        }

        [UnityTest]
        public IEnumerator ImmediatePickupAndPour_AnimatesRemoteBucket_AndDropCancelsTip()
        {
            var hands = _work.GetComponent<PlayerHands>();
            Assert.That(hands.TryDrop(), Is.True);
            var nextBucket = CreateItem("WaterBucket");
            yield return Until(() => Peer<NetworkItem>(_client, nextBucket.NetworkObjectId) != null, "New bucket replicated");
            Assert.That(hands.TryInteract(nextBucket.NetworkObject), Is.True);
            Assert.That(_fire.IgniteNow(), Is.True);
            Assert.That(_work.HostPour(_fire), Is.True);
            yield return new WaitForSeconds(0.16f);
            var remoteBucket = Peer<NetworkItem>(_client, nextBucket.NetworkObjectId);
            Assert.That(Quaternion.Angle(remoteBucket.VisualRoot.localRotation, Quaternion.identity), Is.GreaterThan(20),
                "Pickup state and pour RPC may arrive in different network ticks");
            Assert.That(hands.TryDrop(), Is.True);
            yield return new WaitForSeconds(0.15f);
            Assert.That(Quaternion.Angle(remoteBucket.VisualRoot.localRotation, Quaternion.identity), Is.LessThan(1),
                "Dropped bucket stops pouring immediately");
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            _use?.Dispose();
            if (_pad != null && _pad.added) InputSystem.RemoveDevice(_pad);
            InputSystem.settings.backgroundBehavior = _previousBackgroundBehavior;
            InputSystem.settings.editorInputBehaviorInPlayMode = _previousEditorInputBehavior;
            Application.runInBackground = _previousRunInBackground;
            foreach (var manager in new[] { _lateClient, _client, _host })
                if (manager != null) manager.Shutdown();
            yield return null;
            yield return null;
            foreach (var manager in new[] { _lateClient, _client, _host })
                if (manager != null) Object.Destroy(manager.gameObject);
            foreach (var ps in Object.FindObjectsByType<ParticleSystem>())
                if (ps.transform.root.name == "WaterSplash(Clone)") Object.Destroy(ps.transform.root.gameObject);
            yield return null;
        }
    }
}
#endif

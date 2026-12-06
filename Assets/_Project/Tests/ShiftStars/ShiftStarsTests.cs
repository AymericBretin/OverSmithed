#if UNITY_EDITOR
using System;
using System.Collections;
using System.Reflection;
using NUnit.Framework;
using OverSmithed.Levels;
using OverSmithed.Orders;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OverSmithed.Tests
{
    // CR-17: stars from the level's limits, decided by the host, the same on every machine (real NGO host + UDP client).
    public class ShiftStarsTests
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private const string LevelPath = "Assets/_Project/Settings/Levels/Level_1_Village.asset";

        private NetworkManager _host, _client, _lateClient;
        private GameObject _template;
        private ShiftTimer _shift;
        private OrderManager _orders;
        private ushort _port;
        private (string key, int? value)[] _savedPrefs;

        // Ending a shift saves the level's best (FLOW-7): the editor's real save is put back after each test.
        private static readonly string[] SaveKeys = { "progress.level1.bestStars", "progress.level1.bestCoins" };

        private static LevelDefinition Level => AssetDatabase.LoadAssetAtPath<LevelDefinition>(LevelPath);

        private static LevelDefinition MakeLevel(params int[] limits)
        {
            var level = ScriptableObject.CreateInstance<LevelDefinition>();
            typeof(LevelDefinition).GetField("_starCoins", Private).SetValue(level, limits);
            return level;
        }

        [Test]
        public void StarsFollowTheLevelLimits()
        {
            var level = MakeLevel(60, 120, 180);
            Assert.That(level.StarsFor(0), Is.EqualTo(0));
            Assert.That(level.StarsFor(59), Is.EqualTo(0), "Too few coins: no star");
            Assert.That(level.StarsFor(60), Is.EqualTo(1), "A limit is reached when the coins are equal to it");
            Assert.That(level.StarsFor(119), Is.EqualTo(1));
            Assert.That(level.StarsFor(120), Is.EqualTo(2));
            Assert.That(level.StarsFor(180), Is.EqualTo(3));
            Assert.That(level.StarsFor(10000), Is.EqualTo(3), "Never more than 3");
            Assert.That(MakeLevel(10, 50, 90).StarsFor(60), Is.EqualTo(2), "Each level has its own limits");
            Assert.That(MakeLevel(10, 0, 0).StarsFor(500), Is.EqualTo(1), "A limit that is not set can't be reached");
            Assert.That(MakeLevel().StarsFor(500), Is.EqualTo(0));
        }

        [Test]
        public void GameSceneShiftPlaysLevelOne()
        {
            Assert.That(Level, Is.Not.Null);
            var scene = System.IO.File.ReadAllText("Assets/_Project/Scenes/Game.unity");
            Assert.That(scene, Does.Contain($"_level: {{fileID: 11400000, guid: {AssetDatabase.AssetPathToGUID(LevelPath)}, type: 2}}"),
                "The Game scene's shift must point to Level_1_Village");
        }

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _savedPrefs = Array.ConvertAll(SaveKeys, key => (key, PlayerPrefs.HasKey(key) ? PlayerPrefs.GetInt(key) : (int?)null));

            // A network prefab holding the shift and the team coins, like the Game scene's objects.
            _template = new GameObject("Shift test prefab");
            var networkObject = _template.AddComponent<NetworkObject>();
            typeof(NetworkObject).GetField("GlobalObjectIdHash", Private).SetValue(networkObject, 0x53A7F17u);
            typeof(ShiftTimer).GetField("_level", Private).SetValue(_template.AddComponent<ShiftTimer>(), Level);
            _template.AddComponent<OrderManager>();

            using (var socket = new System.Net.Sockets.UdpClient(0))
                _port = (ushort)((System.Net.IPEndPoint)socket.Client.LocalEndPoint).Port;
            _host = Manager("Stars test host");
            Assert.That(_host.StartHost(), Is.True);
            _client = Manager("Stars test client");
            Assert.That(_client.StartClient(), Is.True);
            yield return Until(() => _client.IsConnectedClient, "Client connected");
            _host.SetSingleton();

            var spawned = Object.Instantiate(_template);
            spawned.GetComponent<NetworkObject>().Spawn();
            _shift = spawned.GetComponent<ShiftTimer>();
            _orders = spawned.GetComponent<OrderManager>();
            yield return Until(() => Peer<ShiftTimer>(_client) != null, "Shift replicated");
        }

        private NetworkManager Manager(string name)
        {
            var go = new GameObject(name);
            var transport = go.AddComponent<UnityTransport>();
            transport.SetConnectionData("127.0.0.1", _port);
            var manager = go.AddComponent<NetworkManager>();
            manager.NetworkConfig = new NetworkConfig { NetworkTransport = transport, EnableSceneManagement = false, TickRate = 30 };
            manager.AddNetworkPrefab(_template);
            return manager;
        }

        private T Peer<T>(NetworkManager manager) where T : Component =>
            _shift != null && manager.SpawnManager.SpawnedObjects.TryGetValue(_shift.NetworkObjectId, out var obj)
                ? obj.GetComponent<T>() : null;

        private static IEnumerator Until(Func<bool> condition, string message)
        {
            var end = Time.realtimeSinceStartup + 8;
            while (!condition() && Time.realtimeSinceStartup < end) yield return null;
            Assert.That(condition(), Is.True, message);
        }

        private void SetCoins(int coins) =>
            ((NetworkVariable<int>)typeof(OrderManager).GetField("_teamCoins", Private).GetValue(_orders)).Value = coins;

        [UnityTest]
        public IEnumerator HostGivesStars_EveryMachineGetsTheSameResult_WhenEndedIsSeen()
        {
            var remote = Peer<ShiftTimer>(_client);
            _shift.StartShift();
            yield return Until(() => remote.State == ShiftState.Countdown, "Countdown replicated");
            Assert.That(_shift.HasResult, Is.False);
            Assert.That(remote.Result, Is.EqualTo(default(ShiftResult)), "No result before the end");

            var coins = Level.CoinsForStars(2); // exactly the 2-star limit of the Village
            SetCoins(coins);
            yield return Until(() => Peer<OrderManager>(_client).TeamCoins == coins, "Coins replicated");
            ShiftResult? seenOnHost = null, seenOnClient = null;
            _shift.StateChanged += state => { if (state == ShiftState.Ended) seenOnHost = _shift.Result; };
            remote.StateChanged += state => { if (state == ShiftState.Ended) seenOnClient = remote.Result; };
            _shift.EndShift();
            yield return Until(() => seenOnClient.HasValue, "Client saw the end");

            var expected = new ShiftResult(coins, 2);
            Assert.That(seenOnHost, Is.EqualTo(expected), "Host: the 2-star limit gives 2 stars");
            Assert.That(seenOnClient, Is.EqualTo(expected), "Client already has the result when it sees Ended");
            Assert.That(remote.HasResult, Is.True);

            _lateClient = Manager("Stars test late client");
            Assert.That(_lateClient.StartClient(), Is.True);
            yield return Until(() => _lateClient.IsConnectedClient && Peer<ShiftTimer>(_lateClient) != null, "Late join");
            Assert.That(Peer<ShiftTimer>(_lateClient).Result, Is.EqualTo(expected), "A late joiner gets the same result");

            _shift.StartShift();
            yield return Until(() => remote.State == ShiftState.Countdown, "Restart replicated");
            Assert.That(remote.HasResult, Is.False);
            Assert.That(remote.Result, Is.EqualTo(default(ShiftResult)), "A new shift clears the result");
        }

        [UnityTest]
        public IEnumerator TooFewCoins_GivesZeroStars_AndNoLevelGivesZeroStars()
        {
            var remote = Peer<ShiftTimer>(_client);
            var remoteOrders = Peer<OrderManager>(_client);
            _shift.StartShift();
            yield return Until(() => remote.State == ShiftState.Countdown, "Countdown replicated");
            var tooFew = Level.CoinsForStars(1) - 1;
            SetCoins(tooFew);
            yield return Until(() => remoteOrders.TeamCoins == tooFew, "Coins replicated");
            _shift.EndShift();
            yield return Until(() => remote.HasResult, "End replicated");
            Assert.That(remote.Result, Is.EqualTo(new ShiftResult(tooFew, 0)));

            typeof(ShiftTimer).GetField("_level", Private).SetValue(_shift, null);
            _shift.StartShift();
            yield return Until(() => remote.State == ShiftState.Countdown, "Restart replicated");
            SetCoins(500);
            yield return Until(() => remoteOrders.TeamCoins == 500, "Coins replicated again");
            LogAssert.Expect(LogType.Warning, "[Shift] No level set on the shift: 0 stars.");
            _shift.EndShift();
            yield return Until(() => remote.HasResult, "Second end replicated");
            Assert.That(remote.Result, Is.EqualTo(new ShiftResult(500, 0)));
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            foreach (var manager in new[] { _lateClient, _client, _host })
                if (manager != null) manager.Shutdown();
            yield return null;
            yield return null;
            foreach (var manager in new[] { _lateClient, _client, _host })
                if (manager != null) Object.Destroy(manager.gameObject);
            if (_template != null) Object.Destroy(_template);
            foreach (var (key, value) in _savedPrefs ?? Array.Empty<(string, int?)>())
            {
                if (value.HasValue) PlayerPrefs.SetInt(key, value.Value);
                else PlayerPrefs.DeleteKey(key);
            }
            PlayerPrefs.Save();
            yield return null;
        }
    }
}
#endif

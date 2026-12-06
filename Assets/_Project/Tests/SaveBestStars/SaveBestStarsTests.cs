#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using OverSmithed.Core;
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
    // FLOW-7: the host saves the best stars and coins of the level when a shift ends (real NGO host + UDP client).
    // The editor's real save is put back after each test.
    public class SaveBestStarsTests
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private const string LevelPath = "Assets/_Project/Settings/Levels/Level_1_Village.asset";
        private const int LastLevel = 32; // GameProgress.MaxLevelNumber

        private NetworkManager _host, _client;
        private GameObject _template;
        private ShiftTimer _shift;
        private OrderManager _orders;
        private ushort _port;
        private Dictionary<string, int?> _savedPrefs;

        private static LevelDefinition Level => AssetDatabase.LoadAssetAtPath<LevelDefinition>(LevelPath);

        private static IEnumerable<string> SaveKeys()
        {
            yield return "progress.introSeen";
            for (var level = 1; level <= LastLevel; level++)
            {
                yield return $"progress.level{level}.bestStars";
                yield return $"progress.level{level}.bestCoins";
            }
        }

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _savedPrefs = new Dictionary<string, int?>();
            foreach (var key in SaveKeys())
                _savedPrefs[key] = PlayerPrefs.HasKey(key) ? PlayerPrefs.GetInt(key) : null;
            GameProgress.ResetRecords();

            _template = new GameObject("Save test prefab");
            var networkObject = _template.AddComponent<NetworkObject>();
            typeof(NetworkObject).GetField("GlobalObjectIdHash", Private).SetValue(networkObject, 0x5A7E62u);
            typeof(ShiftTimer).GetField("_level", Private).SetValue(_template.AddComponent<ShiftTimer>(), Level);
            _template.AddComponent<OrderManager>();

            using (var socket = new System.Net.Sockets.UdpClient(0))
                _port = (ushort)((System.Net.IPEndPoint)socket.Client.LocalEndPoint).Port;
            _host = Manager("Save test host");
            Assert.That(_host.StartHost(), Is.True);
            _client = Manager("Save test client");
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

        // Host: plays a whole shift that ends with these coins.
        private IEnumerator PlayShift(int coins)
        {
            var remote = Peer<ShiftTimer>(_client);
            _shift.StartShift();
            yield return Until(() => remote.State == ShiftState.Countdown, "Countdown replicated");
            ((NetworkVariable<int>)typeof(OrderManager).GetField("_teamCoins", Private).GetValue(_orders)).Value = coins;
            yield return Until(() => Peer<OrderManager>(_client).TeamCoins == coins, "Coins replicated");
            _shift.EndShift();
            yield return Until(() => remote.HasResult, "End replicated");
        }

        private static (int stars, int coins)? Best()
        {
            return GameProgress.TryGetBest(Level.Number, out var stars, out var coins) ? (stars, coins) : null;
        }

        [UnityTest]
        public IEnumerator EndOfShift_SavesTheBest_OnlyWhenBetter()
        {
            Assert.That(Best(), Is.Null, "Never played");

            var twoStars = Level.CoinsForStars(2);
            yield return PlayShift(twoStars);
            Assert.That(Best(), Is.EqualTo((2, twoStars)), "First shift saved");

            yield return PlayShift(Level.CoinsForStars(1));
            Assert.That(Best(), Is.EqualTo((2, twoStars)), "A worse shift changes nothing");

            yield return PlayShift(0);
            Assert.That(Best(), Is.EqualTo((2, twoStars)), "A shift with no coins changes nothing");

            var threeStars = Level.CoinsForStars(3) + 7;
            yield return PlayShift(threeStars);
            Assert.That(Best(), Is.EqualTo((3, threeStars)), "A better shift replaces the best");
        }

        [UnityTest]
        public IEnumerator RestartingAShift_DoesNotSave()
        {
            var remote = Peer<ShiftTimer>(_client);
            _shift.StartShift();
            yield return Until(() => remote.State == ShiftState.Countdown, "Countdown replicated");
            _shift.StartShift();
            yield return null;
            Assert.That(Best(), Is.Null, "Only the end of a shift saves");
        }

        [UnityTest]
        public IEnumerator NoLevel_SavesNothing()
        {
            typeof(ShiftTimer).GetField("_level", Private).SetValue(_shift, null);
            LogAssert.Expect(LogType.Warning, "[Shift] No level set on the shift: 0 stars.");
            yield return PlayShift(500);
            for (var level = 1; level <= LastLevel; level++)
                Assert.That(GameProgress.TryGetBest(level, out _, out _), Is.False, $"Level {level} has no record");
        }

        [UnityTest] // UnityTest: so the save is put back by the TearDown
        public IEnumerator ResetRecords_ForgetsTheBest_ButKeepsTheIntroSeen()
        {
            GameProgress.MarkIntroSeen();
            GameProgress.RecordResult(1, 2, 90);
            GameProgress.RecordResult(LastLevel, 3, 400);
            GameProgress.ResetRecords();
            Assert.That(GameProgress.TryGetBest(1, out _, out _), Is.False);
            Assert.That(GameProgress.TryGetBest(LastLevel, out _, out _), Is.False);
            Assert.That(GameProgress.IntroSeen, Is.True, "The story intro is not played again");
            yield break;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            foreach (var manager in new[] { _client, _host })
                if (manager != null) manager.Shutdown();
            yield return null;
            yield return null;
            foreach (var manager in new[] { _client, _host })
                if (manager != null) Object.Destroy(manager.gameObject);
            if (_template != null) Object.Destroy(_template);

            foreach (var pair in _savedPrefs)
            {
                if (pair.Value.HasValue) PlayerPrefs.SetInt(pair.Key, pair.Value.Value);
                else PlayerPrefs.DeleteKey(pair.Key);
            }
            PlayerPrefs.Save();
            yield return null;
        }
    }
}
#endif

#if UNITY_EDITOR
using System;
using System.Collections;
using System.Reflection;
using NUnit.Framework;
using OverSmithed.Levels;
using OverSmithed.Orders;
using OverSmithed.UI;
using TMPro;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OverSmithed.Tests
{
    // UI-11: the shipping ResultsScreen prefab, fed by a real NGO host + UDP client.
    public class ResultsScreenTests
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private const string LevelPath = "Assets/_Project/Settings/Levels/Level_1_Village.asset";
        private const string ScreenPath = "Assets/_Project/UI/Prefabs/Screens/ResultsScreen.prefab";

        private NetworkManager _host, _client;
        private GameObject _template, _canvas;
        private ShiftTimer _shift;
        private OrderManager _orders;
        private ResultsScreen _screen;
        private ushort _port;

        private static LevelDefinition Level => AssetDatabase.LoadAssetAtPath<LevelDefinition>(LevelPath);

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _template = new GameObject("Results test prefab");
            var networkObject = _template.AddComponent<NetworkObject>();
            typeof(NetworkObject).GetField("GlobalObjectIdHash", Private).SetValue(networkObject, 0x2E5A11u);
            typeof(ShiftTimer).GetField("_level", Private).SetValue(_template.AddComponent<ShiftTimer>(), Level);
            _template.AddComponent<OrderManager>();

            using (var socket = new System.Net.Sockets.UdpClient(0))
                _port = (ushort)((System.Net.IPEndPoint)socket.Client.LocalEndPoint).Port;
            _host = Manager("Results test host");
            Assert.That(_host.StartHost(), Is.True);
            _client = Manager("Results test client");
            Assert.That(_client.StartClient(), Is.True);
            yield return Until(() => _client.IsConnectedClient, "Client connected");
            _host.SetSingleton();

            var spawned = Object.Instantiate(_template);
            spawned.GetComponent<NetworkObject>().Spawn();
            _shift = spawned.GetComponent<ShiftTimer>();
            _orders = spawned.GetComponent<OrderManager>();
            yield return Until(() => Peer<ShiftTimer>(_client) != null, "Shift replicated");

            // The shipping screen on an overlay canvas, with short timings so the test is quick.
            _canvas = new GameObject("Results test canvas", typeof(Canvas));
            _canvas.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            var screenObject = (GameObject)Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(ScreenPath), _canvas.transform);
            _screen = screenObject.GetComponent<ResultsScreen>();
            foreach (var field in new[] { "_showDelay", "_dropTime", "_bounceTime", "_popTime", "_coinsStart", "_coinsCountTime", "_starInterval", "_starPopTime" })
                typeof(ResultsScreen).GetField(field, Private).SetValue(_screen, 0.05f);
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

        private T Find<T>(string path) where T : Component => _screen.transform.Find("Content/Curtain/" + path).GetComponent<T>();

        private bool Shown(string path) => _screen.transform.Find("Content/Curtain/" + path).gameObject.activeInHierarchy;

        private IEnumerator EndShiftAndWaitForScreen(int coins)
        {
            var remote = Peer<ShiftTimer>(_client);
            _shift.StartShift();
            yield return Until(() => remote.State == ShiftState.Countdown, "Countdown replicated");
            ((NetworkVariable<int>)typeof(OrderManager).GetField("_teamCoins", Private).GetValue(_orders)).Value = coins;
            yield return Until(() => Peer<OrderManager>(_client).TeamCoins == coins, "Coins replicated");
            Assert.That(_screen.IsOpen, Is.False, "Hidden while the shift runs");
            _shift.EndShift();
            yield return Until(() => _screen.IsOpen, "Results screen opens after the end");
            yield return Until(() => Find<StarRating>("Stars").Value == remote.Result.Stars, "Stars revealed");
        }

        [UnityTest]
        public IEnumerator Host_SeesTheResultAndBackToMap()
        {
            var coins = Level.CoinsForStars(2);
            yield return EndShiftAndWaitForScreen(coins);

            Assert.That(Peer<ShiftTimer>(_client).Result, Is.EqualTo(new ShiftResult(coins, 2)), "Every machine has the result");
            Assert.That(Find<StarRating>("Stars").Value, Is.EqualTo(2));
            Assert.That(Find<TMP_Text>("CoinsRow/Coins").text, Is.EqualTo(coins.ToString()), "Coins counted up to the result");
            Assert.That(Find<TMP_Text>("Title").text, Is.EqualTo(Level.DisplayName));
            Assert.That(Shown("Choice/BackToMapButton"), Is.True, "Host goes back to the map");
            Assert.That(Shown("Choice/WaitingNote"), Is.False);
            Assert.That(UnityEngine.EventSystems.EventSystem.current == null
                        || UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject
                        == _screen.transform.Find("Content/Curtain/Choice/BackToMapButton").gameObject, Is.True,
                "Back to map is selected for the gamepad");

            _shift.StartShift();
            yield return Until(() => !_screen.IsOpen, "A new shift closes the screen");
        }

        [UnityTest]
        public IEnumerator Client_WaitsForTheHost()
        {
            _client.SetSingleton(); // this machine is now a client
            yield return EndShiftAndWaitForScreen(Level.CoinsForStars(1) - 1);
            Assert.That(Find<StarRating>("Stars").Value, Is.EqualTo(0), "Too few coins: no star");
            Assert.That(Shown("Choice/BackToMapButton"), Is.False, "Only the host chooses");
            Assert.That(Shown("Choice/WaitingNote"), Is.True, "The others wait");
            _host.SetSingleton();
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_canvas != null) Object.Destroy(_canvas);
            foreach (var manager in new[] { _client, _host })
                if (manager != null) manager.Shutdown();
            yield return null;
            yield return null;
            foreach (var manager in new[] { _client, _host })
                if (manager != null) Object.Destroy(manager.gameObject);
            if (_template != null) Object.Destroy(_template);
            yield return null;
        }
    }
}
#endif

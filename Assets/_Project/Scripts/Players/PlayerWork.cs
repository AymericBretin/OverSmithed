using OverSmithed.Crafting;
using OverSmithed.Items;
using OverSmithed.Interaction;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace OverSmithed.Players
{
    /// <summary>
    /// Use with a held water bucket puts out the furnace fire, with a host-approved pour on every peer.
    /// Working a station by hand with Use. HOLD stations (grindstone, CR-19): the owner machine reads Use and the
    /// station in front of the player, and tells the host only when that changes (start / stop), not every frame. The
    /// host keeps the list of workers on each station and checks the rules itself every frame (in reach, empty hands,
    /// able to act): the station works while one of them is valid and pauses otherwise.
    /// TAP stations (anvil, workbench): each press of Use in front of one sends one strike to the host, which checks
    /// the same rules before counting it (<see cref="Station.TryStrike"/>).
    /// CHOICE: Throw with empty hands in front of a station that offers several things to make (hot ingot on the
    /// anvil) asks the host for the next choice (<see cref="Station.CycleChoice"/>). Throw does nothing else with
    /// empty hands, so it never throws by mistake.
    /// </summary>
    [RequireComponent(typeof(NetworkPlayer), typeof(PlayerHands), typeof(PlayerInteractor))]
    public class PlayerWork : NetworkBehaviour
    {
        [Header("Water bucket")]
        [SerializeField] private ItemDefinition _waterBucket;
        [Tooltip("Splash and steam played on every peer after the host accepts a pour.")]
        [SerializeField] private GameObject _waterSplashPrefab;

        /// <summary>Every machine: the host accepted a pour with this bucket (arms and bucket animation).</summary>
        public event System.Action<NetworkItem> Poured;

        private NetworkPlayer _player;
        private PlayerHands _hands;
        private PlayerInteractor _interactor;
        private LocalPlayerSlot _slot;
        private InputAction _useAction;
        private InputAction _throwAction;

        // Owner: the station last sent to the host (null = not working).
        private Station _sentStation;
        // Host: the station this player works on.
        private Station _hostStation;

        private void Awake()
        {
            _player = GetComponent<NetworkPlayer>();
            _hands = GetComponent<PlayerHands>();
            _interactor = GetComponent<PlayerInteractor>();
        }

        public override void OnNetworkDespawn()
        {
            SetHostStation(null);
            _sentStation = null;
        }

        /// <summary>Host: true if this player may work on <paramref name="station"/> now.</summary>
        public bool CanWorkAt(Station station)
        {
            return station == _hostStation && CanStrikeAt(station);
        }

        /// <summary>Host: true if this player may strike <paramref name="station"/> now (in reach, empty hands...).</summary>
        public bool CanStrikeAt(Station station)
        {
            return isActiveAndEnabled && IsSpawned && station != null && station.IsSpawned
                   && station.isActiveAndEnabled && _player.CanAct
                   && _player.IsInputConnected && !_hands.IsHolding
                   && _hands.IsInReach(station.NetworkObject);
        }

        private void Update()
        {
            if (!IsSpawned || !IsOwner)
            {
                return;
            }
            // A held bucket uses the same button; hand-work stations still require empty hands.
            if (_player.CanAct && _player.IsInputConnected && IsWaterBucket(_hands.HeldItem)
                && TryGetUseAction(out var use) && use.WasPressedThisFrame())
            {
                var target = _interactor.Current;
                if (target != null && target.TryGetComponent<StationOverheat>(out var fire)
                    && fire.IsSpawned && fire.IsOnFire)
                {
                    PourRpc(new NetworkObjectReference(fire.NetworkObject));
                }
            }
            // Tap stations: one strike per press.
            var tapped = TappedStation();
            if (tapped != null)
            {
                StrikeRpc(new NetworkObjectReference(tapped.NetworkObject));
            }
            var choosing = ChoosingStation();
            if (choosing != null)
            {
                ChoiceRpc(new NetworkObjectReference(choosing.NetworkObject));
            }
            var wanted = WantedStation();
            if (wanted == _sentStation)
            {
                return;
            }
            _sentStation = wanted;
            WorkRpc(wanted != null ? new NetworkObjectReference(wanted.NetworkObject) : new NetworkObjectReference((NetworkObject)null));
        }

        // Owner: the HOLD station in front of the player while Use is held with empty hands, else null.
        private Station WantedStation()
        {
            if (!_player.CanAct || !_player.IsInputConnected || _hands.IsHolding
                || !TryGetUseAction(out var use) || !use.IsPressed())
            {
                return null;
            }
            var station = TargetStation();
            return station != null && !station.UsesTaps ? station : null;
        }

        // Owner: the TAP station in front of the player when Use was just pressed with empty hands, else null.
        private Station TappedStation()
        {
            if (!_player.CanAct || !_player.IsInputConnected || _hands.IsHolding
                || !TryGetUseAction(out var use) || !use.WasPressedThisFrame())
            {
                return null;
            }
            var station = TargetStation();
            return station != null && station.UsesTaps ? station : null;
        }

        // Owner: the station in front of the player when Throw was just pressed with empty hands and the station offers
        // a choice, else null.
        private Station ChoosingStation()
        {
            if (!_player.CanAct || !_player.IsInputConnected || _hands.IsHolding
                || !TryGetActions() || _throwAction == null || !_throwAction.WasPressedThisFrame())
            {
                return null;
            }
            var target = _interactor.Current;
            return target != null && target.TryGetComponent<Station>(out var station) && station.CanChoose
                ? station : null;
        }

        private Station TargetStation()
        {
            var target = _interactor.Current;
            return target != null && target.TryGetComponent<Station>(out var station) && station.NeedsHandWork
                   && station.IsSpawned ? station : null;
        }

        private bool IsWaterBucket(NetworkItem item)
        {
            return _waterBucket != null && item != null && item.IsSpawned && item.Definition == _waterBucket;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void PourRpc(NetworkObjectReference target)
        {
            if (target.TryGet(out var networkObject, NetworkManager)
                && networkObject.TryGetComponent<StationOverheat>(out var fire))
            {
                HostPour(fire);
            }
        }

        /// <summary>
        /// Host: Use with a held bucket. Re-check possession, facing, reach and game state on receipt.
        /// Extinguish is atomic: simultaneous requests produce only one splash. The reusable bucket stays held;
        /// the burnt item stays in the furnace and can now be removed.
        /// </summary>
        public bool HostPour(StationOverheat fire)
        {
            if (!IsServer || !IsSpawned || !isActiveAndEnabled || !_player.CanAct || !_player.IsInputConnected
                || !IsWaterBucket(_hands.HeldItem) || fire == null || !fire.IsSpawned || !fire.isActiveAndEnabled
                || fire.NetworkManager != NetworkManager || !fire.Station.isActiveAndEnabled
                || fire.Station.Kind != StationKind.Furnace || !_interactor.CanTarget(fire.GetComponent<Interactable>())
                || !fire.Extinguish())
            {
                return false;
            }
            PouredRpc(new NetworkObjectReference(_hands.HeldItem.NetworkObject), fire.Station.ItemPoint.position);
            return true;
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void PouredRpc(NetworkObjectReference bucket, Vector3 furnacePosition)
        {
            if (bucket.TryGet(out var item, NetworkManager))
            {
                Poured?.Invoke(item.GetComponent<NetworkItem>());
            }
            if (_waterSplashPrefab != null)
            {
                var splash = Instantiate(_waterSplashPrefab, furnacePosition, Quaternion.identity);
                Destroy(splash, 3f);
            }
        }

        // Sent by the owner machine on each press of Use at a tap station, run on the host (which checks the rules).
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void StrikeRpc(NetworkObjectReference target)
        {
            if (target.TryGet(out var networkObject, NetworkManager)
                && networkObject.TryGetComponent<Station>(out var station))
            {
                station.TryStrike(this);
            }
        }

        // Sent by the owner machine on Throw at a station with choices, run on the host (which checks the rules).
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void ChoiceRpc(NetworkObjectReference target)
        {
            if (target.TryGet(out var networkObject, NetworkManager)
                && networkObject.TryGetComponent<Station>(out var station))
            {
                station.CycleChoice(this);
            }
        }

        /// <summary>Host only (tests): the next choice on this station, as if Throw were pressed.</summary>
        public bool HostCycleChoice(Station station)
        {
            return IsServer && station != null && station.CycleChoice(this);
        }

        /// <summary>Host only (tests): one strike on this tap station, as if Use were pressed.</summary>
        public bool HostStrike(Station station)
        {
            return IsServer && station != null && station.TryStrike(this);
        }

        // Sent by the owner machine when the worked station changes, run on the host.
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void WorkRpc(NetworkObjectReference target)
        {
            var station = target.TryGet(out var networkObject, NetworkManager)
                ? networkObject.GetComponent<Station>() : null;
            SetHostStation(station);
        }

        private void SetHostStation(Station station)
        {
            if (!IsServer || station == _hostStation)
            {
                return;
            }
            if (_hostStation != null)
            {
                _hostStation.SetWorker(this, false);
            }
            _hostStation = station;
            if (_hostStation != null && !_hostStation.SetWorker(this, true))
            {
                _hostStation = null;
            }
        }

        /// <summary>Host only (tests, or a future auto-work): works on this station as if Use were held.</summary>
        public void HostWorkAt(Station station)
        {
            SetHostStation(station);
        }

        private bool TryGetUseAction(out InputAction use)
        {
            TryGetActions();
            use = _useAction;
            return use != null;
        }

        private bool TryGetActions()
        {
            if (_slot != _player.LocalSlot)
            {
                _slot = _player.LocalSlot;
                _useAction = _slot != null ? _slot.Input.actions.FindAction("Use") : null;
                _throwAction = _slot != null ? _slot.Input.actions.FindAction("Throw") : null;
            }
            return _useAction != null;
        }
    }
}

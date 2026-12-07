using System.Collections.Generic;
using OverSmithed.Core;
using OverSmithed.Counters;
using OverSmithed.Crafting;
using OverSmithed.Effects;
using OverSmithed.Interaction;
using OverSmithed.Items;
using OverSmithed.Levels;
using Unity.Netcode;
using UnityEngine;

namespace OverSmithed.Orders
{
    /// <summary>
    /// Where players sell finished items (CR-12, the 2x1 sale counter of ART-12). A player brings a forge tray whose parts
    /// make a finished item: if an open order wants it, the order is completed (<see cref="OrderManager.TryDeliverItem"/>:
    /// coins for the team), the tray leaves, and a few seconds later it comes back WORN on the return counter (a
    /// <see cref="TrayReturn"/>), where worn trays pile up. A worn tray must be polished before it can be used again
    /// (CR-19). Anything else is refused and stays in the hands.
    /// The host decides; every machine plays the looks: the sold item slides away, coin burst, bounce, bell.
    /// </summary>
    [RequireComponent(typeof(Interactable))]
    public class DeliveryPoint : NetworkBehaviour
    {
        [SerializeField] private TrayConfig _trays;
        [Tooltip("Where delivered trays come back, worn (they pile up there).")]
        [SerializeField] private Counter _returnCounter;
        [Tooltip("Seconds of game time before a delivered tray comes back.")]
        [SerializeField, Min(0f)] private float _returnDelay = 8f;
        [Header("Looks")]
        [SerializeField] private SquashBounce _bounce;
        [Tooltip("3D coin burst played on the delivery point when an order is completed.")]
        [SerializeField] private ParticleSystem _coinBurst;
        [Tooltip("Where the burst starts (the top of the chest).")]
        [SerializeField] private Transform _effectPoint;
        [Tooltip("Small cloud where a worn tray comes back.")]
        [SerializeField] private ParticleSystem _returnPoof;
        [Tooltip("Where the sold item is shown before it slides away (the counter top).")]
        [SerializeField] private Transform _salePoint;
        [Tooltip("Where the sold item slides to (the back of the counter), shrinking.")]
        [SerializeField] private Transform _saleExit;
        [SerializeField, Min(0.05f)] private float _saleSlideTime = 0.7f;
        [Tooltip("Swings when an item is sold (the bell).")]
        [SerializeField] private Transform _bell;

        // Host: game time left before each delivered tray comes back.
        private readonly List<float> _pendingReturns = new();

        public override void OnNetworkDespawn()
        {
            _pendingReturns.Clear();
        }

        /// <summary>
        /// Host: true if <paramref name="held"/> can be delivered now: a tray whose parts make an item that an open
        /// order wants, during the shift. Asked before the player lets go of it.
        /// </summary>
        public bool CanTake(NetworkItem held)
        {
            if (!IsServer || !IsSpawned || held == null || !held.TryGetComponent<Tray>(out var tray))
            {
                return false;
            }
            var item = tray.Result;
            var orders = OrderManager.Current;
            var shift = ShiftTimer.Current;
            if (item == null || orders == null || !orders.IsSpawned || (shift != null && shift.State != ShiftState.Playing))
            {
                return false;
            }
            for (var i = 0; i < orders.Count; i++)
            {
                var order = orders[i];
                if (order.ItemId == item.Id && orders.GetRemainingPatience(order) > 0f)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Host: delivers the tray (released by the player): completes the oldest order for its item, removes the
        /// tray, and schedules a worn tray on the return counter. False (and nothing changes) if it can't be delivered.
        /// </summary>
        public bool TryDeliver(NetworkItem held)
        {
            if (!CanTake(held))
            {
                return false;
            }
            var item = held.GetComponent<Tray>().Result;
            if (!OrderManager.Current.TryDeliverItem(item.Id))
            {
                return false;
            }
            held.NetworkObject.Despawn();
            _pendingReturns.Add(_returnDelay);
            DeliveredRpc(item.Id);
            return true;
        }

        /// <summary>
        /// Host: a tray (or a pile of <paramref name="count"/> trays) fell off the map. It is never lost: like a
        /// delivered tray, it comes back WORN on the return counter after the return delay (what it held is lost).
        /// False if this delivery point cannot bring trays back.
        /// </summary>
        public bool ScheduleLostTrayReturn(int count)
        {
            if (!IsServer || !IsSpawned || _returnCounter == null || _trays == null || _trays.WornTray == null)
            {
                return false;
            }
            for (var i = 0; i < Mathf.Max(1, count); i++)
            {
                _pendingReturns.Add(_returnDelay);
            }
            return true;
        }

        /// <summary>Host: the delivery point that brings trays back in the current level, or null.</summary>
        public static DeliveryPoint FindForTrays()
        {
            foreach (var point in FindObjectsByType<DeliveryPoint>())
            {
                if (point.IsSpawned && point._returnCounter != null && point._trays != null)
                {
                    return point;
                }
            }
            return null;
        }

        private void Update()
        {
            if (!IsServer || !IsSpawned || _pendingReturns.Count == 0)
            {
                return;
            }
            // Game time: a local pause holds the trays too.
            for (var i = _pendingReturns.Count - 1; i >= 0; i--)
            {
                _pendingReturns[i] -= Time.deltaTime;
                if (_pendingReturns[i] <= 0f && TryReturnWornTray())
                {
                    _pendingReturns.RemoveAt(i);
                }
            }
        }

        // Host: a worn tray appears on the return counter, or on the worn pile already there. False if the counter
        // holds something else: it tries again next frame.
        private bool TryReturnWornTray()
        {
            if (_returnCounter == null || !_returnCounter.IsSpawned || _trays == null || _trays.TrayPrefab == null
                || _trays.WornTray == null)
            {
                return false;
            }
            var onCounter = _returnCounter.Item;
            var pile = onCounter != null ? onCounter.GetComponent<Tray>() : null;
            if (onCounter != null && (pile == null || !pile.IsWorn || !pile.IsEmpty))
            {
                return false;
            }
            var point = _returnCounter.ItemPoint;
            if (pile != null)
            {
                // One more worn tray on the pile already there.
                pile.SetCount(pile.Count + 1);
                ReturnedRpc(onCounter.NetworkObject, false);
                return true;
            }
            var worn = NetworkItem.Create(_trays.TrayPrefab, _trays.WornTray, point.position, point.rotation);
            if (worn == null)
            {
                return false;
            }
            // A tray must never be lost: after a fall it comes back here.
            worn.Home = _returnCounter;
            if (!_returnCounter.TryPlace(worn))
            {
                worn.NetworkObject.Despawn();
                return false;
            }
            ReturnedRpc(worn.NetworkObject, true);
            return true;
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void DeliveredRpc(int itemId)
        {
            if (_bounce != null)
            {
                _bounce.Play();
            }
            if (_coinBurst != null)
            {
                var point = _effectPoint != null ? _effectPoint.position : transform.position + Vector3.up * 0.5f;
                Instantiate(_coinBurst, point, Quaternion.identity);
            }
            _bellTimer = 0f;
            AudioManager.PlayAt(Sfx.OrderDelivered, _effectPoint != null ? _effectPoint.position : transform.position);
            // The sold item, drawn locally on the counter, slides away to the back (the real tray is already gone).
            if (_trays != null && _trays.Items != null && _trays.Items.TryGet(itemId, out var definition)
                && definition.Prefab != null && _salePoint != null)
            {
                if (_saleVisual != null)
                {
                    Destroy(_saleVisual);
                }
                _saleVisual = Instantiate(definition.Prefab, _salePoint.position, _salePoint.rotation);
                _saleScale = _saleVisual.transform.localScale;
                _saleTimer = 0f;
            }
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void ReturnedRpc(NetworkObjectReference tray, bool newTray)
        {
            var returnStation = _returnCounter as TrayReturn;
            if (returnStation != null)
            {
                returnStation.PlayArrival();
            }
            if (!tray.TryGet(out var networkObject))
            {
                return;
            }
            var position = networkObject.transform.position;
            if (_returnPoof != null)
            {
                Instantiate(_returnPoof, position + Vector3.up * 0.2f, Quaternion.identity);
            }
            if (!networkObject.TryGetComponent<ItemVisualMotion>(out var motion))
            {
                return;
            }
            // A new tray slides out of the hatch; one more on a pile makes the pile wobble.
            if (newTray && returnStation != null)
            {
                motion.FlyFrom(returnStation.ArrivalPosition);
            }
            else
            {
                motion.Wobble(0.12f);
            }
        }

        // Local looks: the sold item sliding away and the bell swinging.
        private GameObject _saleVisual;
        private Vector3 _saleScale;
        private float _saleTimer = -1f;
        private float _bellTimer = -1f;
        private Quaternion _bellRest;
        private bool _bellRestKnown;

        private void LateUpdate()
        {
            if (_saleVisual != null && _saleTimer >= 0f)
            {
                _saleTimer += Time.deltaTime;
                var t = Mathf.Clamp01(_saleTimer / _saleSlideTime);
                var eased = t * t * (3f - 2f * t);
                var end = _saleExit != null ? _saleExit.position : _salePoint.position;
                var lift = Mathf.Sin(t * Mathf.PI) * 0.15f;
                _saleVisual.transform.position = Vector3.Lerp(_salePoint.position, end, eased) + Vector3.up * lift;
                _saleVisual.transform.localScale = _saleScale * Mathf.Lerp(1f, 0.2f, t * t);
                if (t >= 1f)
                {
                    Destroy(_saleVisual);
                    _saleVisual = null;
                    _saleTimer = -1f;
                }
            }
            if (_bell != null && _bellTimer >= 0f)
            {
                if (!_bellRestKnown)
                {
                    _bellRest = _bell.localRotation;
                    _bellRestKnown = true;
                }
                _bellTimer += Time.deltaTime;
                var swing = Mathf.Sin(_bellTimer * 22f) * Mathf.Exp(-_bellTimer * 4f) * 28f;
                _bell.localRotation = _bellRest * Quaternion.Euler(swing, 0f, 0f);
                if (_bellTimer > 1.5f)
                {
                    _bell.localRotation = _bellRest;
                    _bellTimer = -1f;
                }
            }
        }

        public override void OnDestroy()
        {
            if (_saleVisual != null)
            {
                Destroy(_saleVisual);
            }
            base.OnDestroy();
        }
    }
}

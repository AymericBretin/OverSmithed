using OverSmithed.Core;
using OverSmithed.Items;
using UnityEngine;

namespace OverSmithed.Players
{
    /// <summary>
    /// The sounds of a player's own actions (FLOW-11): picking an item up, throwing it, dashing. Local to each
    /// machine, from what is already synced (the held item, the throw message, the dash seen in the movement), so
    /// every machine hears every player without network data. Putting an item down is heard from the counter (or the
    /// item landing), a crate from the crate, a fall from <see cref="PlayerFall"/>.
    /// </summary>
    [RequireComponent(typeof(PlayerHands))]
    public class PlayerSounds : MonoBehaviour
    {
        [Tooltip("An item taken less than this (seconds) after it appeared came out of a crate or a pile: that one " +
                 "makes the sound.")]
        [SerializeField, Min(0f)] private float _newItemTime = 0.4f;

        private PlayerHands _hands;
        private PlayerBodyMotion _body;
        private NetworkItem _lastHeld;
        private bool _wasDashing;

        private void Awake()
        {
            _hands = GetComponent<PlayerHands>();
            _body = GetComponent<PlayerBodyMotion>();
        }

        private void OnEnable()
        {
            _hands.Thrown += HandleThrown;
        }

        private void OnDisable()
        {
            _hands.Thrown -= HandleThrown;
            _lastHeld = null;
        }

        private void HandleThrown()
        {
            AudioManager.PlayAt(Sfx.PlayerThrow, transform.position);
        }

        private void LateUpdate()
        {
            var held = _hands.IsSpawned ? _hands.HeldItem : null;
            if (held != _lastHeld)
            {
                if (held != null && !IsNew(held))
                {
                    AudioManager.PlayAt(Sfx.PlayerPickup, held.transform.position);
                }
                _lastHeld = held;
            }

            var dashing = _body != null && _body.isActiveAndEnabled && _body.IsDashing;
            if (dashing && !_wasDashing)
            {
                AudioManager.PlayAt(Sfx.PlayerDash, transform.position);
            }
            _wasDashing = dashing;
        }

        private bool IsNew(NetworkItem item)
        {
            return item.TryGetComponent<ItemSounds>(out var sounds) && Time.time - sounds.AppearedAt < _newItemTime;
        }
    }
}

using System.Collections.Generic;
using OverSmithed.Core;
using Unity.Netcode;
using UnityEngine;

namespace OverSmithed.Players
{
    /// <summary>
    /// Falling off the map. The host watches every player (their position comes from their own machine): a player
    /// below <see cref="FallLimit.Height"/> is "out": hidden with a poof, the carried item is lost, and they can't
    /// act. After <see cref="_respawnDelay"/> the host asks the owner machine to put the player back at its spawn
    /// point; once the host sees them there, they are back (poof, then they blink for a moment).
    /// </summary>
    [RequireComponent(typeof(NetworkPlayer))]
    public class PlayerFall : NetworkBehaviour
    {
        [Tooltip("Time (seconds) between falling out and coming back.")]
        [SerializeField] private float _respawnDelay = 3f;
        [Tooltip("Time (seconds) the player blinks after coming back.")]
        [SerializeField] private float _blinkTime = 1.5f;
        [Tooltip("Time (seconds) of one blink (shown, then hidden).")]
        [SerializeField] private float _blinkPeriod = 0.16f;
        [Tooltip("The player's visual: hidden while out, blinks after coming back.")]
        [SerializeField] private Transform _visualRoot;
        [Tooltip("Small cloud played where the player disappears and where they come back.")]
        [SerializeField] private ParticleSystem _poofPrefab;
        [Tooltip("Owner safety: not out but still under the fall height for this long (seconds): the owner puts the " +
                 "player back at its spawn point by itself (lost or late network message).")]
        [SerializeField] private float _ownerSafetyDelay = 2f;

        // Seconds between two full refreshes of the visual (renderers added or replaced meanwhile).
        private const float VisualRefreshPeriod = 0.5f;

        private readonly NetworkVariable<bool> _isOut = new();

        // Every machine: the spawn point (the player is spawned on it). The host sends it back there; the owner
        // uses it for its own safety net.
        private Pose _spawnPose;

        // Host only.
        private float _respawnTime;
        private bool _returning;
        private float _resendTime;

        // Owner only: since when the player is under the fall height without being out (-1 = not).
        private float _lowSince = -1f;

        // Every machine.
        private float _blinkStart = float.MinValue;
        private bool _shown = true;
        private float _nextVisualRefresh;
        private readonly List<Renderer> _renderers = new();

        /// <summary>
        /// True on every machine while the player fell off the map and waits to come back (hidden, can't act).
        /// </summary>
        public bool IsOut => _isOut.Value;

        public override void OnNetworkSpawn()
        {
            // The player is spawned on its spawn point (on every machine): it comes back there.
            _spawnPose = new Pose(transform.position, transform.rotation);
            _isOut.OnValueChanged += HandleIsOutChanged;
        }

        public override void OnNetworkDespawn()
        {
            _isOut.OnValueChanged -= HandleIsOutChanged;
        }

        // Every machine: show or hide right away, whatever arrives first (this value or the "came back" message).
        private void HandleIsOutChanged(bool previous, bool current)
        {
            _nextVisualRefresh = 0f;
        }

        private void Update()
        {
            if (!IsSpawned)
            {
                return;
            }
            if (IsOwner && !IsServer)
            {
                UpdateOwnerSafety();
            }
            if (!IsServer)
            {
                return;
            }
            var limit = FallLimit.Height;
            if (!_isOut.Value)
            {
                if (transform.position.y < limit)
                {
                    FallOut();
                }
                return;
            }
            if (!_returning)
            {
                if (Time.time >= _respawnTime)
                {
                    _returning = true;
                    SendBack();
                }
                return;
            }
            // The owner moved the player back: the host sees it once the new position arrives.
            if (transform.position.y > limit + 1f)
            {
                _returning = false;
                _isOut.Value = false;
                CameBackRpc(transform.position);
            }
            else if (Time.time >= _resendTime)
            {
                // Lost or late answer: ask again.
                SendBack();
            }
        }

        // Owner on a client machine: the host decides falls, but if its "go back" message was lost or came in the
        // wrong order, the player could stay under the map while the host thinks it is back. Not out, yet still under
        // the fall height for a while: go back to the spawn point by ourselves (the host then sees us there).
        private void UpdateOwnerSafety()
        {
            if (_isOut.Value || transform.position.y >= FallLimit.Height)
            {
                _lowSince = -1f;
                return;
            }
            if (_lowSince < 0f)
            {
                _lowSince = Time.time;
                return;
            }
            if (Time.time - _lowSince >= _ownerSafetyDelay)
            {
                _lowSince = -1f;
                MoveToSpawn(_spawnPose.position, _spawnPose.rotation);
            }
        }

        // Owner: movement belongs to this machine.
        private void MoveToSpawn(Vector3 position, Quaternion rotation)
        {
            if (TryGetComponent<PlayerMovement>(out var movement))
            {
                movement.Teleport(position, rotation);
            }
        }

        // Host.
        private void FallOut()
        {
            _isOut.Value = true;
            _returning = false;
            _respawnTime = Time.time + _respawnDelay;
            if (TryGetComponent<PlayerHands>(out var hands))
            {
                hands.LoseHeldItem();
            }
            FellOutRpc(transform.position);
        }

        // Host.
        private void SendBack()
        {
            _resendTime = Time.time + 1f;
            MoveBackRpc(_spawnPose.position, _spawnPose.rotation);
        }

        // Run on the owner machine: movement belongs to it.
        [Rpc(SendTo.Owner)]
        private void MoveBackRpc(Vector3 position, Quaternion rotation)
        {
            _spawnPose = new Pose(position, rotation);
            MoveToSpawn(position, rotation);
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void FellOutRpc(Vector3 position)
        {
            Poof(position);
            AudioManager.PlayAt(Sfx.PlayerFall, position);
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void CameBackRpc(Vector3 position)
        {
            Poof(position);
            AudioManager.PlayAt(Sfx.PlayerRespawn, position);
            _blinkStart = Time.time;
            _nextVisualRefresh = 0f;
            // The host sees the owner back at the spawn point; if the owner itself is still under the map (the move
            // was lost), it goes there now so both machines agree.
            if (IsOwner && transform.position.y < FallLimit.Height + 1f)
            {
                MoveToSpawn(_spawnPose.position, _spawnPose.rotation);
            }
        }

        private void Poof(Vector3 position)
        {
            if (_poofPrefab != null)
            {
                Instantiate(_poofPrefab, position + Vector3.up * 0.8f, Quaternion.identity);
            }
        }

        // Every machine: hidden while out, blinking just after coming back.
        private void LateUpdate()
        {
            var sinceBack = Time.time - _blinkStart;
            var blinking = sinceBack < _blinkTime && Mathf.Repeat(sinceBack, _blinkPeriod) > _blinkPeriod * 0.5f;
            var show = !(IsSpawned && _isOut.Value) && !blinking;
            // Also applied again now and then: a renderer added or replaced while hidden (skin change) must not stay
            // in the wrong state, which would leave the player invisible.
            if (show == _shown && Time.unscaledTime < _nextVisualRefresh)
            {
                return;
            }
            _shown = show;
            _nextVisualRefresh = Time.unscaledTime + VisualRefreshPeriod;
            if (_visualRoot == null)
            {
                return;
            }
            // Asked again each time: the skin visual under the root may have been replaced.
            _visualRoot.GetComponentsInChildren(true, _renderers);
            foreach (var renderer in _renderers)
            {
                if (renderer.enabled != show)
                {
                    renderer.enabled = show;
                }
            }
        }
    }
}

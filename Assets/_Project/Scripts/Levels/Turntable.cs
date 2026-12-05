using System.Collections.Generic;
using OverSmithed.Counters;
using OverSmithed.Items;
using OverSmithed.Players;
using Unity.Netcode;
using UnityEngine;

namespace OverSmithed.Levels
{
    /// <summary>
    /// A big turning plank in the middle of the room (Castle Forge level) with stations on its two sides. The room is cut
    /// in two (players never cross: the plank, its pit and the molten channel have PlayerBarrier walls; the plank's own
    /// barrier turns with it). During the shift the
    /// plate makes a half turn every <see cref="_interval"/> seconds, so the stations facing the left side now face the
    /// right side and the other way round.
    /// Every machine turns it the same way from the shift time (<see cref="ShiftTimer.TimeLeft"/> is already synced),
    /// nothing new goes on the network.
    /// <list type="bullet">
    /// <item>Host: items lying on the plate's counters / stations and free items on the plate turn with it
    /// (their NetworkTransform sends it to the other machines).</item>
    /// </list>
    /// <item>Players of this machine in the plank's way while it turns are pushed out of it (their movement is theirs).</item>
    /// The stations must be children of this object; this object's position is the center of the plate.
    /// Looks (local): glow renderers pulse during the warning and shine while it turns.
    /// </summary>
    public class Turntable : MonoBehaviour
    {
        [Header("Rhythm (seconds of the shift)")]
        [SerializeField, Min(1f)] private float _firstTurnAt = 30f;
        [SerializeField, Min(1f)] private float _interval = 30f;
        [Tooltip("Bell, glow and gears before a turn.")]
        [SerializeField, Min(0f)] private float _warningTime = 4f;
        [Tooltip("Time of one half turn.")]
        [SerializeField, Min(0.1f)] private float _turnTime = 2.5f;
        [Tooltip("Degrees per turn (180 = half turn: what was on the left goes to the right).")]
        [SerializeField] private float _turnAngle = 180f;

        [Header("Plate")]
        [Tooltip("Free items are looked for closer than this to the center (m); those on the plank turn with it.")]
        [SerializeField, Min(0.1f)] private float _radius = 2.95f;
        [Tooltip("Size (x, z) of the plank: players inside it while it turns are pushed out.")]
        [SerializeField] private Vector2 _plankSize = new(4f, 2f);

        [Header("Looks (local)")]
        [Tooltip("Glowing lines (URP Unlit material, _BaseColor).")]
        [SerializeField] private Renderer[] _glowRenderers;
        [SerializeField, ColorUsage(false, true)] private Color _restGlow = new(0.5f, 0.12f, 0.03f);
        [SerializeField, ColorUsage(false, true)] private Color _warnGlow = new(4f, 1.4f, 0.3f);
        [Tooltip("Played on the rim when a turn starts.")]
        [SerializeField] private GameObject _puffPrefab;
        [SerializeField, Min(0.1f)] private float _puffScale = 1.2f;

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly Collider[] Hits = new Collider[64];

        private readonly List<Counter> _counters = new();
        private readonly List<(Transform target, Vector3 position, Quaternion rotation)> _riders = new();
        private readonly HashSet<NetworkItem> _seenItems = new();
        private MaterialPropertyBlock _block;
        private Quaternion _baseRotation;
        private float _angle;
        private bool _wasTurning;

        public static Turntable Current { get; private set; }

        /// <summary>Seconds of the shift played (0 before it starts, frozen once it ended).</summary>
        public static float Elapsed
        {
            get
            {
                var timer = ShiftTimer.Current;
                if (timer == null || !timer.IsSpawned)
                {
                    return 0f;
                }
                return timer.State switch
                {
                    ShiftState.Playing => Mathf.Max(0f, timer.Duration - timer.TimeLeft),
                    ShiftState.Ended => timer.Duration,
                    _ => 0f,
                };
            }
        }

        private static float Duration => ShiftTimer.Current != null ? ShiftTimer.Current.Duration : float.MaxValue;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Current = null;
        }

        private void Awake()
        {
            _block = new MaterialPropertyBlock();
            _baseRotation = transform.rotation;
            GetComponentsInChildren(true, _counters);
        }

        private void OnEnable()
        {
            Current = this;
        }

        private void OnDisable()
        {
            if (Current == this)
            {
                Current = null;
            }
        }

        /// <summary>
        /// State now: <paramref name="warning"/> 0..1 while a turn is close, <paramref name="turning"/> while it turns.
        /// True if either.
        /// </summary>
        public bool IsBusy(out float warning, out bool turning)
        {
            Evaluate(Elapsed, out _, out warning, out turning);
            return turning || warning > 0f;
        }

        // Angle of the plate at this shift time, and the warning / turning state.
        private void Evaluate(float time, out float angle, out float warning, out bool turning)
        {
            angle = 0f;
            warning = 0f;
            turning = false;
            if (time <= 0f)
            {
                return;
            }
            var duration = Duration;
            var done = 0;
            var start = _firstTurnAt;
            while (start < duration && start <= time)
            {
                var t = (time - start) / _turnTime;
                if (t < 1f)
                {
                    angle = (done + Ease(t)) * _turnAngle;
                    turning = true;
                    return;
                }
                done++;
                start += _interval;
            }
            angle = done * _turnAngle;
            // The next turn: warning before it.
            if (start < duration)
            {
                var left = start - time;
                if (left < _warningTime)
                {
                    warning = 1f - left / Mathf.Max(0.01f, _warningTime);
                }
            }
        }

        private void Update()
        {
            Evaluate(Elapsed, out var angle, out var warning, out var turning);
            if (!Mathf.Approximately(angle, _angle))
            {
                Turn(angle);
                PushPlayers();
            }
            UpdateLooks(warning, turning);
        }

        private void Turn(float angle)
        {
            var center = transform.position;
            var delta = Quaternion.Euler(0f, angle - _angle, 0f);
            _riders.Clear();
            _seenItems.Clear();

            // Host: items on the plate's counters, and free items lying on the plate.
            var networkManager = NetworkManager.Singleton;
            if (networkManager != null && networkManager.IsServer)
            {
                foreach (var counter in _counters)
                {
                    var item = counter != null ? counter.Item : null;
                    if (item != null && _seenItems.Add(item))
                    {
                        _riders.Add((item.transform, item.transform.position, item.transform.rotation));
                    }
                }
                var count = Physics.OverlapSphereNonAlloc(center + Vector3.up * 0.5f, _radius, Hits, ~0,
                    QueryTriggerInteraction.Ignore);
                for (var i = 0; i < count; i++)
                {
                    var item = Hits[i].GetComponentInParent<NetworkItem>();
                    if (item != null && item.IsSpawned && item.HasPhysics && item.transform.parent == null
                        && IsOnPlate(item.transform.position) && _seenItems.Add(item))
                    {
                        _riders.Add((item.transform, item.transform.position, item.transform.rotation));
                    }
                }
            }

            _angle = angle;
            transform.rotation = Quaternion.Euler(0f, angle, 0f) * _baseRotation;

            foreach (var (target, position, rotation) in _riders)
            {
                if (target == null)
                {
                    continue;
                }
                var newPosition = center + delta * (position - center);
                var newRotation = delta * rotation;
                if (target.TryGetComponent<Rigidbody>(out var body) && !body.isKinematic)
                {
                    body.position = newPosition;
                    body.rotation = newRotation;
                    target.SetPositionAndRotation(newPosition, newRotation);
                    body.linearVelocity = delta * body.linearVelocity;
                }
                else
                {
                    target.SetPositionAndRotation(newPosition, newRotation);
                }
            }
            Physics.SyncTransforms();
        }

        // Players of this machine inside the plank (after it moved) step out of it the short way.
        private void PushPlayers()
        {
            foreach (var player in NetworkPlayer.Spawned)
            {
                if (player == null || !player.IsOwner || player.IsOut
                    || !player.TryGetComponent<PlayerMovement>(out var movement)
                    || !player.TryGetComponent<CharacterController>(out var controller))
                {
                    continue;
                }
                var local = transform.InverseTransformPoint(player.transform.position);
                var hx = _plankSize.x * 0.5f + controller.radius + 0.02f;
                var hz = _plankSize.y * 0.5f + controller.radius + 0.02f;
                if (Mathf.Abs(local.x) >= hx || Mathf.Abs(local.z) >= hz)
                {
                    continue;
                }
                var dx = hx - Mathf.Abs(local.x);
                var dz = hz - Mathf.Abs(local.z);
                var exit = dx < dz
                    ? new Vector3(Mathf.Sign(local.x) * dx, 0f, 0f)
                    : new Vector3(0f, 0f, Mathf.Sign(local.z) * dz);
                movement.Nudge(transform.TransformVector(exit));
            }
        }

        // On the plank (local rectangle, before it turns this frame).
        private bool IsOnPlate(Vector3 position)
        {
            var local = transform.InverseTransformPoint(position);
            return local.y < 1.2f && local.y > -0.5f
                && Mathf.Abs(local.x) < _plankSize.x * 0.5f && Mathf.Abs(local.z) < _plankSize.y * 0.5f;
        }

        private void UpdateLooks(float warning, bool turning)
        {
            if (_glowRenderers != null && _glowRenderers.Length > 0)
            {
                Color color;
                if (turning)
                {
                    color = _warnGlow;
                }
                else if (warning > 0f)
                {
                    // Pulses faster as the turn gets close.
                    var pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * Mathf.Lerp(6f, 18f, warning));
                    color = Color.Lerp(_restGlow, _warnGlow, pulse * Mathf.Lerp(0.5f, 1f, warning));
                }
                else
                {
                    color = _restGlow;
                }
                _block.SetColor(BaseColorId, color);
                foreach (var glow in _glowRenderers)
                {
                    if (glow != null)
                    {
                        glow.SetPropertyBlock(_block);
                    }
                }
            }
            if (turning && !_wasTurning && _puffPrefab != null)
            {
                for (var i = 0; i < 8; i++)
                {
                    var a = i * Mathf.PI * 2f / 8f;
                    var point = transform.position + new Vector3(Mathf.Cos(a), 0.05f, Mathf.Sin(a)) * _radius;
                    point.y = transform.position.y + 0.05f;
                    var puff = Instantiate(_puffPrefab, point, Quaternion.identity);
                    puff.transform.localScale *= _puffScale;
                    Destroy(puff, 3f);
                }
            }
            _wasTurning = turning;
        }

        // Slow start, slow end.
        private static float Ease(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * t * (t * (6f * t - 15f) + 10f);
        }

#if UNITY_EDITOR
        private void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(1f, 0.5f, 0.1f, 0.9f);
            const int segments = 48;
            for (var i = 0; i < segments; i++)
            {
                var a0 = i * Mathf.PI * 2f / segments;
                var a1 = (i + 1) * Mathf.PI * 2f / segments;
                Gizmos.DrawLine(transform.position + new Vector3(Mathf.Cos(a0), 0f, Mathf.Sin(a0)) * _radius,
                    transform.position + new Vector3(Mathf.Cos(a1), 0f, Mathf.Sin(a1)) * _radius);
            }
        }
#endif
    }
}

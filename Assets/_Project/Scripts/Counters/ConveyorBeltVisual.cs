using System.Collections.Generic;
using UnityEngine;

namespace OverSmithed.Counters
{
    /// <summary>
    /// Scrolls the slats of a conveyor belt toward its front at the belt's speed, so players see which way it goes.
    /// The slats come out from under the back roller and go under the front one (they shrink there instead of popping).
    /// Local look only: every machine scrolls its own slats, the belt always runs (even when its item waits).
    /// </summary>
    public class ConveyorBeltVisual : MonoBehaviour
    {
        [SerializeField] private ConveyorBelt _belt;
        [Tooltip("The slats (children placed along local Z). Their spacing is the track length / their count.")]
        [SerializeField] private List<Transform> _slats = new();
        [Tooltip("Slats move from -Track/2 to +Track/2 (local Z, meters).")]
        [SerializeField] private float _track = 0.96f;
        [Tooltip("Near each end (meters) a slat gets thinner, going under the roller.")]
        [SerializeField] private float _hiddenEnd = 0.08f;
        [Tooltip("Side edges (local -X and +X). An edge is hidden when another belt brings items in from that side " +
                 "(a corner), so it does not look like a wall.")]
        [SerializeField] private GameObject _leftEdge;
        [SerializeField] private GameObject _rightEdge;

        private static readonly Collider[] Hits = new Collider[8];
        private readonly List<Vector3> _baseScales = new();
        private float _offset;

        private void Awake()
        {
            foreach (var slat in _slats)
            {
                _baseScales.Add(slat != null ? slat.localScale : Vector3.one);
            }
        }

        private void Start()
        {
            RefreshEdges();
            // Belts spawned at run time may appear a bit later around this one.
            Invoke(nameof(RefreshEdges), 0.5f);
        }

        private void RefreshEdges()
        {
            if (_leftEdge != null)
            {
                _leftEdge.SetActive(!FedFrom(-transform.right));
            }
            if (_rightEdge != null)
            {
                _rightEdge.SetActive(!FedFrom(transform.right));
            }
        }

        // True if the belt next to this one on that side carries its items into this one.
        private bool FedFrom(Vector3 side)
        {
            var count = Physics.OverlapBoxNonAlloc(transform.position + side + Vector3.up * 0.4f, Vector3.one * 0.2f,
                Hits, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
            for (var i = 0; i < count; i++)
            {
                var other = Hits[i].GetComponentInParent<ConveyorBelt>();
                if (other != null && other != _belt && Vector3.Dot(other.transform.forward, -side) > 0.5f)
                {
                    return true;
                }
            }
            return false;
        }

        private void Update()
        {
            if (_belt == null || _slats.Count == 0 || _track <= 0f)
            {
                return;
            }
            // Game time: a local pause stops the belts too.
            _offset = Mathf.Repeat(_offset + _belt.Speed * Time.deltaTime, _track);
            var spacing = _track / _slats.Count;
            var half = _track * 0.5f;
            for (var i = 0; i < _slats.Count; i++)
            {
                var slat = _slats[i];
                if (slat == null)
                {
                    continue;
                }
                var z = Mathf.Repeat(_offset + i * spacing, _track) - half;
                var position = slat.localPosition;
                position.z = z;
                slat.localPosition = position;
                // 0 at the very end, 1 once clear of the roller.
                var visible = Mathf.Clamp01((half - Mathf.Abs(z)) / Mathf.Max(0.001f, _hiddenEnd));
                var scale = _baseScales[i];
                scale.z *= visible;
                slat.localScale = scale;
            }
        }
    }
}

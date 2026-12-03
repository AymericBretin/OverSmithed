using UnityEngine;

namespace OverSmithed.Effects
{
    /// <summary>
    /// Decor that floats in the air (Floating Islands level): bobs slowly up and down and sways a little.
    /// Local to each machine, no network data: only decor (never put it on something players stand on).
    /// </summary>
    public class FloatBob : MonoBehaviour
    {
        [SerializeField, Min(0f)] private float _height = 0.25f;
        [SerializeField, Min(0.5f)] private float _period = 5f;
        [Tooltip("Small tilt back and forth (degrees).")]
        [SerializeField, Min(0f)] private float _sway = 1.5f;
        [Tooltip("Slow turn around the vertical axis (degrees per second, 0 = none).")]
        [SerializeField] private float _spin;

        private Vector3 _basePosition;
        private Quaternion _baseRotation;
        private float _phase;

        private void Awake()
        {
            _basePosition = transform.localPosition;
            _baseRotation = transform.localRotation;
            // Each object starts at another point of the wave, so they don't move together.
            _phase = Mathf.Repeat(_basePosition.x * 0.37f + _basePosition.z * 0.61f, 1f) * Mathf.PI * 2f;
        }

        private void Update()
        {
            var t = Time.time * Mathf.PI * 2f / _period + _phase;
            transform.localPosition = _basePosition + Vector3.up * (Mathf.Sin(t) * _height);
            var tilt = Quaternion.Euler(Mathf.Sin(t * 0.7f) * _sway, Time.time * _spin, Mathf.Cos(t * 0.8f) * _sway);
            transform.localRotation = _baseRotation * tilt;
        }
    }
}

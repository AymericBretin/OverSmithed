using UnityEngine;

namespace OverSmithed.Levels
{
    /// <summary>
    /// Decor driven by the <see cref="Turntable"/> (looks only, local): a gear that turns faster while the plate is
    /// about to turn and while it turns, or a bell that swings during the warning.
    /// </summary>
    public class MechanismGear : MonoBehaviour
    {
        public enum Mode
        {
            Spin,
            Swing,
        }

        [SerializeField] private Mode _mode = Mode.Spin;
        [Tooltip("Local axis of the spin / swing.")]
        [SerializeField] private Vector3 _axis = Vector3.forward;
        [Tooltip("Spin: degrees per second while busy (negative = other way). Swing: max angle.")]
        [SerializeField] private float _speed = 90f;
        [Tooltip("Spin: degrees per second when the room is quiet.")]
        [SerializeField] private float _idleSpeed = 4f;
        [Tooltip("Swing: swings per second.")]
        [SerializeField, Min(0f)] private float _swingRate = 1.6f;

        private Quaternion _base;
        private float _angle;
        private float _current;
        private float _swing;

        private void Awake()
        {
            _base = transform.localRotation;
        }

        private void Update()
        {
            var turntable = Turntable.Current;
            var busy = false;
            var warning = 0f;
            var moving = false;
            if (turntable != null)
            {
                busy = turntable.IsBusy(out warning, out moving);
            }
            var dt = Time.deltaTime;
            if (_mode == Mode.Spin)
            {
                var target = moving ? _speed : busy ? _speed * 0.45f : _idleSpeed * Mathf.Sign(_speed);
                _current = Mathf.Lerp(_current, target, 1f - Mathf.Exp(-4f * dt));
                _angle += _current * dt;
            }
            else
            {
                var target = busy ? 1f : 0f;
                _swing = Mathf.MoveTowards(_swing, target, dt * (busy ? 2f : 0.5f));
                _angle = Mathf.Sin(Time.time * _swingRate * Mathf.PI * 2f) * _speed * _swing;
            }
            transform.localRotation = _base * Quaternion.AngleAxis(_angle, _axis);
        }
    }
}

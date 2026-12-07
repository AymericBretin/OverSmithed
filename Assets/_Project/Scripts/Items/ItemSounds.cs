using OverSmithed.Core;
using UnityEngine;

namespace OverSmithed.Items
{
    /// <summary>
    /// The sound (and a small dust puff) of a free item that lands (dropped, thrown, fallen off a belt), by what it is
    /// made of (<see cref="ItemDefinition.SoundMaterial"/>), louder when it falls faster. Every machine watches the item's
    /// synced position, so everyone hears it without network data. Also remembers when the item appeared (an item
    /// taken right after it appeared came out of a crate).
    /// </summary>
    [RequireComponent(typeof(NetworkItem))]
    public class ItemSounds : MonoBehaviour
    {
        [Tooltip("A fall counts only from this speed (m/s): small moves (put on a counter, synced jitter) are silent.")]
        [SerializeField, Min(0f)] private float _minFallSpeed = 1.8f;
        [Tooltip("A fall counts only from this height (m).")]
        [SerializeField, Min(0f)] private float _minFallHeight = 0.2f;
        [Tooltip("Speed (m/s) of the loudest landing.")]
        [SerializeField, Min(0.1f)] private float _loudSpeed = 7f;
        [Tooltip("Optional small dust puff (3D particles, destroys itself) played where the item lands, bigger when " +
                 "it falls faster.")]
        [SerializeField] private ParticleSystem _landPuff;

        private NetworkItem _item;
        private bool _hasLast;
        private float _lastY;
        private bool _falling;
        private float _fallTop;
        private float _fallSpeed;

        /// <summary>Local time when the item appeared on this machine.</summary>
        public float AppearedAt { get; private set; }

        private void Awake()
        {
            _item = GetComponent<NetworkItem>();
        }

        private void OnEnable()
        {
            AppearedAt = Time.time;
            _hasLast = false;
            _falling = false;
        }

        private void LateUpdate()
        {
            // Carried (child of a player) or not on the network: no fall.
            var deltaTime = Time.deltaTime;
            if (!_item.IsSpawned || transform.parent != null)
            {
                _hasLast = false;
                _falling = false;
                return;
            }
            if (deltaTime <= 0f)
            {
                return;
            }
            var y = transform.position.y;
            if (!_hasLast)
            {
                _hasLast = true;
                _lastY = y;
                return;
            }
            var verticalSpeed = (y - _lastY) / deltaTime;
            if (verticalSpeed < -0.5f)
            {
                if (!_falling)
                {
                    _falling = true;
                    _fallTop = _lastY;
                    _fallSpeed = 0f;
                }
                _fallSpeed = Mathf.Max(_fallSpeed, -verticalSpeed);
            }
            else if (_falling && verticalSpeed > -0.2f)
            {
                // Stopped (or bounced): it hit something.
                _falling = false;
                var definition = _item.Definition;
                if (definition != null && _fallTop - y >= _minFallHeight && _fallSpeed >= _minFallSpeed)
                {
                    var strength = Mathf.InverseLerp(_minFallSpeed, _loudSpeed, _fallSpeed);
                    AudioManager.PlayAt(definition.ImpactSound, transform.position, Mathf.Lerp(0.5f, 1f, strength),
                        Mathf.Lerp(1.05f, 0.9f, strength));
                    if (_landPuff != null)
                    {
                        var puff = Instantiate(_landPuff, transform.position + Vector3.up * 0.05f, Quaternion.identity);
                        puff.transform.localScale *= Mathf.Lerp(0.6f, 1.1f, strength);
                    }
                }
            }
            _lastY = y;
        }
    }
}

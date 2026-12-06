using OverSmithed.Core;
using OverSmithed.Counters;
using OverSmithed.Crafting;
using OverSmithed.Effects;
using OverSmithed.Items;
using UnityEngine;

namespace OverSmithed.Orders
{
    /// <summary>
    /// Where delivered trays come back WORN (a station of its own, put next to the <see cref="DeliveryPoint"/>).
    /// Players can only take trays from it: it holds nothing but worn trays (a worn tray put back joins the pile), so
    /// nobody can block the returns with another item. A thrown item that is not a worn tray bounces off.
    /// Host rules come from <see cref="Counter"/>; the hatch flap and the bounce are local looks.
    /// </summary>
    public class TrayReturn : Counter
    {
        [Header("Looks")]
        [Tooltip("Where a returning tray appears (the hatch): it then slides down onto the shelf.")]
        [SerializeField] private Transform _arrivalPoint;
        [Tooltip("The hatch flap: swings open when a tray comes back.")]
        [SerializeField] private Transform _flap;
        [SerializeField] private float _flapOpenAngle = 70f;
        [SerializeField] private float _flapTime = 0.6f;

        private Quaternion _flapClosed;
        private float _flapTimer = -1f;

        /// <summary>Where a returning tray is created, so every machine sees it slide out of the hatch.</summary>
        public Vector3 ArrivalPosition => _arrivalPoint != null ? _arrivalPoint.position : ItemPoint.position;

        protected override void Awake()
        {
            base.Awake();
            if (_flap != null)
            {
                _flapClosed = _flap.localRotation;
            }
        }

        // Only worn trays (a worn pile only absorbs empty worn trays, see Tray.CanAbsorb).
        protected override bool Accepts(NetworkItem item)
        {
            return item != null && item.TryGetComponent<Tray>(out var tray) && tray.IsWorn;
        }

        // The returning tray has its own sound (PlayArrival).
        protected override bool PlaysPlaceSound => false;

        /// <summary>Every machine: a worn tray just came back (called by the delivery point's RPC).</summary>
        public void PlayArrival()
        {
            _flapTimer = 0f;
            AudioManager.PlayAt(Sfx.TrayReturn, ArrivalPosition, 0.8f, 1f, 0.15f);
            if (TryGetComponent<SquashBounce>(out var bounce))
            {
                bounce.Play(0.25f);
            }
        }

        protected override void Update()
        {
            base.Update();
            if (_flap == null || _flapTimer < 0f)
            {
                return;
            }
            _flapTimer += Time.deltaTime;
            var t = Mathf.Clamp01(_flapTimer / _flapTime);
            // Opens fast, swings back with a small bounce.
            var open = t < 0.25f ? t / 0.25f : Mathf.Cos((t - 0.25f) / 0.75f * Mathf.PI * 2.5f) * (1f - t) * 1.33f;
            _flap.localRotation = _flapClosed * Quaternion.Euler(-_flapOpenAngle * Mathf.Clamp(open, -0.2f, 1f), 0f, 0f);
            if (t >= 1f)
            {
                _flap.localRotation = _flapClosed;
                _flapTimer = -1f;
            }
        }
    }
}

using System.Collections.Generic;
using OverSmithed.Crafting;
using OverSmithed.Players;
using UnityEngine;

namespace OverSmithed.Orders
{
    /// <summary>
    /// Local look on the sale counter: while a player of THIS machine carries a tray that an open order wants, the
    /// counter calls for it: gold parts glow, a light pulses and the sign bobs. Reads only synced data (held item, tray
    /// result, orders), so nothing travels on the network.
    /// </summary>
    public class DeliveryReadyGlow : MonoBehaviour
    {
        [Tooltip("Renderers whose material glows (own material instances, like the furnace glow).")]
        [SerializeField] private List<Renderer> _glowRenderers = new();
        [SerializeField, ColorUsage(false, true)] private Color _glowColor = new(1.6f, 1.05f, 0.25f);
        [SerializeField] private Light _light;
        [SerializeField] private float _lightIntensity = 2.5f;
        [Tooltip("Bobs up and down while the counter calls (the sign).")]
        [SerializeField] private Transform _bobTarget;
        [SerializeField] private float _bobHeight = 0.06f;
        [SerializeField] private float _pulseSpeed = 5f;
        [SerializeField] private float _fadeTime = 0.25f;

        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private readonly List<Material> _materials = new();
        private float _amount;
        private float _time;
        private Vector3 _bobRest;

        private void Awake()
        {
            foreach (var target in _glowRenderers)
            {
                if (target == null)
                {
                    continue;
                }
                var material = target.material;
                material.EnableKeyword("_EMISSION");
                material.SetColor(EmissionColorId, Color.black);
                _materials.Add(material);
            }
            if (_bobTarget != null)
            {
                _bobRest = _bobTarget.localPosition;
            }
            if (_light != null)
            {
                _light.enabled = false;
            }
        }

        private void OnDestroy()
        {
            foreach (var material in _materials)
            {
                Destroy(material);
            }
        }

        private void Update()
        {
            var wanted = IsReadyTrayCarriedHere() ? 1f : 0f;
            _amount = Mathf.MoveTowards(_amount, wanted, Time.deltaTime / Mathf.Max(0.01f, _fadeTime));
            _time = _amount > 0f ? _time + Time.deltaTime : 0f;
            var pulse = _amount * (0.55f + 0.45f * Mathf.Sin(_time * _pulseSpeed));
            foreach (var material in _materials)
            {
                material.SetColor(EmissionColorId, _glowColor * pulse);
            }
            if (_light != null)
            {
                _light.enabled = pulse > 0.01f;
                _light.intensity = _lightIntensity * pulse;
            }
            if (_bobTarget != null)
            {
                _bobTarget.localPosition = _bobRest + Vector3.up * (_bobHeight * _amount * Mathf.Abs(Mathf.Sin(_time * _pulseSpeed * 0.5f)));
            }
        }

        // True if a player of this machine holds a tray whose item an open order still waits for.
        private static bool IsReadyTrayCarriedHere()
        {
            var orders = OrderManager.Current;
            if (orders == null || !orders.IsSpawned || orders.Count == 0)
            {
                return false;
            }
            foreach (var player in NetworkPlayer.Spawned)
            {
                if (player == null || !player.IsOwner || !player.TryGetComponent<PlayerHands>(out var hands))
                {
                    continue;
                }
                var held = hands.HeldItem;
                if (held == null || !held.TryGetComponent<Tray>(out var tray) || tray.Result == null)
                {
                    continue;
                }
                for (var i = 0; i < orders.Count; i++)
                {
                    var order = orders[i];
                    if (order.ItemId == tray.Result.Id && orders.GetRemainingPatience(order) > 0f)
                    {
                        return true;
                    }
                }
            }
            return false;
        }
    }
}

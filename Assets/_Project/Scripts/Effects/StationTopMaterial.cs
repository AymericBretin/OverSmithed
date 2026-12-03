using UnityEngine;

namespace OverSmithed.Effects
{
    /// <summary>
    /// The wood of a station's top boards, chosen per level: stations are the same in every level, but the counters
    /// around them change, so the top can take the counters' wood (in the Village: the KayKit plank material, like the
    /// counters). Change <see cref="_material"/> on the station instance in a level scene to match that level.
    /// Local look only (no network data). Applied in the editor when the field changes, and again at Awake.
    /// </summary>
    public class StationTopMaterial : MonoBehaviour
    {
        [Tooltip("Renderers of the top boards (the model's '_Top' object).")]
        [SerializeField] private Renderer[] _targets = new Renderer[0];
        [Tooltip("Wood of the top boards. Use the material of this level's counter planks (Village: Wood_Plank 'resource').")]
        [SerializeField] private Material _material;

        public Material Material => _material;

        private void Awake()
        {
            Apply();
        }

        /// <summary>Puts the chosen material on every top renderer.</summary>
        public void Apply()
        {
            if (_material == null)
            {
                return;
            }
            foreach (var target in _targets)
            {
                if (target != null && target.sharedMaterial != _material)
                {
                    target.sharedMaterial = _material;
#if UNITY_EDITOR
                    if (!Application.isPlaying)
                    {
                        UnityEditor.PrefabUtility.RecordPrefabInstancePropertyModifications(target);
                    }
#endif
                }
            }
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            // Not inside OnValidate itself: changing another component there logs warnings.
            UnityEditor.EditorApplication.delayCall += () =>
            {
                if (this != null)
                {
                    Apply();
                }
            };
        }
#endif
    }
}

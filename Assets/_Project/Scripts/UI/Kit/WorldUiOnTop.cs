using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace OverSmithed.UI
{
    /// <summary>
    /// Draws a World Space canvas over the 3D scene: its images and texts ignore the depth of the decor, so a torch or
    /// a wall behind a station never cuts through the panel above it. Put it on the canvas root; it applies at Awake to
    /// every graphic under it (inactive templates too, so their copies keep it).
    /// Local look only.
    /// </summary>
    public class WorldUiOnTop : MonoBehaviour
    {
        private static Material _imageMaterial;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _imageMaterial = null;
        }

        private void Awake()
        {
            foreach (var graphic in GetComponentsInChildren<Graphic>(true))
            {
                Apply(graphic);
            }
        }

        /// <summary>
        /// Draws <paramref name="graphic"/> over the decor like the rest of its canvas, for a graphic made after Awake
        /// (the step icons of a station's bar). Nothing if the graphic is not under a WorldUiOnTop canvas.
        /// </summary>
        public static void ApplyIfOnTop(Graphic graphic)
        {
            if (graphic != null && graphic.GetComponentInParent<WorldUiOnTop>(true) != null)
            {
                Apply(graphic);
            }
        }

        private static void Apply(Graphic graphic)
        {
            if (graphic is TMP_Text text)
            {
                // Instance of the font material (only this text changes).
                text.fontMaterial.SetFloat("unity_GUIZTestMode", (float)CompareFunction.Always);
            }
            else
            {
                graphic.material = ImageMaterial();
            }
        }

        // One shared copy of the default UI material that always passes the depth test.
        private static Material ImageMaterial()
        {
            if (_imageMaterial == null)
            {
                _imageMaterial = new Material(Graphic.defaultGraphicMaterial) { name = "UI World On Top" };
                _imageMaterial.SetFloat("unity_GUIZTestMode", (float)CompareFunction.Always);
            }
            return _imageMaterial;
        }
    }
}

using OverSmithed.UI;
using UnityEditor;
using UnityEngine;

namespace OverSmithed.Editor
{
    /// <summary>
    /// Menu toggle for the edit mode preview of <see cref="FaceCamera"/> (station bars turned like the game camera).
    /// Off by default: the preview turns the bars every frame, which makes them and the handles of a selected station
    /// shake in the Scene view.
    /// </summary>
    public static class FaceCameraPreviewMenu
    {
        private const string MenuPath = "OverSmithed/Preview Station Bars In Scene";

        [MenuItem(MenuPath, priority = 120)]
        private static void Toggle()
        {
            EditorPrefs.SetBool(FaceCamera.PreviewPrefKey, !EditorPrefs.GetBool(FaceCamera.PreviewPrefKey, false));
            // Turn them off and on so they (un)subscribe with the new setting.
            foreach (var face in Object.FindObjectsByType<FaceCamera>(FindObjectsInactive.Exclude))
            {
                if (!face.enabled)
                {
                    continue;
                }
                face.enabled = false;
                face.enabled = true;
            }
            SceneView.RepaintAll();
        }

        [MenuItem(MenuPath, true)]
        private static bool ToggleValidate()
        {
            Menu.SetChecked(MenuPath, EditorPrefs.GetBool(FaceCamera.PreviewPrefKey, false));
            return !Application.isPlaying;
        }
    }
}

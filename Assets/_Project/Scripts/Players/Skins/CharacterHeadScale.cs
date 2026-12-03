using UnityEngine;

namespace OverSmithed.Players
{
    /// <summary>
    /// Shrinks a character's big KayKit head (and what is skinned to it: helmet, hood, hat) so the camera sees what the
    /// player carries. Some accessories (the Mage's huge hat) can be shrunk more, around their own base so they stay on
    /// the head: they get their own bone, a child of the head bone. Local look only (no network data).
    /// </summary>
    [DisallowMultipleComponent]
    public class CharacterHeadScale : MonoBehaviour
    {
        [Tooltip("Size of the head bone (1 = KayKit size).")]
        [SerializeField, Range(0.5f, 1.2f)] private float _headScale = 0.85f;
        [SerializeField] private string _headBoneName = "head";
        [Tooltip("Head accessories shrunk more than the head (the Mage's hat), around the bottom of their mesh.")]
        [SerializeField] private SkinnedMeshRenderer[] _accessories = new SkinnedMeshRenderer[0];
        [Tooltip("Extra size of the accessories, on top of the head size.")]
        [SerializeField, Range(0.4f, 1.2f)] private float _accessoryScale = 1f;
        [Tooltip("Point the accessories shrink around, in head bone space (where the hat sits on the head). " +
                 "(0, 0, 0) = the bottom of the accessory's mesh.")]
        [SerializeField] private Vector3 _accessoryPivot;
        [Tooltip("Extra move of the accessories, in head bone space (e.g. up a little so the hair stays under the hat).")]
        [SerializeField] private Vector3 _accessoryOffset;

        private Transform _head;

        private void Awake()
        {
            _head = FindDeep(transform, _headBoneName);
            if (_head == null)
            {
                Debug.LogWarning($"[CharacterHeadScale] No '{_headBoneName}' bone in {name}.", this);
                return;
            }
            if (!Mathf.Approximately(_accessoryScale, 1f))
            {
                foreach (var accessory in _accessories)
                {
                    GiveOwnBone(accessory);
                }
            }
        }

        // After the Animator: the head bone keeps its animated position / rotation, only its size changes.
        private void LateUpdate()
        {
            if (_head != null)
            {
                _head.localScale = Vector3.one * _headScale;
            }
        }

        // The accessory follows a new child bone of the head instead of the head: that bone scales it around the
        // pivot (where it sits on the head).
        private void GiveOwnBone(SkinnedMeshRenderer accessory)
        {
            if (accessory == null || accessory.sharedMesh == null)
            {
                return;
            }
            var bones = accessory.bones;
            var index = System.Array.IndexOf(bones, _head);
            if (index < 0 || index >= accessory.sharedMesh.bindposes.Length)
            {
                return;
            }
            var baseInHead = _accessoryPivot;
            if (baseInHead == Vector3.zero)
            {
                var meshBounds = accessory.sharedMesh.bounds;
                var baseInMesh = new Vector3(meshBounds.center.x, meshBounds.min.y, meshBounds.center.z);
                baseInHead = accessory.sharedMesh.bindposes[index].MultiplyPoint3x4(baseInMesh);
            }
            var bone = new GameObject(accessory.name + "_Bone").transform;
            bone.SetParent(_head, false);
            // Scaling around a point p: x' = s x + (1 - s) p.
            bone.localPosition = baseInHead * (1f - _accessoryScale) + _accessoryOffset;
            bone.localRotation = Quaternion.identity;
            bone.localScale = Vector3.one * _accessoryScale;
            bones[index] = bone;
            accessory.bones = bones;
        }

        private static Transform FindDeep(Transform parent, string boneName)
        {
            foreach (Transform child in parent)
            {
                if (child.name == boneName)
                {
                    return child;
                }
                var found = FindDeep(child, boneName);
                if (found != null)
                {
                    return found;
                }
            }
            return null;
        }
    }
}

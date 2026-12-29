using UnityEngine;
using UnityEngine.Rendering;

namespace YARG.Gameplay.Visuals
{
    /// <summary>
    /// A white ring on top of a cymbal note, which means that the hi-hat is played open.
    /// </summary>
    public class OpenHiHatMarker : MonoBehaviour
    {
        private const int SEGMENTS = 40;

        // Relative to the width of the note
        private const float OUTER_RADIUS = 0.3f;
        private const float INNER_RADIUS = 0.2f;

        private const float GAP = 0.01f;

        private static readonly int _emissionColor = Shader.PropertyToID("_EmissionColor");

        private static Mesh _ring;

        private Material _material;

        /// <summary>
        /// Adds a marker on top of a note model, or returns null if the model has nothing to put it on.
        /// </summary>
        public static OpenHiHatMarker Create(NoteGroup noteGroup)
        {
            var noteTransform = noteGroup.transform;
            var renderers = noteGroup.GetComponentsInChildren<MeshRenderer>(true);
            if (renderers.Length == 0)
            {
                return null;
            }

            // Measure in the note's own space, since the highway may be placed anywhere
            var bounds = GetBounds(noteTransform, renderers[0]);
            foreach (var renderer in renderers)
            {
                bounds.Encapsulate(GetBounds(noteTransform, renderer));
            }

            var markerObject = new GameObject("Open Hi-Hat Marker", typeof(MeshFilter), typeof(MeshRenderer));
            markerObject.layer = renderers[0].gameObject.layer;

            var markerTransform = markerObject.transform;
            markerTransform.SetParent(noteTransform, false);
            markerTransform.localPosition = new Vector3(bounds.center.x, bounds.max.y + GAP, bounds.center.z);
            markerTransform.localScale = Vector3.one * bounds.size.x;

            markerObject.GetComponent<MeshFilter>().sharedMesh = GetRing();

            // The note's own material already fades and bends along with the highway
            var marker = markerObject.AddComponent<OpenHiHatMarker>();
            marker._material = new Material(renderers[0].sharedMaterial) { mainTexture = null, color = Color.white };
            marker._material.SetColor(_emissionColor, Color.white);

            var markerRenderer = markerObject.GetComponent<MeshRenderer>();
            markerRenderer.sharedMaterial = marker._material;
            markerRenderer.shadowCastingMode = ShadowCastingMode.Off;
            markerRenderer.receiveShadows = false;
            return marker;
        }

        private static Bounds GetBounds(Transform space, MeshRenderer renderer)
        {
            var toSpace = space.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
            var local = renderer.localBounds;
            var bounds = new Bounds(toSpace.MultiplyPoint3x4(local.center), Vector3.zero);
            for (int i = 0; i < 8; i++)
            {
                var corner = new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f);
                bounds.Encapsulate(toSpace.MultiplyPoint3x4(local.center + Vector3.Scale(local.extents, corner)));
            }
            return bounds;
        }

        private static Mesh GetRing()
        {
            if (_ring != null)
            {
                return _ring;
            }

            var vertices = new Vector3[SEGMENTS * 2];
            var normals = new Vector3[SEGMENTS * 2];
            var triangles = new int[SEGMENTS * 6];
            for (int i = 0; i < SEGMENTS; i++)
            {
                float angle = i * 2f * Mathf.PI / SEGMENTS;
                var direction = new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle));
                vertices[i * 2] = direction * INNER_RADIUS;
                vertices[i * 2 + 1] = direction * OUTER_RADIUS;
                normals[i * 2] = normals[i * 2 + 1] = Vector3.up;

                int next = (i + 1) % SEGMENTS;
                int index = i * 6;
                triangles[index] = i * 2;
                triangles[index + 1] = i * 2 + 1;
                triangles[index + 2] = next * 2 + 1;
                triangles[index + 3] = i * 2;
                triangles[index + 4] = next * 2 + 1;
                triangles[index + 5] = next * 2;
            }

            _ring = new Mesh
            {
                name = "Open Hi-Hat Ring",
                vertices = vertices,
                normals = normals,
                uv = new Vector2[SEGMENTS * 2],
                triangles = triangles,
            };
            return _ring;
        }

        private void OnDestroy()
        {
            Destroy(_material);
        }
    }
}

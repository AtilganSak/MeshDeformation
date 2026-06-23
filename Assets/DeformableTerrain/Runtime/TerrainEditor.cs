using UnityEngine;
using UnityEngine.InputSystem;

namespace DeformableTerrain
{
    /// <summary>
    /// Raycast-driven digging/building brush. Hold LMB to carve, RMB to add.
    /// Attach to the player/camera; assign the world. Uses the legacy Input axes via
    /// UnityEngine.Input so it works without wiring the new Input System.
    ///
    /// ponytail: reads Input directly. Swap for InputSystem actions if you already
    /// drive the rest of the player that way.
    /// </summary>
    public sealed class TerrainEditor : MonoBehaviour
    {
        public VoxelWorld world;
        public Camera cam;
        public float reach = 6f;
        public float brushRadius = 2.5f;
        [Range(0f, 1f)] public float strength = 0.6f;
        [Tooltip("Push brush along the aim ray. + bores INTO the surface (tunnels), - scoops outward.")]
        [Range(-1f, 1f)] public float digBias = 0.4f;
        [Tooltip("Rounds the carve/build seam (world units). 0 = sharp edges, higher = smoother.")]
        public float smoothness = 1f;
        public byte buildMaterial = 1;

        void Reset() => cam = Camera.main;

        void Update()
        {
            if (world == null) return;
            if (cam == null) cam = Camera.main;
            if (cam == null) return;

            bool dig = Mouse.current.leftButton.isPressed;
            bool build = Mouse.current.rightButton.isPressed;
            if (!dig && !build) return;

            // ray from screen centre (FPS/TPS crosshair)
            Ray ray = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            // march the density field, NOT the collider: the collider is debounced and
            // would stall the tunnel; the SDF is always current so digging keeps advancing.
            if (!world.RaymarchSurface(ray.origin, ray.direction, reach, out Vector3 hitPoint)) return;

            // push the brush along the aim ray. Positive bias bores INTO the surface,
            // so holding the button eats forward = tunnel in the direction you look.
            Vector3 p = hitPoint + ray.direction.normalized * (brushRadius * digBias);
            world.EditSphere(p, brushRadius, strength * Time.deltaTime * 8f,
                             add: build, smooth: smoothness, material: buildMaterial);
        }
    }
}

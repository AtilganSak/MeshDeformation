using UnityEngine;

namespace DeformableTerrain
{
    /// <summary>
    /// Feeds height-based texture layers to the TriplanarVoxel material. Each layer maps
    /// to one Texture2DArray slice (list order = slice index 0,1,2...). Texture is chosen
    /// by world Y: layer i blends in above its StartHeight over TransitionBand.
    ///
    /// Order layers bottom -> top with ascending StartHeight (e.g. rock=0, dirt=10,
    /// grass=22). Layer 0's StartHeight is ignored (it's the base below everything).
    /// Max 8 layers (matches the shader array).
    /// </summary>
    [ExecuteAlways]
    public sealed class TerrainLayers : MonoBehaviour
    {
        [System.Serializable]
        public struct Layer
        {
            public string name;        // label only (e.g. "rock")
            public float startHeight;   // world Y where this layer takes over the one below
        }

        public Material terrainMaterial;
        [Tooltip("World-units over which adjacent layers cross-fade.")]
        public float transitionBand = 2f;
        public Layer[] layers = new Layer[]
        {
            new Layer { name = "rock",  startHeight = 0f },
            new Layer { name = "dirt",  startHeight = 10f },
            new Layer { name = "grass", startHeight = 22f },
        };

        const int MaxLayers = 8;

        void OnEnable() => Apply();
        void OnValidate() => Apply(); // live tuning in the editor

        public void Apply()
        {
            if (terrainMaterial == null || layers == null || layers.Length == 0) return;
            int n = Mathf.Min(layers.Length, MaxLayers);
            var heights = new float[MaxLayers];
            for (int i = 0; i < n; i++) heights[i] = layers[i].startHeight;

            terrainMaterial.SetInteger("_LayerCount", n);
            terrainMaterial.SetFloat("_TransitionBand", transitionBand);
            terrainMaterial.SetFloatArray("_LayerHeights", heights);
        }
    }
}

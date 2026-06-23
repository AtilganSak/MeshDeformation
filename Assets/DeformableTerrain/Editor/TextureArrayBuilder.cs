using System.Linq;
using UnityEditor;
using UnityEngine;

namespace DeformableTerrain.EditorTools
{
    /// <summary>
    /// Builds a Texture2DArray from selected Texture2D assets, in selection order
    /// (slice 0,1,2... = material id 0,1,2...). Assign the result to the terrain
    /// material's _AlbedoArray. All textures must share size and format.
    /// </summary>
    public static class TextureArrayBuilder
    {
        [MenuItem("Assets/DeformableTerrain/Build Texture Array from Selection")]
        static void Build()
        {
            var texes = Selection.objects.OfType<Texture2D>().ToArray();
            if (texes.Length < 2)
            {
                EditorUtility.DisplayDialog("Texture Array",
                    "Select 2+ Texture2D assets (same size & format).", "OK");
                return;
            }

            var first = texes[0];
            var array = new Texture2DArray(first.width, first.height, texes.Length,
                                           first.format, first.mipmapCount > 1)
            {
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear,
            };

            for (int i = 0; i < texes.Length; i++)
            {
                if (texes[i].width != first.width || texes[i].height != first.height ||
                    texes[i].format != first.format)
                {
                    Debug.LogError($"'{texes[i].name}' size/format differs from '{first.name}'. Aborting.");
                    return;
                }
                for (int mip = 0; mip < first.mipmapCount; mip++)
                    Graphics.CopyTexture(texes[i], 0, mip, array, i, mip);
            }

            string dir = System.IO.Path.GetDirectoryName(AssetDatabase.GetAssetPath(first));
            string path = AssetDatabase.GenerateUniqueAssetPath($"{dir}/TerrainTextureArray.asset");
            AssetDatabase.CreateAsset(array, path);
            AssetDatabase.SaveAssets();
            Selection.activeObject = array;
            Debug.Log($"Created {path} with {texes.Length} slices.");
        }
    }
}

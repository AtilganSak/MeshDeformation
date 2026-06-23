using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace DeformableTerrain
{
    /// <summary>
    /// One cubic block of the voxel world. Owns its density/material grids and the
    /// rendered GameObject (MeshFilter + MeshRenderer + MeshCollider).
    ///
    /// Density convention (SDF-like): negative = solid, positive = air, surface at 0.
    /// A chunk covers <see cref="N"/> cells per axis, needing N+1 corner samples.
    /// The max-face corner of chunk C equals the min-face corner of the next chunk,
    /// so edits are written to ALL chunks sharing a corner -> identical values ->
    /// seamless geometry across borders.
    /// </summary>
    public sealed class VoxelChunk
    {
        public const int N = 32;          // cells per axis
        public const int Dim = N + 1;     // corner samples per axis (33)
        public const int Count = Dim * Dim * Dim;

        public readonly int3 Coord;       // chunk grid coordinate
        public NativeArray<float> Density; // length Count, SDF
        public NativeArray<byte> Material; // length Count, material id per corner
        public bool Dirty;                 // needs re-mesh
        public bool ColliderStale;         // mesh changed, collider not yet rebaked
        public float LastMeshTime;         // for debouncing collider bakes

        public GameObject Go;
        public MeshFilter Filter;
        public MeshRenderer Renderer;
        public MeshCollider Collider;
        public Mesh Mesh;

        public VoxelChunk(int3 coord)
        {
            Coord = coord;
            Density = new NativeArray<float>(Count, Allocator.Persistent);
            Material = new NativeArray<byte>(Count, Allocator.Persistent);
            Dirty = true;
        }

        public static int Index(int x, int y, int z) => x + y * Dim + z * Dim * Dim;

        public void Dispose()
        {
            if (Density.IsCreated) Density.Dispose();
            if (Material.IsCreated) Material.Dispose();
            if (Mesh != null) Object.Destroy(Mesh);
            if (Go != null) Object.Destroy(Go);
        }
    }
}

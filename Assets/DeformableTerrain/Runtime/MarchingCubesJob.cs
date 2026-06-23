using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace DeformableTerrain
{
    /// <summary>
    /// Meshes one chunk with Marching Cubes. Reads a padded density snapshot
    /// (N+3 per axis, 1-voxel apron copied from neighbours) so border normals and
    /// geometry are seamless. Normals come from the density gradient, not face
    /// averaging, which avoids lighting seams between chunks.
    /// </summary>
    [BurstCompile]
    public struct MarchingCubesJob : IJob
    {
        const int N = VoxelChunk.N;        // 32
        const int Owned = VoxelChunk.Dim;  // 33
        const int P = N + 3;               // 35 (padded)

        [ReadOnly] public NativeArray<float> Padded;   // length P*P*P
        [ReadOnly] public NativeArray<byte> Material;  // length Owned^3
        [ReadOnly] public NativeArray<int> TriTable;
        [ReadOnly] public NativeArray<int> EdgeCorners;
        [ReadOnly] public NativeArray<int3> CornerOffset;

        public float VoxelSize;

        public NativeList<float3> Verts;
        public NativeList<float3> Normals;
        public NativeList<float2> UV;   // x = material id (-> Texture2DArray index)
        public NativeList<int> Tris;

        static int PIdx(int x, int y, int z) => x + y * P + z * P * P;

        // density at owned corner [0..32] via padded array (offset +1)
        float D(int cx, int cy, int cz) => Padded[PIdx(cx + 1, cy + 1, cz + 1)];

        float3 GradAt(int cx, int cy, int cz)
        {
            // central difference on padded data; corner [0..32] always has valid neighbours
            float gx = Padded[PIdx(cx + 2, cy + 1, cz + 1)] - Padded[PIdx(cx, cy + 1, cz + 1)];
            float gy = Padded[PIdx(cx + 1, cy + 2, cz + 1)] - Padded[PIdx(cx + 1, cy, cz + 1)];
            float gz = Padded[PIdx(cx + 1, cy + 1, cz + 2)] - Padded[PIdx(cx + 1, cy + 1, cz)];
            return new float3(gx, gy, gz);
        }

        public void Execute()
        {
            // unique edge id -> vertex index, so shared edges emit one vertex.
            // Start modest; NativeHashMap grows automatically if a dense chunk needs it.
            var edgeToVert = new NativeHashMap<int, int>(1 << 14, Allocator.Temp);

            for (int cz = 0; cz < N; cz++)
            for (int cy = 0; cy < N; cy++)
            for (int cx = 0; cx < N; cx++)
            {
                // 8 corner densities -> cube config
                int cubeIndex = 0;
                for (int i = 0; i < 8; i++)
                {
                    int3 o = CornerOffset[i];
                    if (D(cx + o.x, cy + o.y, cz + o.z) < 0f) // solid inside
                        cubeIndex |= 1 << i;
                }

                int baseT = cubeIndex * 16;
                for (int t = 0; t < 16; t += 3)
                {
                    int e0 = TriTable[baseT + t];
                    if (e0 < 0) break;
                    int e1 = TriTable[baseT + t + 1];
                    int e2 = TriTable[baseT + t + 2];

                    Tris.Add(GetOrAddVertex(cx, cy, cz, e0, ref edgeToVert));
                    Tris.Add(GetOrAddVertex(cx, cy, cz, e1, ref edgeToVert));
                    Tris.Add(GetOrAddVertex(cx, cy, cz, e2, ref edgeToVert));
                }
            }

            edgeToVert.Dispose();
        }

        int GetOrAddVertex(int cx, int cy, int cz, int edge, ref NativeHashMap<int, int> map)
        {
            int ca = EdgeCorners[edge * 2];
            int cb = EdgeCorners[edge * 2 + 1];
            int3 oa = CornerOffset[ca];
            int3 ob = CornerOffset[cb];

            int ax = cx + oa.x, ay = cy + oa.y, az = cz + oa.z;
            int bx = cx + ob.x, by = cy + ob.y, bz = cz + ob.z;

            // canonical edge key: lower corner + axis (edge is axis-aligned, len 1)
            int lx = math.min(ax, bx), ly = math.min(ay, by), lz = math.min(az, bz);
            int axis = (ax != bx) ? 0 : (ay != by) ? 1 : 2;
            int key = ((lx * Owned + ly) * Owned + lz) * 3 + axis;

            if (map.TryGetValue(key, out int existing))
                return existing;

            float da = D(ax, ay, az);
            float db = D(bx, by, bz);
            float denom = db - da;
            float w = math.abs(denom) > 1e-6f ? (0f - da) / denom : 0.5f;

            float3 pa = new float3(ax, ay, az);
            float3 pb = new float3(bx, by, bz);
            float3 pos = math.lerp(pa, pb, w) * VoxelSize;

            // gradient points toward air (increasing density) = outward surface normal
            float3 na = math.normalizesafe(GradAt(ax, ay, az), new float3(0, 1, 0));
            float3 nb = math.normalizesafe(GradAt(bx, by, bz), new float3(0, 1, 0));
            float3 nrm = math.normalizesafe(math.lerp(na, nb, w), new float3(0, 1, 0));

            // material from the more-solid corner
            byte mat = (da < db)
                ? Material[VoxelChunk.Index(ax, ay, az)]
                : Material[VoxelChunk.Index(bx, by, bz)];

            int idx = Verts.Length;
            Verts.Add(pos);
            Normals.Add(nrm);
            UV.Add(new float2(mat, 0f));
            map.Add(key, idx);
            return idx;
        }
    }
}

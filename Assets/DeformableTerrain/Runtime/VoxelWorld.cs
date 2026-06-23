using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace DeformableTerrain
{
    /// <summary>
    /// Chunked deformable voxel terrain. Generates an SDF density field, meshes it
    /// with Marching Cubes (Burst jobs), and supports runtime carving/building via
    /// <see cref="EditSphere"/>. Only edited (dirty) chunks are re-meshed, and
    /// collider baking is moved off the main thread.
    ///
    /// Coordinate model: chunk C owns global corners [C*N .. C*N+N]. World position of
    /// global corner G = transform.position + G * voxelSize. The shared face between
    /// neighbouring chunks holds identical values, so geometry is seamless; a 1-voxel
    /// apron copied at mesh time keeps normals seamless too.
    /// </summary>
    public sealed class VoxelWorld : MonoBehaviour
    {
        const int N = VoxelChunk.N;
        const int P = N + 3; // padded dim

        [Header("World")]
        public Vector3Int worldSizeInChunks = new Vector3Int(4, 2, 4);
        public float voxelSize = 1f;
        public Material terrainMaterial;

        [Header("Terrain generation")]
        public float surfaceHeight = 24f;   // world Y of base surface
        public float noiseScale = 0.03f;
        public float noiseAmplitude = 12f;
        public int seed = 1337;

        [Header("Budget")]
        [Tooltip("Max chunks re-meshed per frame to avoid spikes.")]
        public int remeshBudgetPerFrame = 2;
        [Tooltip("Delay before a chunk's collider is rebaked after its last edit. " +
                 "Keeps continuous digging cheap (collider catches up when you pause).")]
        public float colliderUpdateDelay = 0.15f;

        readonly Dictionary<int3, VoxelChunk> _chunks = new();
        readonly List<int3> _dirtyOrder = new();

        // Marching Cubes tables (persistent, shared by all jobs)
        NativeArray<int> _triTable, _edgeCorners;
        NativeArray<int3> _cornerOffset;

        struct PendingBake { public JobHandle Handle; public VoxelChunk Chunk; }
        readonly List<PendingBake> _pendingBakes = new();
        readonly List<VoxelChunk> _colliderStale = new();

        void Awake()
        {
            MarchingCubesTables.CreateNative(out _triTable, out _edgeCorners,
                                             out _cornerOffset, Allocator.Persistent);
        }

        void Start()
        {
            for (int z = 0; z < worldSizeInChunks.z; z++)
            for (int y = 0; y < worldSizeInChunks.y; y++)
            for (int x = 0; x < worldSizeInChunks.x; x++)
                CreateChunk(new int3(x, y, z));
        }

        void OnDestroy()
        {
            foreach (var c in _chunks.Values) c.Dispose();
            _chunks.Clear();
            if (_triTable.IsCreated) _triTable.Dispose();
            if (_edgeCorners.IsCreated) _edgeCorners.Dispose();
            if (_cornerOffset.IsCreated) _cornerOffset.Dispose();
        }

        void Update()
        {
            RemeshDirty();
            UpdateColliders();
            ProcessPendingBakes();
        }

        // ---- generation -------------------------------------------------------

        void CreateChunk(int3 coord)
        {
            var chunk = new VoxelChunk(coord);
            GenerateDensity(chunk);

            var go = new GameObject($"Chunk_{coord.x}_{coord.y}_{coord.z}");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = (float3)coord * N * voxelSize;

            chunk.Filter = go.AddComponent<MeshFilter>();
            chunk.Renderer = go.AddComponent<MeshRenderer>();
            chunk.Renderer.sharedMaterial = terrainMaterial;
            chunk.Collider = go.AddComponent<MeshCollider>();
            chunk.Mesh = new Mesh { indexFormat = IndexFormat.UInt32 };
            chunk.Mesh.MarkDynamic();
            chunk.Filter.sharedMesh = chunk.Mesh;
            chunk.Go = go;

            _chunks.Add(coord, chunk);
        }

        void GenerateDensity(VoxelChunk chunk)
        {
            float3 origin = transform.position;
            for (int z = 0; z < VoxelChunk.Dim; z++)
            for (int y = 0; y < VoxelChunk.Dim; y++)
            for (int x = 0; x < VoxelChunk.Dim; x++)
            {
                int3 g = chunk.Coord * N + new int3(x, y, z);
                float3 wp = origin + (float3)g * voxelSize;

                float h = surfaceHeight + noiseAmplitude *
                          noise.snoise(new float2(wp.x + seed, wp.z - seed) * noiseScale);
                // positive above surface (air), negative below (solid)
                float d = math.clamp((wp.y - h) * 0.25f, -1f, 1f);
                chunk.Density[VoxelChunk.Index(x, y, z)] = d;

                // simple material banding: grass near surface, rock deep
                byte mat = (byte)(wp.y > h - 2f ? 0 : wp.y > h - 8f ? 1 : 2);
                chunk.Material[VoxelChunk.Index(x, y, z)] = mat;
            }
        }

        // ---- editing (dig / build) -------------------------------------------

        /// <param name="add">true = build solid, false = carve air.</param>
        /// <param name="strength">0..1 blend per call; lower = more gradual.</param>
        /// <param name="smooth">world-units rounding of the carve/build seam (0 = hard,
        /// sharp edges; higher = rounder, removes spikes).</param>
        public void EditSphere(Vector3 worldPos, float radius, float strength,
                               bool add, float smooth = 1f, byte material = 0)
        {
            float3 origin = transform.position;
            float3 centerG = ((float3)worldPos - origin) / voxelSize;
            float rG = radius / voxelSize;

            int3 lo = (int3)math.floor(centerG - rG) - 1;
            int3 hi = (int3)math.ceil(centerG + rG) + 1;
            strength = math.clamp(strength, 0f, 1f);

            for (int z = lo.z; z <= hi.z; z++)
            for (int y = lo.y; y <= hi.y; y++)
            for (int x = lo.x; x <= hi.x; x++)
            {
                int3 g = new int3(x, y, z);
                if (!TryGetCorner(g, out float cur)) continue; // corner not in any chunk

                float distWorld = math.length((float3)g - centerG) * voxelSize;
                float sphereD = distWorld - radius;                 // <0 inside sphere
                // smooth CSG rounds the seam where brush meets terrain -> no spikes
                float target = add ? Smin(cur, sphereD, smooth)     // smooth union solid
                                   : Smax(cur, -sphereD, smooth);   // smooth subtract solid
                float newD = math.clamp(math.lerp(cur, target, strength), -1f, 1f);
                if (math.abs(newD - cur) < 1e-5f) continue;

                WriteCorner(g, newD, material, setMaterial: add);
            }

            // dirty every chunk whose padded snapshot touches the edited region
            DirtyChunksInCornerBounds(lo - 1, hi + 1);
        }

        // Polynomial smooth-min / smooth-max (k in world units; k<=0 falls back to hard).
        static float Smin(float a, float b, float k)
        {
            if (k <= 1e-4f) return math.min(a, b);
            float h = math.clamp(0.5f + 0.5f * (b - a) / k, 0f, 1f);
            return math.lerp(b, a, h) - k * h * (1f - h);
        }

        static float Smax(float a, float b, float k) => -Smin(-a, -b, k);

        // ---- corner read/write across chunk borders ---------------------------

        static int FloorDiv(int a, int b)
        {
            int q = a / b, r = a % b;
            return (r != 0 && (r < 0) != (b < 0)) ? q - 1 : q;
        }

        bool TryGetCorner(int3 g, out float value)
        {
            int3 c = new int3(FloorDiv(g.x, N), FloorDiv(g.y, N), FloorDiv(g.z, N));
            int3 local = g - c * N; // in [0, N-1]
            if (_chunks.TryGetValue(c, out var chunk))
            {
                value = chunk.Density[VoxelChunk.Index(local.x, local.y, local.z)];
                return true;
            }
            value = 1f;
            return false;
        }

        /// <summary>Trilinear density at a world point (air=+1 outside the world).</summary>
        public float SampleDensity(Vector3 worldPos)
        {
            float3 g = ((float3)worldPos - (float3)transform.position) / voxelSize;
            int3 b = (int3)math.floor(g);
            float3 f = g - b;

            float c000 = CornerOrAir(b + new int3(0, 0, 0));
            float c100 = CornerOrAir(b + new int3(1, 0, 0));
            float c010 = CornerOrAir(b + new int3(0, 1, 0));
            float c110 = CornerOrAir(b + new int3(1, 1, 0));
            float c001 = CornerOrAir(b + new int3(0, 0, 1));
            float c101 = CornerOrAir(b + new int3(1, 0, 1));
            float c011 = CornerOrAir(b + new int3(0, 1, 1));
            float c111 = CornerOrAir(b + new int3(1, 1, 1));

            float x00 = math.lerp(c000, c100, f.x);
            float x10 = math.lerp(c010, c110, f.x);
            float x01 = math.lerp(c001, c101, f.x);
            float x11 = math.lerp(c011, c111, f.x);
            float y0 = math.lerp(x00, x10, f.y);
            float y1 = math.lerp(x01, x11, f.y);
            return math.lerp(y0, y1, f.z);
        }

        float CornerOrAir(int3 g)
        {
            TryGetCorner(g, out float v); // returns +1 when no chunk owns the corner
            return v;
        }

        /// <summary>
        /// March the SDF for the first solid surface along a ray. Used for digging so
        /// the brush is independent of the (debounced) physics collider and always
        /// advances as the tunnel bores forward.
        /// </summary>
        public bool RaymarchSurface(Vector3 origin, Vector3 dir, float maxDist, out Vector3 hit)
        {
            dir = ((Vector3)dir).normalized;
            float step = voxelSize * 0.5f;
            hit = default;
            for (float t = 0f; t < maxDist; t += step)
            {
                if (SampleDensity(origin + dir * t) < 0f) // entered solid
                {
                    float lo = math.max(0f, t - step), hi = t;
                    for (int i = 0; i < 6; i++) // bisection refine
                    {
                        float m = (lo + hi) * 0.5f;
                        if (SampleDensity(origin + dir * m) < 0f) hi = m; else lo = m;
                    }
                    hit = origin + dir * hi;
                    return true;
                }
            }
            return false;
        }

        // Write to every chunk that owns this global corner (border corners belong to
        // up to 8 chunks) so shared faces keep identical values.
        void WriteCorner(int3 g, float value, byte material, bool setMaterial)
        {
            for (int dz = 0; dz <= 1; dz++)
            for (int dy = 0; dy <= 1; dy++)
            for (int dx = 0; dx <= 1; dx++)
            {
                // candidate owner: chunk whose local corner == g - c*N lands in [0,N]
                int3 c = new int3(FloorDiv(g.x, N) - dx, FloorDiv(g.y, N) - dy, FloorDiv(g.z, N) - dz);
                int3 local = g - c * N;
                if (math.any(local < 0) || math.any(local > N)) continue;
                if (!_chunks.TryGetValue(c, out var chunk)) continue;

                int idx = VoxelChunk.Index(local.x, local.y, local.z);
                chunk.Density[idx] = value;
                if (setMaterial) chunk.Material[idx] = material;
            }
        }

        void DirtyChunksInCornerBounds(int3 lo, int3 hi)
        {
            int3 cLo = new int3(FloorDiv(lo.x, N), FloorDiv(lo.y, N), FloorDiv(lo.z, N)) - 1;
            int3 cHi = new int3(FloorDiv(hi.x, N), FloorDiv(hi.y, N), FloorDiv(hi.z, N)) + 1;
            for (int z = cLo.z; z <= cHi.z; z++)
            for (int y = cLo.y; y <= cHi.y; y++)
            for (int x = cLo.x; x <= cHi.x; x++)
                if (_chunks.TryGetValue(new int3(x, y, z), out var chunk))
                    chunk.Dirty = true;
        }

        // ---- meshing ----------------------------------------------------------

        void RemeshDirty()
        {
            _dirtyOrder.Clear();
            foreach (var kv in _chunks)
                if (kv.Value.Dirty) _dirtyOrder.Add(kv.Key);
            if (_dirtyOrder.Count == 0) return;

            int batch = math.min(remeshBudgetPerFrame, _dirtyOrder.Count);
            var handles = new NativeArray<JobHandle>(batch, Allocator.Temp);
            var jobs = new MarchingCubesJob[batch];
            var padded = new NativeArray<float>[batch];
            var chunks = new VoxelChunk[batch];

            for (int i = 0; i < batch; i++)
            {
                var chunk = _chunks[_dirtyOrder[i]];
                chunks[i] = chunk;
                chunk.Dirty = false;

                padded[i] = new NativeArray<float>(P * P * P, Allocator.TempJob,
                                                   NativeArrayOptions.UninitializedMemory);
                BuildPadded(chunk, padded[i]);

                var job = new MarchingCubesJob
                {
                    Padded = padded[i],
                    Material = chunk.Material,
                    TriTable = _triTable,
                    EdgeCorners = _edgeCorners,
                    CornerOffset = _cornerOffset,
                    VoxelSize = voxelSize,
                    Verts = new NativeList<float3>(Allocator.TempJob),
                    Normals = new NativeList<float3>(Allocator.TempJob),
                    UV = new NativeList<float2>(Allocator.TempJob),
                    Tris = new NativeList<int>(Allocator.TempJob),
                };
                jobs[i] = job;
                handles[i] = job.Schedule();
            }

            JobHandle.CompleteAll(handles);

            for (int i = 0; i < batch; i++)
            {
                ApplyMesh(chunks[i], jobs[i]);
                padded[i].Dispose();
                jobs[i].Verts.Dispose();
                jobs[i].Normals.Dispose();
                jobs[i].UV.Dispose();
                jobs[i].Tris.Dispose();

                var ch = chunks[i];
                ch.LastMeshTime = Time.time;
                if (!ch.ColliderStale) { ch.ColliderStale = true; _colliderStale.Add(ch); }
            }
            handles.Dispose();
        }

        // Rebake a chunk's collider only after it has been quiet for colliderUpdateDelay,
        // so a continuous dig doesn't cook physics every frame.
        void UpdateColliders()
        {
            float now = Time.time;
            for (int i = _colliderStale.Count - 1; i >= 0; i--)
            {
                var ch = _colliderStale[i];
                if (now - ch.LastMeshTime < colliderUpdateDelay) continue;
                ScheduleColliderBake(ch);
                ch.ColliderStale = false;
                _colliderStale.RemoveAt(i);
            }
        }

        // Copy owned 33^3 into the centre of a 35^3 padded array; fill the 1-voxel
        // apron from neighbours (or replicate the edge at world boundaries).
        void BuildPadded(VoxelChunk chunk, NativeArray<float> padded)
        {
            const int owned = VoxelChunk.Dim; // 33
            var src = chunk.Density;

            // interior: bulk-copy each owned row into the padded centre (cheap, no per-cell work)
            for (int z = 0; z < owned; z++)
            for (int y = 0; y < owned; y++)
            {
                int srcIdx = VoxelChunk.Index(0, y, z);
                int dstIdx = 1 + (y + 1) * P + (z + 1) * P * P;
                NativeArray<float>.Copy(src, srcIdx, padded, dstIdx, owned);
            }

            // apron: only the 1-voxel shell needs neighbour lookups
            for (int pz = 0; pz < P; pz++)
            for (int py = 0; py < P; py++)
            for (int px = 0; px < P; px++)
            {
                if (px >= 1 && px <= owned && py >= 1 && py <= owned && pz >= 1 && pz <= owned)
                    continue; // interior already copied
                int3 ownedLocal = new int3(px - 1, py - 1, pz - 1);
                int3 g = chunk.Coord * N + ownedLocal;
                if (!TryGetCorner(g, out float v))
                {
                    int3 c = math.clamp(ownedLocal, 0, N); // world edge: replicate nearest owned
                    v = src[VoxelChunk.Index(c.x, c.y, c.z)];
                }
                padded[px + py * P + pz * P * P] = v;
            }
        }

        void ApplyMesh(VoxelChunk chunk, MarchingCubesJob job)
        {
            var mesh = chunk.Mesh;
            mesh.Clear();
            if (job.Verts.Length == 0) return;

            mesh.SetVertices(job.Verts.AsArray().Reinterpret<Vector3>());
            mesh.SetNormals(job.Normals.AsArray().Reinterpret<Vector3>());
            mesh.SetUVs(0, job.UV.AsArray().Reinterpret<Vector2>()); // x = material id
            mesh.SetIndices(job.Tris.AsArray(), MeshTopology.Triangles, 0);
            mesh.RecalculateBounds();
        }

        // ---- async collider baking -------------------------------------------

        void ScheduleColliderBake(VoxelChunk chunk)
        {
            if (chunk.Mesh.vertexCount == 0)
            {
                chunk.Collider.sharedMesh = null;
                return;
            }
            var bake = new BakeMeshJob { MeshId = chunk.Mesh.GetInstanceID() };
            _pendingBakes.Add(new PendingBake { Handle = bake.Schedule(), Chunk = chunk });
            JobHandle.ScheduleBatchedJobs(); // kick worker threads so IsCompleted advances
        }

        void ProcessPendingBakes()
        {
            for (int i = _pendingBakes.Count - 1; i >= 0; i--)
            {
                if (!_pendingBakes[i].Handle.IsCompleted) continue;
                _pendingBakes[i].Handle.Complete();
                var chunk = _pendingBakes[i].Chunk;
                if (chunk.Collider != null && chunk.Mesh.vertexCount > 0)
                {
                    chunk.Collider.sharedMesh = null;          // force refresh
                    chunk.Collider.sharedMesh = chunk.Mesh;    // baked data already cached
                }
                _pendingBakes.RemoveAt(i);
            }
        }
    }
}

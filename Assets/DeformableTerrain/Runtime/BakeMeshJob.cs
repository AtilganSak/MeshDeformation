using Unity.Jobs;
using UnityEngine;

namespace DeformableTerrain
{
    /// <summary>
    /// Bakes a MeshCollider's cooking data on a worker thread. Physics.BakeMesh
    /// caches the result on the mesh, so assigning it to MeshCollider.sharedMesh
    /// afterwards (main thread) is cheap and won't stall on big chunks.
    /// Not Burst-compiled: Physics.BakeMesh is an engine call.
    /// </summary>
    public struct BakeMeshJob : IJob
    {
        public int MeshId;
        public void Execute() => Physics.BakeMesh(MeshId, false);
    }
}

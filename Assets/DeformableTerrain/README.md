# DeformableTerrain

Chunked voxel (SDF) terrain with runtime digging/building. Marching Cubes meshing
via Burst Jobs, triplanar shading (no UVs), gradient normals, async collider bake.

## Setup
1. Packages auto-added to `Packages/manifest.json`: Burst, Collections, Mathematics.
   Let Unity import/compile.
2. Create a `Texture2DArray` of your terrain textures (index 0,1,2 = grass, dirt, rock
   by default — see `VoxelWorld.GenerateDensity` material banding).
   - Quick way: select 2+ textures (same size/format) → right-click → *Create > Texture Array*
     (or use a small editor script / AssetBundle). Assign to the material's `_AlbedoArray`.
3. Create a Material using shader `DeformableTerrain/TriplanarVoxel`. Assign the array.
4. Empty GameObject → add `VoxelWorld`. Set `terrainMaterial`, `voxelSize`, world size.
5. On the player/camera add `TerrainEditor`, assign `world` + `cam`.
   LMB = dig, RMB = build.

## How it stays seamless
- Shared chunk faces hold identical density values (edits write to all owning chunks).
- Each chunk meshes from a 35³ padded snapshot (1-voxel apron from neighbours) so
  gradient normals match across borders — no lighting seams.

## Known caveats / upgrade path
- **Triangle winding**: standard MC table assumes solid = density < 0. If terrain
  renders inside-out, swap two indices in the triangle emit (MarchingCubesJob) or set
  the material to Cull Off temporarily to confirm.
- **Material boundaries are hard** (one id per vertex). For smooth blends, output
  per-vertex weights for a small palette and splat in the shader.
- **No normal maps** in the shader yet — add a normal Texture2DArray with whiteout
  triplanar blending.
- **No streaming/LOD**: fixed chunk grid generated at Start. For open world add
  player-centred chunk load/unload and Transvoxel for LOD seams.
- **No save/persistence**: store only edited chunks' density deltas to disk.
- **DepthNormals/DepthOnly passes** not included — add them if you use SSAO or depth
  priming in URP.

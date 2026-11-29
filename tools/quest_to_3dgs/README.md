# Quest recording → 3D Gaussian Splat (DN-Splatter)

Turns an OpenQuestCapture recording into a depth- and normal-regularised 3DGS using
[`third_party/dn-splatter`](../../third_party/dn-splatter), reusing the decoding and TSDF code from
[`quest-3d-reconstruction`](../../quest-3d-reconstruction).

```bash
tools/quest_to_3dgs/run.sh received_recordings/<session> [output_dir] [max_iterations]
```

Output (default `<session>_3dgs/`):

| Path | Contents |
| --- | --- |
| `images/`, `depths/`, `transforms.json` | nerfstudio dataset (both passthrough cameras, depth in uint16 mm) |
| `sparse_pc.ply` | Colored point cloud used to initialise the Gaussians |
| `tsdf_mesh.ply` | Mesh fused from confidence-filtered Quest depth |
| `outputs/quest/dn-splatter/run/` | nerfstudio run: checkpoint, `eval.json`, `export/splat.ply` |
| `splat_metric.ply` | Final splat in metres, Z-up, gravity aligned |
| `work/` | Intermediate data (RGB frames, depth confidences, caches); safe to delete |

The recording directory is only read; everything is written under the output directory.

## Pipeline

1. **Decode**: YUV_420_888 → RGB.
2. **Depth confidence**: each Quest depth map is checked against neighbouring frames; inconsistent pixels are dropped.
3. **TSDF fusion**: filtered depth from both depth cameras is fused into a mesh.
4. **Aligned depth**: the mesh is raycast from every RGB camera, so each image gets a dense depth map in its own pixel grid.
5. **Init cloud**: aligned depth + RGB is back-projected and voxel downsampled.
6. **Train**: `ns-train dn-splatter` with depth loss (EdgeAwareLogL1, λ=0.2), depth smoothness, and depth-derived normal regularisation; 10% of frames held out.
7. **Evaluate / export**: `ns-eval` on held-out frames, `ns-export gaussian-splat`, then the dataparser normalisation is undone.

## Conventions

These were measured on real captures, not assumed:

- **Depth intrinsics** (from the FOV tangents) need `cx` mirrored (`W - cx`). Without it, left and right depth maps disagree by ~40 cm; with it, by ~7 mm.
- **Color intrinsics** (Camera2 characteristics) must *not* be mirrored. Left/right photometric error is 6.1 without mirroring vs 9.0 with it. The companion repo's `raycast_in_color_view` mirrors them, which is why this pipeline renders aligned depth itself.
- Cameras use the companion repo's validated Unity → COLMAP conversion. The dataset world is that frame rotated to Z-up and centred on the cameras.

## Configuration

Settings live in [`config.yml`](config.yml), covering YUV filters and tone mapping, confidence thresholds, TSDF voxel size and range, output resolution, and frame interval.

Extra `ns-train` model flags can be passed through `EXTRA_TRAIN_ARGS`, for example:

```bash
EXTRA_TRAIN_ARGS="--pipeline.model.camera-optimizer.mode SO3xR3" tools/quest_to_3dgs/run.sh ...
```

## Environment

```bash
conda create -n dn-splatter python=3.10 pip
conda activate dn-splatter
export PYTHONNOUSERSITE=1
pip install torch==2.1.2 torchvision==0.16.2 --index-url https://download.pytorch.org/whl/cu118
pip install setuptools==69.5.1 ninja "numpy<2" cython wheel
pip install --no-build-isolation PyMCubes==0.1.2   # does not build against numpy 2
pip install -e third_party/dn-splatter "numpy<2"
pip install open3d==0.19.0 pandas pyyaml plyfile "numpy<2"
git submodule update --init quest-3d-reconstruction third_party/dn-splatter
```

gsplat compiles its CUDA kernels on the first training run, which takes a few minutes and needs `nvcc`. CUDA 11.8 is known to work.

## Limitations

- Pose accuracy is whatever Quest tracking gives you; there is no bundle adjustment. Camera optimisation can be enabled through `EXTRA_TRAIN_ARGS`, as shown above.
- Quest depth beyond ~3 m mostly fails the consistency check. Distant regions, such as the end of a corridor, are learned from RGB alone and come out softer.
- The first RGB frame of each eye is usually dropped because no HMD pose has been recorded before it.

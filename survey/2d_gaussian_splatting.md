# 2D Gaussian Splatting for Geometrically Accurate Radiance Fields (2DGS)

- **Authors**: Binbin Huang, Zehao Yu, Anpei Chen, Andreas Geiger, Shenghua Gao
- **Venue**: ACM SIGGRAPH 2024 Conference Proceedings (**SIGGRAPH 2024**)
- **Code Repository**: [https://github.com/hbb1/2d-gaussian-splatting](https://github.com/hbb1/2d-gaussian-splatting)
- **Project Page**: [https://surfsplat.github.io/](https://surfsplat.github.io/)

---

## 1. Executive Summary

Standard 3D Gaussian Splatting (3DGS) represents scenes using 3D volumetric ellipsoids. While 3D ellipsoids excel at view-dependent novel-view synthesis, they suffer from multi-view geometric inconsistency: cross-sections of 3D ellipsoids vary depending on viewing direction, leading to blurry or thick surface approximations, noisy normals, and "popping" artifacts.

**2D Gaussian Splatting (2DGS)** collapses the 3D volume into **planar 2D Gaussian surfels (oriented flat disks)** defined with tangible surface tangents and normals. By introducing an exact ray-splat intersection algorithm and depth distortion/normal regularization, 2DGS achieves state-of-the-art geometric fidelity and sharp surface reconstruction (via TSDF fusion) while matching or exceeding 3DGS rendering speeds.

---

## 2. Methodology & Key Innovations

1. **2D Oriented Surfel Representation**:
   Each Gaussian is defined as a flat disk with a center $\mathbf{p}_k$, two principal in-plane tangent vectors $\mathbf{u}_k, \mathbf{v}_k$, scaling factors $s_{u}, s_{v}$, and an explicit surface normal $\mathbf{n}_k = \mathbf{u}_k \times \mathbf{v}_k$.

2. **Perspective-Accurate 2D Splatting**:
   Instead of approximating 3D Gaussian projection via affine Jacobian linearization (which introduces distortions at steep viewing angles), 2DGS computes exact ray-plane intersections between camera view rays and the 2D surfels.

3. **Depth Distortion Regularization Loss**:
   Borrowed from Mip-NeRF 360, 2DGS penalizes overlapping semi-transparent Gaussians along the same ray that are spread apart in depth:
   $$\mathcal{L}_{d} = \sum_{i, j} w_i w_j |z_i - z_j|$$
   This concentrates opacity into a razor-thin single surface layer.

4. **Normal Consistency Regularization**:
   Enforces alignment between the analytical normal $\mathbf{n}_i$ of each surfel and the normal gradient derived from the rendered depth map:
   $$\mathcal{L}_{n} = \sum_{i} w_i (1 - \mathbf{n}_i^\top \mathbf{N}_{\text{depth}})$$

---

## 3. Suitability for OpenQuestCapture Data

### Data Mapping
- **RGB Images**: Rectified stereo frames ($1728 \times 1728$).
- **Depth Maps**: Can use Quest depth maps ($320 \times 320$) as optional direct supervision, or use 2DGS's native depth formulation which can readily incorporate metric depth prior loss.
- **Camera Poses**: 6-DoF HMD poses converted to standard COLMAP `images.txt` / `cameras.txt` format.

### Why It Fits Our Dataset
- **Thin Surfaces & Sharp Planar Features**: Indoor Quest captures feature walls, floors, doors, and furniture. Standard 3D Gaussians bulge out of flat walls, whereas 2DGS aligns planar surfels flush with surfaces.
- **Surface Extraction / Mesh Generation**: If the goal is exporting 3D meshes (OBJ/PLY) for AR/VR interaction, 2DGS provides direct TSDF integration without requiring noisy external meshing heuristics.

---

## 4. Pros & Cons

### Pros
- Eliminates volumetric blur and thickness artifacts of 3D ellipsoids.
- Produces exceptional surface normals and direct watertight mesh reconstructions.
- Highly stable convergence on indoor planar structures (floors, desks, walls).
- Drop-in replacement for standard 3DGS rasterizer pipelines.

### Cons
- Slightly more sensitive to inaccurate camera poses than fuzzy 3D ellipsoids (requires accurate Quest SLAM pose calibration).
- Foliage or fine fuzzy boundaries (hair, thin wires) can be harder to represent with pure planar disks than with volumetric 3D Gaussians.


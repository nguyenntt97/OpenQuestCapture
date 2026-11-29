# PGSR: Planar-based Gaussian Splatting for Efficient and High-Fidelity Surface Reconstruction

- **Authors**: Danpeng Chen, Hai Li, Weicai Ye, Yuhang Ming, Hujun Bao, Guofeng Zhang
- **Venue**: IEEE Transactions on Visualization and Computer Graphics (**IEEE TVCG 2024**) / Project released mid-2024
- **Code Repository**: [https://github.com/zju3dv/PGSR](https://github.com/zju3dv/PGSR)
- **Project Page**: [https://zju3dv.github.io/pgsr/](https://zju3dv.github.io/pgsr/)

---

## 1. Executive Summary

Standard 3D Gaussian Splatting reconstructs scenes by distributing arbitrary 3D ellipsoids in space. Because 3D ellipsoids have three independent scaling axes and arbitrary 3D orientations, they tend to cluster haphazardly in thin air, creating bumpy, noisy surfaces when reconstructing flat indoor environments.

**PGSR (Planar-based Gaussian Splatting)** enforces a planar structural prior on the 3D Gaussians. By constraining one of the scaling axes to approach zero and binding Gaussians to local tangent planes, PGSR represents scenes with geometrically flat Gaussian disks. It introduces multi-view geometric consistency losses, planar regularization, and a specialized meshing scheme that yields exceptionally smooth, photorealistic indoor reconstructions.

---

## 2. Methodology & Key Innovations

1. **Flat Planar Gaussian Representation**:
   Constrains the minimum scale axis $s_3 \ll s_1, s_2$, forcing the 3D Gaussian ellipsoid to collapse into an oriented planar tile. The normal of the tile is directly determined by the smallest eigenvector of the Gaussian covariance matrix:
   $$\mathbf{n}_i = \mathbf{R}_i \begin{bmatrix} 0 & 0 & 1 \end{bmatrix}^\top$$

2. **Multi-View Geometric Consistency Loss**:
   For neighboring camera viewpoints, PGSR projects planar Gaussians across views using homography transformations:
   $$\mathbf{H} = \mathbf{K} \left( \mathbf{R} - \frac{\mathbf{t} \mathbf{n}^\top}{d} \right) \mathbf{K}^{-1}$$
   Enforcing photometric agreement across projected camera patches and eliminating floaters.

3. **Planar Smoothness & Regularization**:
   Penalizes normal deviations among neighboring Gaussians that lie in the same local neighborhood, encouraging smooth, continuous surfaces across walls, tabletops, and floors.

4. **High-Quality Surface Mesh Extraction**:
   Integrates unprojected planar depth into an Open3D or TSDF voxel volume to produce clean triangular meshes with zero floater artifacts.

---

## 3. Suitability for OpenQuestCapture Data

### Data Mapping
- **RGB Images**: Rectified stereo frames ($1728 \times 1728$).
- **Depth Maps**: Metric environment depth maps ($320 \times 320$) can initialize the planar Gaussian centers and enforce scale grounding.
- **Camera Poses**: Metric 6-DoF HMD poses from Quest SLAM.

### Why It Fits Our Dataset
- **Indoor Environment Geometry**: Quest 3 captures predominantly feature man-made architectural rooms (rectilinear walls, ceilings, corridors, desks). PGSR's planar prior is an ideal structural inductive bias for such spaces.
- **Robustness to Moderate View Overlap**: At ~3 FPS walking speed, adjacent frames have distinct baselines. Homography-based planar consistency ensures stable geometric binding across wide-baseline stereo and sequential frames.

---

## 4. Pros & Cons

### Pros
- Outstanding surface reconstruction quality on flat, man-made environments.
- Completely suppresses floater ellipsoids in empty space.
- Delivers both photorealistic novel view synthesis and clean, exportable 3D meshes.
- Well-documented codebase backed by the reputable ZJU3DV research team.

### Cons
- Slower training time compared to vanilla 3DGS due to homography and neighbor search calculations.
- Less suited for highly intricate, organic, non-planar objects (e.g. plants, plush textiles).


# DN-Splatter: Depth and Normal Priors for Gaussian Splatting and Meshing

- **Authors**: Matias Turkulainen, Xu Chen, Iro Laina, Martin R. Oswald
- **Venue**: IEEE/CVF Winter Conference on Applications of Computer Vision (**WACV 2025**)
- **Code Repository**: [https://github.com/maturk/dn-splatter](https://github.com/maturk/dn-splatter) (Nerfstudio-integrated)
- **Project Page**: [https://maturk.github.io/dn-splatter/](https://maturk.github.io/dn-splatter/)

---

## 1. Executive Summary

Standard 3D Gaussian Splatting (3DGS) relies almost solely on RGB photometric re-rendering losses. In challenging indoor settings—such as textureless walls, floors, ceilings, specular highlights, and sparse viewpoints—vanilla 3DGS produces severe geometric floaters, distorted Gaussian ellipsoids, and degraded depth maps. 

**DN-Splatter** addresses these shortcomings by directly incorporating metric depth and surface normal priors into the Gaussian optimization pipeline. It introduces explicit depth alignment and normal consistency regularization, enforcing that the rendered depth and accumulated normals from 3D Gaussians conform to real metric depth sensors or estimated geometric priors. Furthermore, it enables direct, high-fidelity mesh extraction using Poisson surface reconstruction or marching cubes on the regularized Gaussians.

---

## 2. Methodology & Key Innovations

1. **Depth Regularization Loss**:
   DN-Splatter introduces a multi-scale depth loss between the rendered expected depth $\hat{D}$ and the sensor/prior depth $D$:
   $$\mathcal{L}_{\text{depth}} = \|\hat{D} - D\|_1 + \lambda_{\text{grad}} \|\nabla \hat{D} - \nabla D\|_1$$
   This ensures depth edge preservation while smoothing flat regions.

2. **Normal Consistency Loss**:
   Surface normals rendered from the Gaussians are constrained against pseudo-ground-truth normals derived from depth gradients or monocular normal estimators (e.g., Omnidata):
   $$\mathcal{L}_{\text{normal}} = 1 - \langle \hat{N}, N_{\text{prior}} \rangle$$

3. **Geometry-Aware Gaussian Densification & Pruning**:
   Instead of relying solely on RGB view-space positional gradients $\nabla p$ for cloning and splitting, DN-Splatter guides densification using depth error residuals, preventing runaway growth of unconstrained floaters in free space.

4. **Integration with Nerfstudio**:
   Fully modularized within the Nerfstudio ecosystem, making it straightforward to load custom datasets with camera poses, RGB frames, and corresponding depth maps.

---

## 3. Suitability for OpenQuestCapture Data

### Data Mapping
- **RGB Images**: Uses the rectified $1728 \times 1728$ stereo passthrough frames (`left_camera_raw`, `right_camera_raw`).
- **Depth Maps**: Directly consumes the metric $320 \times 320$ float32 environment depth maps (`left_depth`, `right_depth`), upsampled/bilinearly aligned to camera resolution.
- **Camera Poses**: Uses Quest 6-DoF SLAM poses (`hmd_poses.csv` / `sync_slate.csv`), converted into standard COLMAP / Nerfstudio camera transform format.

### Why It Fits Our Dataset
- **Textureless Indoor Walls**: OpenQuest captures are primarily indoor scenes where walls, tables, and floors lack strong texture features. Without depth regularization, standard 3DGS creates huge floating Gaussians; DN-Splatter clamps them to the real Quest depth boundary.
- **Metric Scale Consistency**: Quest's environment depth is in absolute meters, matching the physical metric scale of the HMD tracking poses. DN-Splatter natively optimizes in metric space.

---

## 4. Pros & Cons

### Pros
- Direct drop-in support for metric depth maps and camera poses.
- Built on Nerfstudio, offering easy dataset ingestion, interactive web viewer, and active maintenance.
- Strong suppression of floaters and artifacts behind camera trajectories.
- Supports downstream surface mesh reconstruction directly from regularized Gaussians.

### Cons
- Requires upsampling the $320 \times 320$ Quest depth to match the $1728 \times 1728$ RGB image resolution.
- Depth sensor noise at grazing angles or thin edges can introduce minor geometric bias if depth loss weights are set too high.


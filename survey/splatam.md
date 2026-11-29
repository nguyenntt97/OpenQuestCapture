# SplaTAM: Splat, Track & Map 3D Gaussians for Dense RGB-D SLAM

- **Authors**: Nikhil Keetha, Jay Karhade, Krishna Murthy Jatavallabhula, Shuang Li, Saurabh Gupta, Sebastian Scherer
- **Venue**: IEEE/CVF Conference on Computer Vision and Pattern Recognition (**CVPR 2024**)
- **Code Repository**: [https://github.com/spla-tam/SplaTAM](https://github.com/spla-tam/SplaTAM)
- **Project Page**: [https://spla-tam.github.io/](https://spla-tam.github.io/)

---

## 1. Executive Summary

Traditional dense RGB-D SLAM algorithms either rely on voxel grids / TSDFs (which lack photorealistic view-dependent rendering) or coordinate networks like NeRFs (which suffer from catastrophic forgetting and slow convergence). 

**SplaTAM** is one of the foundational works introducing 3D Gaussian Splatting as the unified underlying map representation for dense RGB-D SLAM. By operating directly on incoming streams of RGB-D frames, SplaTAM simultaneously optimizes camera tracking (via gradient backpropagation into camera SE(3) poses) and incrementally expands the 3D Gaussian map (via silhouette and depth densification). It achieves high-accuracy tracking, zero catastrophic forgetting, and real-time photorealistic novel view synthesis.

---

## 2. Methodology & Key Innovations

1. **Explicit Volumetric 3DGS Scene Map**:
   Instead of storing latent feature codes, the map is represented solely as an explicit collection of 3D Gaussians $\{\mathbf{\mu}_i, \mathbf{\Sigma}_i, c_i, \alpha_i\}$.

2. **Differentiable Camera Tracking via Rendered Depth & Color**:
   When a new RGB-D frame arrives, the current map is splatted into the estimated camera pose. The camera pose transformation matrix $\mathbf{T}_{WC} \in \mathrm{SE}(3)$ is optimized by minimizing a combination of photometric RGB loss and geometric depth loss:
   $$\mathcal{L}_{\text{track}} = \lambda_{\text{color}} \|\hat{I} - I\|_1 + \lambda_{\text{depth}} \|\hat{D} - D\|_1$$
   Because 3DGS rasterization is analytically differentiable with respect to camera extrinsics, tracking converges in only a few gradient descent iterations.

3. **Silhouette-Guided Gaussian Densification & Mapping**:
   SplaTAM identifies unmapped or poorly reconstructed regions by computing an opacity silhouette:
   $$S = 1 - \prod_{i \in \mathcal{N}} (1 - \alpha_i)$$
   Pixels where $S < S_{\text{thresh}}$ indicate unmapped volume. New 3D Gaussians are directly initialized using back-projected metric depth pixels:
   $$\mathbf{\mu}_{\text{new}} = \mathbf{T}_{WC} \left( D(u, v) \mathbf{K}^{-1} [u, v, 1]^\top \right)$$

4. **Zero Catastrophic Forgetting**:
   Because Gaussians have localized spatial influence, optimizing newly observed regions does not alter previously mapped regions far away.

---

## 3. Suitability for OpenQuestCapture Data

### Data Mapping
- **RGB Images**: Rectified stream from left/right cameras.
- **Depth Maps**: Direct input for back-projection and depth tracking loss ($320 \times 320$ float32 `.raw`).
- **Camera Poses**: Can use Quest SLAM poses as strong prior / initialization, or refine them online through SplaTAM's tracking optimizer.

### Why It Fits Our Dataset
- **Sequential Streaming Input**: OpenQuestCapture records continuous temporal sequences (e.g. 354 consecutive frames at ~3 FPS). SplaTAM is natively designed to process streaming time-series frames sequentially.
- **Direct Depth Initialization**: SplaTAM initializes Gaussians directly from back-projected depth maps rather than relying on SfM sparse point clouds (e.g., COLMAP), eliminating the need for slow offline feature matching.

---

## 4. Pros & Cons

### Pros
- Direct end-to-end processing of streaming RGB-D frames.
- No dependency on COLMAP or offline SfM preprocessing.
- Joint tracking and mapping capability (can refine or verify Quest tracking poses).
- Clean explicit map expansion with no catastrophic forgetting.

### Cons
- High GPU memory consumption as scene size scales (accumulates millions of Gaussians in large multi-room spaces).
- Tracking optimization can slip if incoming depth maps have large missing invalid holes.


# RaDe-GS: Rasterizing Depth in Gaussian Splatting

- **Authors**: Baowen Zhang, Chuan Fang, Rakesh Shrestha, Yixun Liang, Xiaoxiao Long, Ping Tan
- **Venue**: ACM Transactions on Graphics (**ACM TOG 2024**) / SIGGRAPH Asia
- **Code Repository**: [https://github.com/HKUST-SAIL/RaDe-GS](https://github.com/HKUST-SAIL/RaDe-GS)
- **Project Page**: [https://rade-gs.github.io/](https://rade-gs.github.io/)

---

## 1. Executive Summary

In original 3D Gaussian Splatting, the rasterizer computes accumulated RGB color using alpha blending along each tile/pixel, but it does not produce physically grounded depth rasterization. Heuristic approaches that simply blend Gaussian center z-coordinates ($\sum T_i \alpha_i z_i$) suffer from severe ray-depth projection bias, leading to distorted depth boundaries and inaccurate geometry.

**RaDe-GS** introduces a mathematically rigorous, differentiable depth rasterization algorithm that integrates ray-Gaussian intersection depth within the splatting pipeline. By solving the analytical median and expected depth formulation during forward and backward rasterization passes, RaDe-GS allows direct, accurate depth map rendering and exact depth-to-geometry supervision from physical depth sensors.

---

## 2. Methodology & Key Innovations

1. **Exact Differentiable Ray-Gaussian Depth Rasterization**:
   Rather than treating each Gaussian as a point-depth sample at its center $\mathbf{\mu}$, RaDe-GS calculates the exact intersection distance of the camera ray $\mathbf{r}(t) = \mathbf{o} + t \mathbf{d}$ with the Gaussian density isosurface, enabling perspective-correct depth accumulation:
   $$\hat{D}(\mathbf{r}) = \sum_{i \in \mathcal{N}} T_i \alpha_i t_i$$
   where $t_i$ is the exact ray-ellipsoid depth coordinate.

2. **Differentiable Median Depth Estimator**:
   In addition to expected depth, RaDe-GS formulates a differentiable median depth estimator that is resilient to semi-transparent fog and outlier Gaussians near boundaries.

3. **Direct Depth Sensor Supervision**:
   With exact depth rasterization in CUDA, RaDe-GS seamlessly incorporates sensor depth loss:
   $$\mathcal{L}_{\text{sensor}} = \sum_{\mathbf{r} \in \Omega} |\hat{D}(\mathbf{r}) - D_{\text{sensor}}(\mathbf{r})|$$
   Directly pulling Gaussian centers towards physical scene boundaries.

4. **Surface Normal Regularization via Rendered Depth**:
   Computes rendered surface normals directly from the analytically differentiable depth buffer, aligning them with multi-view photo-consistency constraints.

---

## 3. Suitability for OpenQuestCapture Data

### Data Mapping
- **RGB Images**: Rectified stereo pairs ($1728 \times 1728$).
- **Depth Maps**: Directly feeds Quest's metric $320 \times 320$ environment depth maps into the CUDA depth rasterizer loss.
- **Camera Poses**: 6-DoF HMD tracking poses.

### Why It Fits Our Dataset
- **Sensor-to-Render Alignment**: OpenQuestCapture produces physical float32 metric depth maps. RaDe-GS is specifically engineered to supervise 3D Gaussians using physical depth sensors without the artifacts caused by naive depth blending.
- **High-Speed Depth Gradient Backpropagation**: Because depth rasterization is implemented in optimized CUDA kernels, incorporating the Quest depth maps adds almost zero training time overhead compared to standard 3DGS.

---

## 4. Pros & Cons

### Pros
- Mathematically rigorous ray-Gaussian depth rasterization without heuristic depth shortcuts.
- Native CUDA kernel support for direct metric depth loss.
- Fast training and inference speed (maintains >100 FPS real-time rendering).
- Significantly sharper edge boundaries in reconstructed depth and novel RGB views.

### Cons
- Slightly higher CUDA memory footprint during training due to depth gradient buffers.
- Requires compilation of custom CUDA rasterizer extensions (`diff-gaussian-rasterization` fork).


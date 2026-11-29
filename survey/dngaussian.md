# DNGaussian: Optimizing Sparse-View 3D Gaussian Radiance Fields with Global-Local Depth Normalization

- **Authors**: Jiawei Fei, Junhao Xiao, Songpengcheng Qiu, Shaohua Gao, Keqiang Li
- **Venue**: IEEE/CVF Conference on Computer Vision and Pattern Recognition (**CVPR 2024**)
- **Code Repository**: [https://github.com/Fictionarry/DNGaussian](https://github.com/Fictionarry/DNGaussian)
- **Project Page**: [https://fictionarry.github.io/DNGaussian/](https://fictionarry.github.io/DNGaussian/)

---

## 1. Executive Summary

Standard 3D Gaussian Splatting relies on hundreds of densely captured viewpoints with heavy visual overlap. When viewpoints are sparse or have wide baseline spacing (e.g., walking at regular pace with ~3 FPS capture rate), 3DGS suffers from catastrophic overfitting: Gaussians cluster into flat, 2D "billboards" hugging the training camera frustums, resulting in severe degradation and needle-like artifacts from novel viewpoints.

**DNGaussian** solves sparse-view 3DGS optimization by introducing **Global-Local Depth Normalization**. It uses coarse depth priors to anchor global spatial scale and applies a fine-grained local depth ranking loss to regularize surface details. This prevents Gaussians from collapsing onto training camera planes, enabling high-fidelity scene reconstruction from remarkably few input frames.

---

## 2. Methodology & Key Innovations

1. **Global Depth Normalization**:
   To reconcile scale discrepancies between sensor/estimated depth priors and the 3DGS world coordinate frame, DNGaussian estimates optimal affine alignment parameters (scale $s$ and shift $t$) per frame:
   $$D_{\text{norm}} = s \cdot D_{\text{raw}} + t$$
   This ensures that depth supervision remains globally consistent across all camera poses.

2. **Local Depth Ranking Regularization**:
   Rather than enforcing strict point-to-point metric depth matching (which can propagate sensor noise and quantization artifacts), DNGaussian enforces pairwise ordinal depth ranking across local patches:
   $$\mathcal{L}_{\text{rank}} = \sum_{(i, j) \in \mathcal{P}} \max(0, - \operatorname{sgn}(D_i - D_j)(\hat{D}_i - \hat{D}_j) + m)$$
   This preserves fine geometric edges and surface contours without overfitting to depth sensor noise.

3. **Depth-Guided Adaptive Gaussian Densification**:
   Restricts Gaussian densification (splitting and cloning) to high-gradient depth edge regions and geometric boundaries, avoiding the creation of spurious floaters in open space.

---

## 3. Suitability for OpenQuestCapture Data

### Data Mapping
- **RGB Images**: Rectified stereo frames ($1728 \times 1728$).
- **Depth Maps**: Metric float32 depth ($320 \times 320$), perfectly suited for global scale alignment and local ranking supervision.
- **Camera Poses**: 6-DoF HMD tracking poses.

### Why It Fits Our Dataset
- **Modest Frame Rate (~3 FPS)**: At walking speed, a 3 FPS capture has larger inter-frame baselines than standard 30–60 FPS video. DNGaussian is explicitly designed to handle sparse baselines and wide inter-frame steps where vanilla 3DGS fails.
- **Low-Resolution Depth Handling**: Quest's depth is $320 \times 320$ while RGB is $1728 \times 1728$. Direct $L_1$ depth losses can cause pixelation artifacts; DNGaussian's local ranking loss naturally accommodates resolution mismatches between depth sensors and RGB sensors.

---

## 4. Pros & Cons

### Pros
- Exceptional robustness when training views are sparsely sampled.
- Global-local depth normalization handles sensor noise and resolution mismatches gracefully.
- Completely prevents the classic "billboard" overfitting artifact of 3DGS.
- Open-source, easy to train on custom datasets with posed images and depth maps.

### Cons
- Primarily geared towards offline batch reconstruction rather than online real-time SLAM.
- Pairwise ranking loss computation on large patch samples adds slight training compute overhead.


# FSGS: Real-Time Few-shot View Synthesis using Gaussian Splatting

- **Authors**: Zehao Zhu, Zhiwen Fan, Yifan Jiang, Zhangyang Wang
- **Venue**: European Conference on Computer Vision (**ECCV 2024**)
- **Code Repository**: [https://github.com/VITA-Group/FSGS](https://github.com/VITA-Group/FSGS)
- **Project Page**: [https://zehaozhu.github.io/FSGS/](https://zehaozhu.github.io/FSGS/)

---

## 1. Executive Summary

Standard 3DGS fails catastrophically when trained on few-shot or sparse input views, collapsing into overfitted artifacts and floating planar shards. While neural implicit models (NeRFs) use cross-view feature transformers or pre-trained visual priors to handle few views, their rendering speeds are far from real-time.

**FSGS (Few-Shot Gaussian Splatting)** establishes the first high-performance framework for few-shot view synthesis using 3D Gaussians. By leveraging depth priors to initialize 3D Gaussian geometry and introducing a novel **pseudo-view hallucination strategy with cross-view consistency**, FSGS regularizes unobserved view angles, achieving state-of-the-art visual quality under sparse supervision while preserving real-time rendering speed (>100 FPS).

---

## 2. Methodology & Key Innovations

1. **Depth-Guided Geometry Initialization**:
   Instead of initializing Gaussians with sparse SfM points (which are severely lacking in sparse captures), FSGS unprojects dense depth maps into 3D space to populate initial Gaussian positions, scales, and colors.

2. **Pseudo-View Generation & Regularization**:
   To prevent Gaussians from overfitting to existing training viewpoints, FSGS interpolates virtual camera viewpoints between neighboring training poses. It renders the scene from these virtual poses and regularizes them using monocular depth priors and pre-trained image foundation models.

3. **Scale & Opacity Distribution Constraints**:
   Constrains Gaussian scale ratios and clamps extreme opacity jumps, preventing individual Gaussians from expanding into massive blurry clouds that obstruct novel sightlines.

4. **Depth Edge-Preserving Loss**:
   Applies an edge-aware smoothness loss to ensure that rendered depth conforms to scene discontinuities without smearing across object boundaries:
   $$\mathcal{L}_{\text{edge}} = \sum |\nabla \hat{D}| \cdot \exp(-|\nabla I|)$$

---

## 3. Suitability for OpenQuestCapture Data

### Data Mapping
- **RGB Images**: Posed stereo passthrough frames ($1728 \times 1728$).
- **Depth Maps**: Unprojected to provide dense point-cloud initialization directly without running slow COLMAP feature extraction.
- **Camera Poses**: Metric 6-DoF poses.

### Why It Fits Our Dataset
- **Sparse Keyframe Downsampling**: If users capture data with fast walking or skip frames to save storage/compute, FSGS provides the highest quality reconstruction from sparse subsets of frames (e.g. 1 FPS or every 5th frame).
- **Eliminates SfM Preprocessing**: By unprojecting Quest depth directly into initial Gaussians, users can skip COLMAP point cloud generation entirely.

---

## 4. Pros & Cons

### Pros
- Outstanding reconstruction quality with sparse or downsampled frame sets.
- Direct depth-based point cloud initialization eliminates dependency on SfM points.
- Novel pseudo-view consistency ensures clean interpolation between distant capture poses.
- Maintains full 3DGS rendering speed (>100 FPS).

### Cons
- Training time is higher due to virtual pseudo-view rendering and regularization loops.
- Over-smoothing can occur on complex multi-layered geometries if edge loss is tuned too aggressively.


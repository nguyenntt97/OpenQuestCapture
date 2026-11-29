# Gaussian Splatting SLAM (MonoGS)

- **Authors**: Hidenobu Matsuki, Riku Murai, Paul H. J. Kelly, Andrew J. Davison
- **Venue**: IEEE/CVF Conference on Computer Vision and Pattern Recognition (**CVPR 2024 Highlight & Best Demo Award**)
- **Code Repository**: [https://github.com/muskie82/MonoGS](https://github.com/muskie82/MonoGS)
- **Project Page**: [https://muskie82.github.io/MonoGS/](https://muskie82.github.io/MonoGS/)

---

## 1. Executive Summary

MonoGS was the first dense visual SLAM system capable of operating with a **monocular camera**, while also natively providing first-class support for **stereo** and **RGB-D** sensors. It utilizes 3D Gaussians as the singular, unified representation across the entire SLAM stack: for camera tracking, 3D map representation, keyframe management, and photorealistic view synthesis.

By formulating continuous camera tracking as an optimization over Gaussian projection gradients and incorporating geometric verification, MonoGS establishes a benchmark for real-time online SLAM with explicit radiance fields.

---

## 2. Methodology & Key Innovations

1. **Unified 3DGS Representation for SLAM**:
   Replaces multi-stage pipelines (feature detectors, depth maps, TSDFs, meshers) with a single continuous set of 3D Gaussians updated on the fly.

2. **Differentiable Pose Tracking via Gaussian Splatting**:
   Tracks camera motion by holding the Gaussian parameters fixed and differentiating the rendered RGB and depth loss directly with respect to the camera Lie algebra pose $\mathfrak{se}(3)$:
   $$\mathbf{T}^* = \arg\min_{\mathbf{T}} \left( \|\hat{I}(\mathbf{T}) - I\|_1 + \lambda_D \|\hat{D}(\mathbf{T}) - D\|_1 \right)$$

3. **Multi-Camera & Stereo Modality Support**:
   MonoGS supports single-camera, stereo rig, and RGB-D modalities. When stereo pairs are provided (as in OpenQuestCapture), it uses the known fixed stereo baseline to strictly anchor the absolute metric scale and eliminate monocular scale drift.

4. **Keyframe-Based Map Refinement**:
   Maintains a keyframe database based on visual overlap and co-visibility. Periodic bundle adjustment optimizes both camera poses and 3D Gaussian attributes in the background.

---

## 3. Suitability for OpenQuestCapture Data

### Data Mapping
- **RGB Images**: Stereo left and right streams (`left_camera_raw`, `right_camera_raw`).
- **Depth Maps**: Environment depth maps (`left_depth`, `right_depth`).
- **Camera Poses**: Can run in pure tracking mode (verifying against Quest SLAM poses) or in pose-guided mapping mode.

### Why It Fits Our Dataset
- **Native Stereo + Depth Input**: OpenQuest captures both left and right camera feeds simultaneously with a calibrated stereo baseline (~64 mm). MonoGS is one of the few SLAM frameworks with native stereo + depth multi-camera ingestion out of the box.
- **Accurate Metric Scale Anchor**: Stereo baseline + metric depth eliminates scale ambiguity and drift along the trajectory.

---

## 4. Pros & Cons

### Pros
- Supports stereo pairs and RGB-D cameras natively.
- High-profile, award-winning framework (CVPR 2024 Highlight & Best Demo) with clean, documented code.
- Capable of tracking from scratch or consuming external prior poses.
- Interactive real-time visualizer allowing live inspection of the 3DGS map.

### Cons
- High GPU memory demand during extended runs without aggressive Gaussian pruning.
- Can be sensitive to sudden fast head rotations or significant motion blur in passthrough cameras.


# Gaussian-SLAM: Photo-realistic Dense SLAM with Gaussian Splatting

- **Authors**: Vladimir Yugay, Yue Li, Theo Gevers, Martin R. Oswald
- **Venue**: European Conference on Computer Vision (**ECCV 2024**)
- **Code Repository**: [https://github.com/VladimirYugay/Gaussian-SLAM](https://github.com/VladimirYugay/Gaussian-SLAM)
- **Project Page**: [https://vladimiryugay.github.io/gaussian_slam/](https://vladimiryugay.github.io/gaussian_slam/)

---

## 1. Executive Summary

Online dense visual SLAM methods that use neural implicit representations (NeRFs) struggle with high computational latency and local artifact generation during real-time exploration. While basic 3D Gaussian SLAM architectures overcome the speed obstacle, they tend to overfit to current views, struggle with large-scale scene expansion, and fail to handle wide camera trajectories smoothly.

**Gaussian-SLAM** introduces a structured sub-mapping strategy for 3D Gaussian Splatting SLAM. Rather than maintaining a single monolithic Gaussian cloud that grows unboundedly, Gaussian-SLAM segments the trajectory into localized sub-maps with geometric anchoring. By combining keyframe selection, spatial bounding, and multi-view bundle adjustment, Gaussian-SLAM achieves state-of-the-art camera tracking and photorealistic dense mapping on real-world indoor sequences.

---

## 2. Methodology & Key Innovations

1. **Sub-Mapping Architecture**:
   Divides the environment into discrete, bounded local Gaussian sub-maps tied to specific camera keyframes. When the camera navigates away from the active sub-map into new space, a new sub-map is automatically spawned. This bounds GPU memory and prevents gradient dilution across distant scene parts.

2. **Sub-Map Merging & Global Consistency**:
   Overlapping sub-maps are periodically aligned and fused via covisibility graph optimizations, maintaining global consistency across loop closures.

3. **Keyframe-Based Joint Optimization**:
   Maintains a sliding window of co-visible keyframes. Both the camera poses and Gaussian attributes within the active sub-maps are refined using joint RGB and depth photometric losses:
   $$\mathcal{L} = (1 - \lambda) \|\hat{I} - I\|_1 + \lambda \|\hat{D} - D\|_1 + \mathcal{L}_{\text{reg}}$$

4. **Isotropic Regularization**:
   Penalizes Gaussians that elongate excessively along camera view directions, preventing "spike" artifacts in unobserved background regions.

---

## 3. Suitability for OpenQuestCapture Data

### Data Mapping
- **RGB Images**: Rectified $1728 \times 1728$ camera frames.
- **Depth Maps**: Metric float32 environment depth ($320 \times 320$).
- **Camera Poses**: Metric 6-DoF poses used to initialize sub-map transforms.

### Why It Fits Our Dataset
- **Long Walking Trajectories**: OpenQuestCapture sessions often involve walking around multiple rooms or large areas (e.g., our test recording traverses 35.4 meters over 2 minutes). Sub-mapping prevents memory crashes and maintains local fidelity across the entire route.
- **Robust Keyframe Filtering**: Capturing at ~3 FPS naturally forms a sequence of distinct keyframe baselines that fit directly into Gaussian-SLAM's covisibility graph.

---

## 4. Pros & Cons

### Pros
- Highly scalable sub-mapping strategy avoids monolithic GPU memory blowup.
- Robust tracking and mapping on long, loopy indoor trajectories.
- Isotropic regularization keeps Gaussians compact and prevents long spikes.
- Active open-source implementation evaluated rigorously on ScanNet and Replica.

### Cons
- Slightly higher pipeline complexity (sub-map lifecycle management, spawning, merging).
- Sub-map boundary seams can occasionally show slight exposure/color discrepancies if lighting changes drastically along the walk.


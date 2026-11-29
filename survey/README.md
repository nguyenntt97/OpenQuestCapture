# Survey of SOTA 3D Gaussian Splatting (3DGS) Methods for OpenQuestCapture Data

This survey examines recent (2024–2025), peer-reviewed state-of-the-art methods with publicly available source code that can reconstruct high-quality 3D Gaussian Splatting (3DGS) scenes from the sensor data recorded by **OpenQuestCapture**.

---

## 1. Input Data Profile from OpenQuestCapture

A standard capture session (e.g., `received_recordings/20261030_153300`) provides the following synchronized sensor modalities:

| Sensor / Modality | Data Format | Resolution / Rate | Characteristics & Constraints |
| :--- | :--- | :--- | :--- |
| **Stereo Passthrough RGB** | Raw YUV / RGB (`left_camera_raw`, `right_camera_raw`) | $1728 \times 1728$, ~3 FPS | Calibrated pinhole stereo rig (fixed baseline $\approx 64\text{ mm}$), rectified square field of view. |
| **Environment Depth** | Metric float32 `.raw` (`left_depth`, `right_depth`) | $320 \times 320$, ~3 FPS | Real-time metric depth from Meta Quest's occlusion subsystem ($0.1\text{m} - \infty$ range). |
| **6-DoF Headset Tracking Poses** | CSV logs (`hmd_poses.csv`, `left/right_depth_descriptors.csv`) | High frequency & per-frame | Monotonic metric camera positions and quaternion rotations from Quest VIO/SLAM. |
| **Capture Motion** | Continuous stream (~3 FPS) | ~0.10 m step size | Continuous walking trajectory (~35 m over 2 mins) without manual snapshot stops. |

### Key Reconstruction Challenges:
1. **Indoor Textureless Surfaces**: Walls, ceilings, and floors in VR captures lack dense high-contrast textures, causing standard 3DGS to generate blurry floating Gaussians.
2. **Resolution Mismatch**: Depth maps are $320 \times 320$, whereas RGB frames are $1728 \times 1728$.
3. **Capture Cadence (~3 FPS)**: Compared to 60 FPS video, ~3 FPS has larger inter-frame baselines, meaning algorithms must handle wider angular changes between sequential frames.

---

## 2. Categorization of SOTA Methods

The surveyed methods are grouped into three distinct paradigms based on their optimization strategy and pipeline structure:

```
                                SOTA 3DGS Methods for OpenQuest Data
                                                  │
          ┌───────────────────────────────────────┼──────────────────────────────────────┐
          │                                       │                                      │
          ▼                                       ▼                                      ▼
      Group 1                                 Group 2                                Group 3
Offline Depth-Supervised &              Online RGB-D 3DGS SLAM                 Sparse-View & Prior-Guided
  Surface-Regularized 3DGS                 (Stream / Mapping)                             3DGS
  • DN-Splatter (WACV 2025)               • SplaTAM (CVPR 2024)                  • DNGaussian (CVPR 2024)
  • 2DGS (SIGGRAPH 2024)                  • Gaussian-SLAM (ECCV 2024)            • FSGS (ECCV 2024)
  • RaDe-GS (ACM TOG 2024)                • MonoGS (CVPR 2024 Highlight)         • MVSGaussian (ECCV 2024)
  • PGSR (IEEE TVCG 2024)
```

---

## 3. Group Summaries: Pros and Cons for OpenQuestCapture Data

### Group 1: Offline Depth-Supervised & Surface-Regularized 3DGS
*Methods: [DN-Splatter](dn_splatter.md), [2DGS](2d_gaussian_splatting.md), [RaDe-GS](rade_gs.md), [PGSR](pgsr.md)*

These methods perform global batch optimization over the complete set of recorded poses and frames, incorporating explicit depth rasterization, normal priors, planar constraints, or surfel representations.

* **Pros**:
  - **Highest Photometric & Geometric Fidelity**: Produces the sharpest novel views and suppresses floater artifacts on flat indoor walls.
  - **Direct Mesh Extraction**: Methods like 2DGS and DN-Splatter allow direct TSDF fusion and Poisson surface reconstruction, converting captures into exportable 3D meshes (OBJ/PLY).
  - **Exact Sensor Depth Supervision**: RaDe-GS and DN-Splatter natively backpropagate gradients from the physical Quest depth maps into Gaussian coordinates.
* **Cons**:
  - **Offline Processing Time**: Requires a post-capture training session (typically 10–30 minutes on a desktop GPU).
  - **Pose Formatting Requirement**: Input data must be formatted into standard COLMAP coordinate conventions (`cameras.txt`, `images.txt`).
  - **Depth Upsampling Required**: The $320 \times 320$ Quest depth must be bilinearly or edge-preservingly scaled to match the $1728 \times 1728$ RGB camera frame.

---

### Group 2: Online RGB-D 3D Gaussian Splatting SLAM
*Methods: [SplaTAM](splatam.md), [Gaussian-SLAM](gaussian_slam.md), [MonoGS](monogs.md)*

These methods treat the capture as a continuous temporal stream of RGB-D frames, performing simultaneous camera tracking (or pose refinement) and progressive 3D Gaussian map construction.

* **Pros**:
  - **Native Streaming Ingestion**: Directly matches OpenQuestCapture's sequential capture flow (frame-by-frame processing without batch COLMAP preprocessing).
  - **Zero Dependency on SfM Preprocessing**: Gaussians are initialized by directly unprojecting the Quest depth maps into 3D world space.
  - **Pose Refinement**: Can refine Quest HMD poses against photometric image gradients to eliminate residual tracking jitter.
  - **Multi-Camera / Stereo Support**: MonoGS natively supports calibrated stereo pairs (`left_camera_raw` + `right_camera_raw`) and depth simultaneously.
* **Cons**:
  - **GPU Memory Scaling**: As users walk across large spaces (tens of meters), accumulating millions of Gaussians in video memory can become a bottleneck unless sub-mapping (Gaussian-SLAM) is used.
  - **Drift on Missing Depth**: In regions where Quest environment depth has invalid reflections or holes, tracking can experience local drift.

---

### Group 3: Sparse-View & Prior-Guided 3DGS
*Methods: [DNGaussian](dngaussian.md), [FSGS](fsgs.md), [MVSGaussian](mvsgaussian.md)*

These methods are designed for scenarios where views are sparsely spaced, or where instant feed-forward 3D reconstruction is desired from stereo cost-volumes.

* **Pros**:
  - **Robust to Moderate Frame Rates (~3 FPS)**: Standard 3DGS overfits when frame spacing is wide; DNGaussian and FSGS prevent Gaussian "billboarding" through depth ranking and pseudo-view hallucination.
  - **Feed-Forward Rapid Preview**: MVSGaussian uses epipolar stereo geometry across Quest's left and right cameras to generate an instant 3D Gaussian scene in seconds without full iterative training.
  - **Tolerant of Depth Sensor Noise**: DNGaussian uses ordinal depth ranking rather than absolute $L_1$ metric matching, making it resilient to depth resolution discrepancies ($320 \times 320$ vs $1728 \times 1728$).
* **Cons**:
  - **Training Complexity**: FSGS requires virtual camera rendering and foundation model regularization, increasing training time per step.
  - **Domain Transfer Sensitivity**: Feed-forward networks (MVSGaussian) require pre-trained weights that align with indoor room distributions.

---

## 4. Comprehensive SOTA Comparison Matrix

| Method | Group | Venue & Year | Primary Supervision / Priors | Native Inputs Supported | Official Code Repository | Suitability for Quest 3 Data |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| **[DN-Splatter](dn_splatter.md)** | Group 1 | **WACV 2025** | Metric Depth + Normals (Nerfstudio) | Posed RGB + Depth | [`maturk/dn-splatter`](https://github.com/maturk/dn-splatter) | ⭐⭐⭐⭐⭐ (Ideal for indoor rooms & meshing) |
| **[2DGS](2d_gaussian_splatting.md)** | Group 1 | **SIGGRAPH 2024** | 2D Surfel Disks + Depth Distortion | Posed RGB (+ Depth) | [`hbb1/2d-gaussian-splatting`](https://github.com/hbb1/2d-gaussian-splatting) | ⭐⭐⭐⭐⭐ (Best geometry & surface reconstruction) |
| **[RaDe-GS](rade_gs.md)** | Group 1 | **ACM TOG 2024** | Exact Ray-Gaussian Differentiable Depth | Posed RGB + Depth | [`HKUST-SAIL/RaDe-GS`](https://github.com/HKUST-SAIL/RaDe-GS) | ⭐⭐⭐⭐⭐ (Best exact depth sensor supervision) |
| **[PGSR](pgsr.md)** | Group 1 | **IEEE TVCG 2024** | Planar Gaussians + Homography Consistency | Posed RGB (+ Depth) | [`zju3dv/PGSR`](https://github.com/zju3dv/PGSR) | ⭐⭐⭐⭐ (Superior for rectilinear flat walls/floors) |
| **[SplaTAM](splatam.md)** | Group 2 | **CVPR 2024** | Online Silhouette + Depth Tracking | Streaming RGB-D | [`spla-tam/SplaTAM`](https://github.com/spla-tam/SplaTAM) | ⭐⭐⭐⭐⭐ (Best for direct stream ingestion & no COLMAP) |
| **[Gaussian-SLAM](gaussian_slam.md)**| Group 2 | **ECCV 2024** | Sub-mapping + Keyframe Bundle Adjustment | Streaming RGB-D | [`VladimirYugay/Gaussian-SLAM`](https://github.com/VladimirYugay/Gaussian-SLAM) | ⭐⭐⭐⭐⭐ (Best for long walking trajectories >30m) |
| **[MonoGS](monogs.md)** | Group 2 | **CVPR 2024 Highlight**| Unified 3DGS SLAM + Photometric Tracking | Monocular, Stereo, RGB-D | [`muskie82/MonoGS`](https://github.com/muskie82/MonoGS) | ⭐⭐⭐⭐⭐ (Natively supports Quest stereo + depth rig) |
| **[DNGaussian](dngaussian.md)** | Group 3 | **CVPR 2024** | Global-Local Depth Normalization & Ranking | Sparse Posed RGB + Depth | [`Fictionarry/DNGaussian`](https://github.com/Fictionarry/DNGaussian) | ⭐⭐⭐⭐ (Best when downsampling frames) |
| **[FSGS](fsgs.md)** | Group 3 | **ECCV 2024** | Pseudo-view Hallucination + Depth Priors | Sparse Posed RGB + Depth | [`VITA-Group/FSGS`](https://github.com/VITA-Group/FSGS) | ⭐⭐⭐⭐ (Robust novel-view interpolation) |
| **[MVSGaussian](mvsgaussian.md)** | Group 3 | **ECCV 2024** | Cost-Volume Epipolar Geometry | Calibrated Multi-View / Stereo | [`TQTQliu/MVSGaussian`](https://github.com/TQTQliu/MVSGaussian) | ⭐⭐⭐⭐ (Fastest feed-forward stereo preview) |

---

## 5. Practical Implementation Recommendations

### Scenario A: Highest Quality Offline Scene Reconstruction & Mesh Extraction
- **Recommended**: **[2DGS](2d_gaussian_splatting.md)** or **[DN-Splatter](dn_splatter.md)**.
- **Workflow**:
  1. Convert OpenQuest YUV frames into PNGs and format HMD poses into COLMAP format (using the companion `quest-3d-reconstruction` scripts).
  2. Upsample the $320 \times 320$ `.raw` depth maps to $1728 \times 1728$ using bilateral or edge-guided filtering.
  3. Train DN-Splatter or 2DGS.
  4. Extract surface meshes directly using TSDF / Poisson surface extraction.

### Scenario B: Direct Stream Processing without COLMAP / SfM
- **Recommended**: **[SplaTAM](splatam.md)** or **[Gaussian-SLAM](gaussian_slam.md)**.
- **Workflow**:
  1. Feed sequential frames and depth maps directly in timestamp order.
  2. Use Quest 6-DoF tracking poses as initial camera poses.
  3. Allow the SLAM optimizer to refine tracking and initialize Gaussians directly from back-projected depth.
  4. Gaussian-SLAM's sub-mapping prevents VRAM exhaustion on long captures (>100 frames).

### Scenario C: Native Stereo Rig Ingestion
- **Recommended**: **[MonoGS](monogs.md)**.
- **Workflow**:
  1. Utilize both `left_camera_raw` and `right_camera_raw` with the known ~64 mm stereo baseline.
  2. Enforce rigid stereo baseline geometry during tracking, eliminating scale drift and reinforcing metric depth consistency.


"""
Convert an OpenQuestCapture recording into a DN-Splatter (nerfstudio) dataset.

Steps:
  1. Decode the YUV passthrough frames to RGB (companion quest-3d-reconstruction code).
  2. Estimate per-pixel depth confidences by multi-view consistency.
  3. Fuse the confidence-filtered Quest depth maps into a TSDF and extract a mesh.
  4. Raycast the mesh from every RGB camera to get dense, color-aligned depth.
  5. Back-project depth + RGB into a colored point cloud for Gaussian initialisation.
  6. Write images/, depths/ (uint16, mm), sparse_pc.ply and transforms.json.

All geometry is handled in one frame: COLMAP/OpenCV cameras in a world derived from
the Unity tracking space. Two conventions were verified on real captures:
  * depth intrinsics need cx mirrored (W - cx), color intrinsics do not;
  * the output world is gravity aligned, Z-up, in metres, centred on the cameras.
"""

import argparse
import json
import os
import sys
from pathlib import Path

import cv2
import numpy as np
import open3d as o3d
import yaml
from tqdm import tqdm

REPO_ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(REPO_ROOT / "quest-3d-reconstruction" / "scripts"))

from config.reconstruction_config import DepthConfidenceEstimationConfig  # noqa: E402
from config.yuv_to_rgb_config import Yuv2RgbConfig  # noqa: E402
from dataio.data_io import DataIO  # noqa: E402
from models.camera_dataset import CameraDataset  # noqa: E402
from models.side import Side  # noqa: E402
from models.transforms import CoordinateSystem  # noqa: E402
from processing.reconstruction.confidence_estimation.estimate_depth_confidences import (  # noqa: E402
    estimate_depth_confidences,
)
from processing.reconstruction.utils.o3d_utils import integrate  # noqa: E402
from processing.yuv_conversion.convert_yuv_dir import convert_yuv_directory  # noqa: E402

# Raw recording entries linked into the work dir, so the companion code can write
# its caches (RGB, confidences, datasets) there without touching the recording.
RECORDING_ENTRIES = [
    "hmd_poses.csv",
    "left_camera_characteristics.json",
    "right_camera_characteristics.json",
    "left_camera_image_format.json",
    "right_camera_image_format.json",
    "left_camera_raw",
    "right_camera_raw",
    "left_depth",
    "right_depth",
    "left_depth_descriptors.csv",
    "right_depth_descriptors.csv",
]

# COLMAP world (X right, Y down, Z forward) -> Z-up world (X right, Y forward, Z up).
COLMAP_TO_ZUP = np.array([[1, 0, 0], [0, 0, 1], [0, -1, 0]], dtype=np.float64)
# OpenCV camera axes -> OpenGL/nerfstudio camera axes.
OPENCV_TO_OPENGL = np.diag([1.0, -1.0, -1.0, 1.0])


def parse_args():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--recording", type=Path, required=True, help="OpenQuestCapture recording directory.")
    parser.add_argument("--output", type=Path, required=True, help="Output dataset directory.")
    parser.add_argument("--config", type=Path, default=Path(__file__).with_name("config.yml"))
    parser.add_argument("--downscale", type=int, default=None, help="Image downscale factor (overrides config).")
    parser.add_argument("--frame-interval", type=int, default=None, help="Use every N-th RGB frame (overrides config).")
    parser.add_argument("--device", type=str, default=None, help="Open3D device, e.g. CUDA:0 or CPU:0.")
    parser.add_argument("--force", action="store_true", help="Recompute cached intermediate results.")
    return parser.parse_args()


def load_config(path: Path) -> dict:
    with open(path, "r") as f:
        return yaml.safe_load(f)


def resolve_device(name: str) -> o3d.core.Device:
    device = o3d.core.Device(name)
    if device.get_type() == o3d.core.Device.DeviceType.CUDA and not o3d.core.cuda.is_available():
        print(f"[Warning] Open3D was built without CUDA; falling back to CPU:0 instead of {name}.")
        return o3d.core.Device("CPU:0")
    return device


def link_recording(recording: Path, work_dir: Path):
    work_dir.mkdir(parents=True, exist_ok=True)
    for entry in RECORDING_ENTRIES:
        src = (recording / entry).resolve()
        dst = work_dir / entry
        if not src.exists():
            raise FileNotFoundError(f"Recording is missing {entry}: {src}")
        if not dst.exists():
            os.symlink(src, dst)


def to_colmap_cameras(dataset: CameraDataset, mirror_cx: bool) -> tuple[np.ndarray, np.ndarray]:
    """Return (N, 4, 4) camera-to-world matrices in the COLMAP world and (N, 3, 3) intrinsics."""
    transforms = dataset.transforms.convert_coordinate_system(
        target_coordinate_system=CoordinateSystem.COLMAP,
        is_camera=True,
    )
    intrinsics = dataset.get_intrinsic_matrices().astype(np.float64)
    if mirror_cx:
        intrinsics[:, 0, 2] = dataset.widths - intrinsics[:, 0, 2]
    return transforms.extrinsics_cw.astype(np.float64), intrinsics


def fuse_tsdf(data_io: DataIO, cfg: dict, device: o3d.core.Device) -> o3d.t.geometry.VoxelBlockGrid:
    vbg = None
    for side in Side:
        depth_dataset = data_io.depth.load_depth_dataset(side=side, use_cache=True)
        # The companion integrate() mirrors cx itself, so only the extrinsics are converted here.
        depth_dataset.transforms = depth_dataset.transforms.convert_coordinate_system(
            target_coordinate_system=CoordinateSystem.COLMAP,
            is_camera=True,
        )
        vbg = integrate(
            dataset=depth_dataset,
            depth_data_io=data_io.depth,
            side=side,
            use_confidence_filtered_depth=cfg["use_confidence_filtered_depth"],
            confidence_threshold=cfg["confidence_threshold"],
            valid_count_threshold=cfg["valid_count_threshold"],
            voxel_size=cfg["voxel_size"],
            block_resolution=cfg["block_resolution"],
            block_count=cfg["block_count"],
            depth_max=cfg["depth_max"],
            trunc_voxel_multiplier=cfg["trunc_voxel_multiplier"],
            device=device,
            show_progress=True,
            desc=f"[{side.name}] Integrating depth maps",
            vbg_opt=vbg,
        )
    return vbg


def pixel_rays(K: np.ndarray, c2w: np.ndarray, width: int, height: int) -> np.ndarray:
    """Rays through pixel centres; directions have unit z in camera space so t_hit is z-depth."""
    u, v = np.meshgrid(np.arange(width) + 0.5, np.arange(height) + 0.5)
    dirs_cam = np.stack(
        [(u - K[0, 2]) / K[0, 0], (v - K[1, 2]) / K[1, 1], np.ones_like(u)],
        axis=-1,
    )
    dirs_world = dirs_cam @ c2w[:3, :3].T
    origins = np.broadcast_to(c2w[:3, 3], dirs_world.shape)
    return np.concatenate([origins, dirs_world], axis=-1).astype(np.float32)


def backproject(depth: np.ndarray, rgb: np.ndarray, K: np.ndarray, c2w: np.ndarray, stride: int):
    depth = depth[::stride, ::stride]
    rgb = rgb[::stride, ::stride]
    v, u = np.nonzero(depth > 0)
    z = depth[v, u]
    uc = u * stride + 0.5 * stride
    vc = v * stride + 0.5 * stride
    pts_cam = np.stack([(uc - K[0, 2]) / K[0, 0] * z, (vc - K[1, 2]) / K[1, 1] * z, z], axis=-1)
    pts_world = pts_cam @ c2w[:3, :3].T + c2w[:3, 3]
    return pts_world, rgb[v, u]


def main():
    args = parse_args()
    cfg = load_config(args.config)
    out_cfg = cfg["output"]
    downscale = args.downscale or out_cfg["downscale"]
    frame_interval = args.frame_interval or out_cfg["frame_interval"]
    device = resolve_device(args.device or cfg["device"])

    output = args.output.resolve()
    work_dir = output / "work"
    link_recording(args.recording.resolve(), work_dir)
    data_io = DataIO(project_dir=work_dir)

    # 1. YUV -> RGB
    if args.force or not all(data_io.color.get_rgb_timestamps(side) for side in Side):
        print("[Info] Converting YUV frames to RGB ...")
        convert_yuv_directory(image_io=data_io.color, config=Yuv2RgbConfig.parse(cfg["yuv_to_rgb"]))

    # 2. Depth confidences
    if cfg["confidence_estimation"]["enabled"]:
        conf_cfg = {k: v for k, v in cfg["confidence_estimation"].items() if k != "enabled"}
        conf_cfg["skip_if_output_dir_exists"] = not args.force
        estimate_depth_confidences(
            depth_data_io=data_io.depth,
            config=DepthConfidenceEstimationConfig(**conf_cfg),
        )
    elif cfg["tsdf"]["use_confidence_filtered_depth"]:
        raise ValueError("tsdf.use_confidence_filtered_depth requires confidence_estimation.enabled")

    # 3. TSDF fusion -> mesh
    mesh_path = output / "tsdf_mesh.ply"
    if args.force or not mesh_path.exists():
        print("[Info] Fusing depth maps into a TSDF ...")
        vbg = fuse_tsdf(data_io, cfg["tsdf"], device)
        mesh = vbg.extract_triangle_mesh(weight_threshold=cfg["tsdf"]["mesh_weight_threshold"]).to_legacy()
        mesh.compute_vertex_normals()
        o3d.io.write_triangle_mesh(str(mesh_path), mesh)
    mesh = o3d.io.read_triangle_mesh(str(mesh_path))
    print(f"[Info] TSDF mesh: {len(mesh.vertices)} vertices, {len(mesh.triangles)} triangles")
    scene = o3d.t.geometry.RaycastingScene()
    scene.add_triangles(o3d.t.geometry.TriangleMesh.from_legacy(mesh))

    # 4-6. Color cameras -> images, aligned depth, point cloud, transforms.json
    images_dir = output / "images"
    depths_dir = output / "depths"
    images_dir.mkdir(parents=True, exist_ok=True)
    depths_dir.mkdir(parents=True, exist_ok=True)

    camera_sets = []
    for side in Side:
        color_dataset = data_io.color.load_color_dataset(side=side, use_cache=not args.force)
        color_dataset = color_dataset[::frame_interval]
        c2ws, Ks = to_colmap_cameras(color_dataset, mirror_cx=False)
        camera_sets.append((side, color_dataset, c2ws, Ks))

    all_centers = np.concatenate([c2ws[:, :3, 3] for _, _, c2ws, _ in camera_sets])
    world_offset = -(COLMAP_TO_ZUP @ all_centers.mean(axis=0))
    world_from_colmap = np.eye(4)
    world_from_colmap[:3, :3] = COLMAP_TO_ZUP
    world_from_colmap[:3, 3] = world_offset

    depth_max = out_cfg["depth_max"]
    pcd_every = out_cfg["pointcloud_frame_interval"]
    pcd_stride = out_cfg["pointcloud_pixel_stride"]
    frames = []
    points, colors = [], []
    valid_ratios = []

    for side, dataset, c2ws, Ks in camera_sets:
        for i in tqdm(range(len(dataset)), desc=f"[{side.name}] Writing frames"):
            timestamp = int(dataset.timestamps[i])
            rgb = data_io.color.load_rgb(side=side, timestamp=timestamp)
            height, width = rgb.shape[0] // downscale, rgb.shape[1] // downscale
            sx, sy = width / rgb.shape[1], height / rgb.shape[0]
            if downscale > 1:
                rgb = cv2.resize(rgb, (width, height), interpolation=cv2.INTER_AREA)
            K = Ks[i].copy()
            K[0] *= sx
            K[1] *= sy

            rays = pixel_rays(K, c2ws[i], width, height)
            depth = scene.cast_rays(o3d.core.Tensor(rays))["t_hit"].numpy()
            depth[~np.isfinite(depth) | (depth > depth_max)] = 0.0
            valid_ratios.append(float((depth > 0).mean()))

            name = f"{side.name.lower()}_{timestamp}"
            cv2.imwrite(str(images_dir / f"{name}.png"), cv2.cvtColor(rgb, cv2.COLOR_RGB2BGR))
            depth_mm = np.clip(np.round(depth * 1000.0), 0, np.iinfo(np.uint16).max).astype(np.uint16)
            cv2.imwrite(str(depths_dir / f"{name}.png"), depth_mm)

            if i % pcd_every == 0:
                pts, cols = backproject(depth, rgb, K, c2ws[i], pcd_stride)
                points.append(pts)
                colors.append(cols)

            c2w_world = world_from_colmap @ c2ws[i] @ OPENCV_TO_OPENGL
            frames.append({
                "file_path": f"images/{name}.png",
                "depth_file_path": f"depths/{name}.png",
                "fl_x": float(K[0, 0]),
                "fl_y": float(K[1, 1]),
                "cx": float(K[0, 2]),
                "cy": float(K[1, 2]),
                "w": width,
                "h": height,
                "transform_matrix": c2w_world.tolist(),
            })

    print(f"[Info] Mean valid aligned-depth ratio: {np.mean(valid_ratios):.3f}")

    pcd = o3d.geometry.PointCloud()
    pts = np.concatenate(points) @ world_from_colmap[:3, :3].T + world_from_colmap[:3, 3]
    pcd.points = o3d.utility.Vector3dVector(pts)
    pcd.colors = o3d.utility.Vector3dVector(np.concatenate(colors).astype(np.float64) / 255.0)
    pcd = pcd.voxel_down_sample(out_cfg["pointcloud_voxel_size"])
    o3d.io.write_point_cloud(str(output / "sparse_pc.ply"), pcd)
    print(f"[Info] Initial point cloud: {len(pcd.points)} points")

    transforms = {
        "camera_model": "OPENCV",
        "orientation_override": "none",
        "ply_file_path": "sparse_pc.ply",
        "frames": frames,
        # Maps the COLMAP-converted Quest tracking world into this dataset's world.
        "world_from_colmap": world_from_colmap.tolist(),
    }
    with open(output / "transforms.json", "w") as f:
        json.dump(transforms, f, indent=2)
    print(f"[Info] Wrote {len(frames)} frames to {output / 'transforms.json'}")


if __name__ == "__main__":
    main()

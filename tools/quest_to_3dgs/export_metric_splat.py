"""
Undo nerfstudio's dataparser transform on an exported Gaussian splat .ply so the splat
lives in the dataset world written by prepare_dataset.py (metres, Z-up, gravity aligned).
"""

import argparse
import json
from pathlib import Path

import numpy as np
from plyfile import PlyData, PlyElement
from scipy.spatial.transform import Rotation as R


def parse_args():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--ply", type=Path, required=True, help="splat.ply from ns-export gaussian-splat")
    parser.add_argument("--dataparser-transforms", type=Path, required=True, help="dataparser_transforms.json of the run")
    parser.add_argument("--output", type=Path, required=True)
    return parser.parse_args()


def main():
    args = parse_args()
    with open(args.dataparser_transforms) as f:
        meta = json.load(f)
    transform = np.array(meta["transform"], dtype=np.float64)  # 3x4: normalized = scale * (R @ p + t)
    scale = float(meta["scale"])
    rot, trans = transform[:, :3], transform[:, 3]

    ply = PlyData.read(str(args.ply))
    v = ply["vertex"].data.copy()

    xyz = np.stack([v["x"], v["y"], v["z"]], axis=-1).astype(np.float64)
    xyz = (xyz / scale - trans) @ rot  # R is orthonormal, so R^-1 = R^T
    v["x"], v["y"], v["z"] = xyz.T

    for name in ("scale_0", "scale_1", "scale_2"):
        v[name] = v[name] - np.log(scale)

    # Gaussian rotations are stored as (w, x, y, z).
    quats = np.stack([v["rot_1"], v["rot_2"], v["rot_3"], v["rot_0"]], axis=-1).astype(np.float64)
    quats /= np.linalg.norm(quats, axis=-1, keepdims=True)
    quats = (R.from_matrix(rot.T) * R.from_quat(quats)).as_quat()
    v["rot_0"], v["rot_1"], v["rot_2"], v["rot_3"] = quats[:, 3], quats[:, 0], quats[:, 1], quats[:, 2]

    if not np.allclose(rot, np.eye(3), atol=1e-6) and "f_rest_0" in v.dtype.names:
        print("[Warning] Dataparser transform contains a rotation; higher-order SH were not rotated.")

    args.output.parent.mkdir(parents=True, exist_ok=True)
    PlyData([PlyElement.describe(v, "vertex")], text=False).write(str(args.output))
    print(f"[Info] Wrote {len(v)} Gaussians to {args.output}")


if __name__ == "__main__":
    main()

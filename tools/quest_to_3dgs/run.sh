#!/usr/bin/env bash
# OpenQuestCapture recording -> DN-Splatter 3D Gaussian Splat.
#
# Usage: tools/quest_to_3dgs/run.sh <recording_dir> [output_dir] [max_iterations]
# Env:   CONDA_ENV (default: dn-splatter), EXTRA_TRAIN_ARGS (appended to ns-train model args)
set -euo pipefail

RECORDING=$(realpath "$1")
OUTPUT=$(realpath -m "${2:-${RECORDING}_3dgs}")
MAX_ITERS=${3:-30000}
CONDA_ENV=${CONDA_ENV:-dn-splatter}
SCRIPT_DIR=$(cd "$(dirname "$0")" && pwd)

ENV_BIN=$(conda run -n "$CONDA_ENV" python -c "import sys, os; print(os.path.dirname(sys.executable))")
export PATH="$ENV_BIN:$PATH"
export PYTHONNOUSERSITE=1

echo "== [1/4] Preparing dataset in $OUTPUT"
python "$SCRIPT_DIR/prepare_dataset.py" --recording "$RECORDING" --output "$OUTPUT"

echo "== [2/4] Training DN-Splatter ($MAX_ITERS iterations)"
ns-train dn-splatter \
    --output-dir "$OUTPUT/outputs" \
    --experiment-name quest \
    --timestamp run \
    --max-num-iterations "$MAX_ITERS" \
    --vis tensorboard \
    --pipeline.model.use-depth-loss True \
    --pipeline.model.depth-lambda 0.2 \
    --pipeline.model.use-depth-smooth-loss True \
    --pipeline.model.use-normal-loss True \
    --pipeline.model.normal-supervision depth \
    ${EXTRA_TRAIN_ARGS:-} \
    normal-nerfstudio \
    --data "$OUTPUT" \
    --load-normals False \
    --load-pcd-normals True \
    --eval-mode fraction \
    --train-split-fraction 0.9

RUN_DIR="$OUTPUT/outputs/quest/dn-splatter/run"

echo "== [3/4] Evaluating held-out views"
ns-eval --load-config "$RUN_DIR/config.yml" --output-path "$RUN_DIR/eval.json"

echo "== [4/4] Exporting splat"
ns-export gaussian-splat --load-config "$RUN_DIR/config.yml" --output-dir "$RUN_DIR/export"
python "$SCRIPT_DIR/export_metric_splat.py" \
    --ply "$RUN_DIR/export/splat.ply" \
    --dataparser-transforms "$RUN_DIR/dataparser_transforms.json" \
    --output "$OUTPUT/splat_metric.ply"

echo "Done. Splat: $OUTPUT/splat_metric.ply   Metrics: $RUN_DIR/eval.json"

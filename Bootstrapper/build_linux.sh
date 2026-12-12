#!/bin/sh
# ===========================================================================
#  JumpMeow 原生引导器 —— Linux 构建
#
#  需要 gcc（或 clang）和 python3。
# ===========================================================================
set -e

DIR="$(cd "$(dirname "$0")" && pwd)"
BUILD_DIR="$DIR/build"
mkdir -p "$BUILD_DIR"

CC="${CC:-gcc}"

echo "[1/2] 编译 bootstrapper ..."
"$CC" -O2 -Wall -Wextra -std=c99 -D_DEFAULT_SOURCE \
    -o "$BUILD_DIR/bootstrapper" "$DIR/bootstrapper.c"

echo "[2/2] 生成安装包 setup-linux ..."
python3 "$DIR/../Tools/mkpkg.py" \
    --exe "$BUILD_DIR/bootstrapper" \
    --out "$BUILD_DIR/setup-linux" \
    --run "JumpMeowSetup.x86_64" \
    --add "$BUILD_DIR/payload"

echo "完成：$BUILD_DIR/setup-linux"

#!/usr/bin/env bash
# ===========================================================================
#  JumpMeow 安装器端到端测试
#
#  用法：bash Tools/e2e_test.sh [package_dir]
#
#  流程：
#    1. 清空安装目录
#    2. 跑安装器（命令行直装模式）
#    3. 校验文件是否落地、安装记录是否写对
#    4. 跑卸载器
#    5. 校验是否清干净
# ===========================================================================
set -u

PKG="${1:-D:/JumpMeowSetupBuild/package-win}"
PAYLOAD="D:/JumpMeowSetupBuild/payload"
INSTALL_DIR="D:/JumpMeowSetupBuild/installed/TestApp"
LOGDIR="D:/JumpMeowSetupBuild/logs"
RUNDIR="D:/JumpMeowSetupBuild/rundir"

rm -rf "$INSTALL_DIR"
rm -f "$PAYLOAD/launched.marker"
mkdir -p "$LOGDIR" "$RUNDIR"

pass=0
fail=0

check() {
    local desc="$1"
    local cond="$2"
    if [ "$cond" = "0" ]; then
        echo "  [PASS] $desc"
        pass=$((pass+1))
    else
        echo "  [FAIL] $desc"
        fail=$((fail+1))
    fi
}

file_exists() { [ -e "$1" ]; }

echo "=============================================="
echo " JumpMeow 安装器端到端测试"
echo " 安装包：$PKG"
echo " 安装目录：$INSTALL_DIR"
echo "=============================================="

echo ""
echo "--- 1. 运行安装器 ---"
cd "$RUNDIR"
# -batchmode -nographics：不弹窗口。窗口最小化/重建交换链时某些显卡驱动会崩，
# 无人值守模式下干脆不建窗口。
"$PKG/JumpMeowSetup.exe" \
    -batchmode -nographics \
    --auto-install \
    --install-to "$INSTALL_DIR" \
    --exit-when-done \
    > "$LOGDIR/install.out" 2>&1
rc=$?
echo "  安装器退出码：$rc"

echo ""
echo "--- 2. 校验安装结果 ---"
check "主程序 MyApp.exe 已落地"      "$(file_exists "$INSTALL_DIR/MyApp.exe"; echo $?)"
check "子目录 data/config.json 已落地" "$(file_exists "$INSTALL_DIR/data/config.json"; echo $?)"
check "子目录 docs/readme.txt 已落地"  "$(file_exists "$INSTALL_DIR/docs/readme.txt"; echo $?)"
check "安装记录 installed.json 已写入" "$(file_exists "$INSTALL_DIR/installed.json"; echo $?)"
check "卸载清单 uninstall.txt 已写入"  "$(file_exists "$INSTALL_DIR/uninstall.txt"; echo $?)"
check "卸载器已就位"                   "$(ls "$INSTALL_DIR" 2>/dev/null | grep -qi 'uninstall'; echo $?)"
check "安装后自动启动了程序（marker 在安装目录里）" \
      "$(file_exists "$INSTALL_DIR/launched.marker"; echo $?)"

if [ -f "$INSTALL_DIR/installed.json" ]; then
    echo "  --- installed.json ---"
    sed 's/^/    /' "$INSTALL_DIR/installed.json"
fi
if [ -f "$INSTALL_DIR/uninstall.txt" ]; then
    echo "  --- uninstall.txt ---"
    sed 's/^/    /' "$INSTALL_DIR/uninstall.txt"
fi

echo ""
echo "--- 3. 运行卸载器 ---"
cd "$RUNDIR"
"$PKG/JumpMeowSetup.exe" \
    -batchmode -nographics \
    --uninstall \
    --install-to "$INSTALL_DIR" \
    --exit-when-done \
    > "$LOGDIR/uninstall.out" 2>&1
rc=$?
echo "  卸载器退出码：$rc"

echo ""
echo "--- 4. 校验卸载结果 ---"
sleep 1
remaining=$(find "$INSTALL_DIR" -type f 2>/dev/null | grep -v -i 'uninstall' | wc -l)
check "安装目录里没有残留文件（剩余 $remaining 个）" "$([ "$remaining" -eq 0 ]; echo $?)"

echo ""
echo "=============================================="
echo " 通过：$pass    失败：$fail"
echo "=============================================="
[ "$fail" -eq 0 ]

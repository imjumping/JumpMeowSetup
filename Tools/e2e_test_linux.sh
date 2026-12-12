#!/usr/bin/env bash
# ===========================================================================
#  JumpMeow 安装器端到端测试 —— Linux 版（在 WSL / Linux 上跑）
#
#  用法：bash Tools/e2e_test_linux.sh <package_dir>
# ===========================================================================
set -u

PKG="${1:-/mnt/d/JumpMeowSetupBuild/package-linux}"
INSTALL_DIR="${HOME}/JumpMeowTestApp"
LOGDIR="${HOME}/JumpMeowTestLogs"

rm -rf "$INSTALL_DIR"
rm -f "$PKG/Payload/launched.marker"
mkdir -p "$LOGDIR"

pass=0
fail=0

check() {
    local desc="$1"
    if [ "$2" = "0" ]; then
        echo "  [PASS] $desc"
        pass=$((pass+1))
    else
        echo "  [FAIL] $desc"
        fail=$((fail+1))
    fi
}

file_exists() { [ -e "$1" ]; }

echo "=============================================="
echo " JumpMeow 安装器端到端测试（Linux）"
echo " 安装包：$PKG"
echo " 安装目录：$INSTALL_DIR"
echo "=============================================="

echo ""
echo "--- 1. 运行安装器 ---"
chmod +x "$PKG/JumpMeowSetup.x86_64" 2>/dev/null
"$PKG/JumpMeowSetup.x86_64" \
    --auto-install \
    --install-to "$INSTALL_DIR" \
    --exit-when-done \
    > "$LOGDIR/install.out" 2>&1
rc=$?
echo "  安装器退出码：$rc"

echo ""
echo "--- 2. 校验安装结果 ---"
check "主程序 MyApp.sh 已落地"        "$(file_exists "$INSTALL_DIR/MyApp.sh"; echo $?)"
check "子文件 data.json 已落地"       "$(file_exists "$INSTALL_DIR/data.json"; echo $?)"
check "子目录 docs/readme.txt 已落地"  "$(file_exists "$INSTALL_DIR/docs/readme.txt"; echo $?)"
check "安装记录 installed.json 已写入" "$(file_exists "$INSTALL_DIR/installed.json"; echo $?)"
check "卸载清单 uninstall.txt 已写入"  "$(file_exists "$INSTALL_DIR/uninstall.txt"; echo $?)"
check "主程序有执行权限"               "$([ -x "$INSTALL_DIR/MyApp.sh" ]; echo $?)"
check "安装后自动启动了程序（marker 在安装目录里）" \
      "$(file_exists "$INSTALL_DIR/launched.marker"; echo $?)"

if [ -f "$INSTALL_DIR/uninstall.txt" ]; then
    echo "  --- uninstall.txt ---"
    sed 's/^/    /' "$INSTALL_DIR/uninstall.txt"
fi

echo ""
echo "--- 3. 运行卸载器 ---"
"$PKG/JumpMeowSetup.x86_64" \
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

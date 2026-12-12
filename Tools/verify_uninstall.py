"""Sanity check for the full Windows fallback Uninstall.cmd.

Reconstructs the batch from the C# source (resolving the string concatenations
for MANIFEST/name), runs it in a temp dir, and checks:
  - shortcut/file verbs delete their targets (verb parsed by first token)
  - the script reaches "卸载完成" (proving it no longer deletes itself mid-run)
"""
import re
import os
import subprocess
import tempfile

src = open('Assets/CSharp/Core/UninstallManager.cs', encoding='utf-8').read()
start = src.index('if (PlatformServices.IsWindows)')
end = src.index('string shPath', start)
win_block = src[start:end]

lit = re.compile(r'"((?:[^"\\]|\\.)*)"')
lines = []
for raw in win_block.splitlines():
    if 'sb.AppendLine(' not in raw:
        continue
    parts = lit.findall(raw)
    if not parts:
        continue
    line = ''.join(parts).replace('\\"', '"').replace('\\\\', '\\')
    # 还原 C# 拼接的动态片段
    line = line.replace('%~dp0"', '%~dp0uninstall.txt"')  # MANIFEST
    lines.append(line)
bat = '\n'.join(lines) + '\n'

work = tempfile.mkdtemp(prefix='jm_uninst_')
outside = tempfile.mkdtemp(prefix='jm_outside_')
shortcut = os.path.join(outside, 'myshortcut.lnk')
a_file = os.path.join(outside, 'payload.txt')
open(shortcut, 'wb').write(b'FAKE')
open(a_file, 'wb').write(b'FAKE')
open(os.path.join(work, 'uninstall.txt'), 'w', encoding='utf-8').write(
    '# JumpMeow uninstall manifest v1\n'
    'shortcut ' + shortcut + '\n'
    'file ' + a_file + '\n')
script = os.path.join(work, 'Uninstall.cmd')
open(script, 'w', encoding='utf-8').write(bat)

r = subprocess.run(['cmd', '/c', script], cwd=work,
                   capture_output=True, text=True, timeout=30)
print('rc=' + str(r.returncode))
print('reached completion: ' + str('卸载完成' in r.stdout))
print('shortcut deleted: ' + str(not os.path.exists(shortcut)))
print('file deleted: ' + str(not os.path.exists(a_file)))
print('stdout: ' + r.stdout.strip().replace('\n', ' | '))

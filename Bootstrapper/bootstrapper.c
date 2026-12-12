/*
 * bootstrapper.c —— JumpMeow 原生引导器 / 卸载器
 *
 * Windows (MSVC / MinGW) 与 Linux (gcc) 双平台，单文件实现。
 *
 * 用途一（引导）：
 *   把安装包内容（Unity 安装器 + Payload + 配置）附加在自身末尾，
 *   运行时解到临时目录，拉起 Unity 安装器，等它退出，再清理临时目录。
 *
 * 用途二（卸载）：
 *   setup.exe uninstall —— 读取同目录下的 uninstall.txt，删掉里面列出的
 *   文件与快捷方式，并把它加进过的 PATH 撤掉，最后把自己删掉。
 *
 * 附加包格式（小端）：
 *   [原 exe 内容]
 *   [记录1][数据1][记录2][数据2]...
 *   记录 = uint16 名字长度 | 名字字节 | uint64 文件大小 | uint64 权限位
 *   末尾 32 字节固定头：
 *     0  : magic  "JMPMEW01"         (8 字节)
 *     8  : uint64 数据区起点
 *     16 : uint64 记录区起点
 *     24 : uint32 文件数
 *     28 : uint32 保留
 *
 * "__run__" 条目的内容是要启动的可执行文件名。
 */

#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <errno.h>
#include <sys/stat.h>
#include <sys/types.h>

#if defined(_WIN32)
#  include <windows.h>
#  include <direct.h>
#  include <io.h>
#  include <shellapi.h>
#else
#  include <unistd.h>
#  include <sys/wait.h>
#  include <dirent.h>
#  include <fcntl.h>
#endif

#define JM_MAGIC      "JMPMEW01"
#define JM_FOOTER_LEN 32
#define JM_MAX_PATH   4096
#define JM_CHUNK      (64 * 1024)

#if defined(_WIN32)
#  define JM_ISWIN 1
#else
#  define JM_ISWIN 0
#endif

/* ------------------------------------------------------------------ */
/* 平台基础工具                                                        */
/* ------------------------------------------------------------------ */

static void jm_sleep_ms(int ms)
{
#if JM_ISWIN
    Sleep((DWORD)ms);
#else
    usleep((useconds_t)ms * 1000);
#endif
}

static int jm_mkdir(const char *path)
{
#if JM_ISWIN
    if (_mkdir(path) == 0)
        return 1;
#else
    if (mkdir(path, 0755) == 0)
        return 1;
#endif
    return errno == EEXIST;
}

static int jm_file_exists(const char *path)
{
#if JM_ISWIN
    struct _stat st;
    return _stat(path, &st) == 0;
#else
    struct stat st;
    return stat(path, &st) == 0;
#endif
}

static int jm_is_dir(const char *path)
{
#if JM_ISWIN
    return jm_file_exists(path) &&
           (GetFileAttributesA(path) & FILE_ATTRIBUTE_DIRECTORY) != 0;
#else
    struct stat st;
    if (stat(path, &st) != 0)
        return 0;
    return S_ISDIR(st.st_mode);
#endif
}

static long long jm_file_size(const char *path)
{
#if JM_ISWIN
    struct _stat64 st;
    if (_stat64(path, &st) != 0)
        return -1;
    return (long long)st.st_size;
#else
    struct stat st;
    if (stat(path, &st) != 0)
        return -1;
    return (long long)st.st_size;
#endif
}

static const char *jm_exe_path(char *buf, size_t buflen)
{
#if JM_ISWIN
    DWORD n = GetModuleFileNameA(NULL, buf, (DWORD)buflen);
    if (n == 0 || n >= buflen)
        return NULL;
#else
    ssize_t n = readlink("/proc/self/exe", buf, buflen - 1);
    if (n <= 0)
        return NULL;
    buf[n] = '\0';
#endif
    return buf;
}

static void jm_dirname(const char *path, char *out, size_t outlen)
{
    const char *slash = NULL;
    size_t i;
    for (i = 0; path[i]; i++) {
        if (path[i] == '/' || path[i] == '\\')
            slash = path + i;
    }
    if (!slash) {
        snprintf(out, outlen, ".");
        return;
    }
    size_t len = (size_t)(slash - path);
    if (len == 0)
        len = 1; /* 根目录 */
    if (len >= outlen)
        len = outlen - 1;
    memcpy(out, path, len);
    out[len] = '\0';
}

static void jm_join(char *out, size_t outlen, const char *a, const char *b)
{
#if JM_ISWIN
    snprintf(out, outlen, "%s\\%s", a, b);
#else
    snprintf(out, outlen, "%s/%s", a, b);
#endif
}

/* 递归删除目录内容，再删目录本身 */
static void jm_remove_tree(const char *path)
{
#if JM_ISWIN
    WIN32_FIND_DATAA fd;
    HANDLE h;
    char pattern[JM_MAX_PATH];
    char child[JM_MAX_PATH];

    snprintf(pattern, sizeof(pattern), "%s\\*", path);
    h = FindFirstFileA(pattern, &fd);
    if (h != INVALID_HANDLE_VALUE) {
        do {
            if (strcmp(fd.cFileName, ".") == 0 || strcmp(fd.cFileName, "..") == 0)
                continue;
            snprintf(child, sizeof(child), "%s\\%s", path, fd.cFileName);
            if (fd.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY)
                jm_remove_tree(child);
            else
                DeleteFileA(child);
        } while (FindNextFileA(h, &fd));
        FindClose(h);
    }
    RemoveDirectoryA(path);
#else
    DIR *d = opendir(path);
    if (d) {
        struct dirent *e;
        char child[JM_MAX_PATH];
        while ((e = readdir(d)) != NULL) {
            if (strcmp(e->d_name, ".") == 0 || strcmp(e->d_name, "..") == 0)
                continue;
            snprintf(child, sizeof(child), "%s/%s", path, e->d_name);
            if (jm_is_dir(child))
                jm_remove_tree(child);
            else
                remove(child);
        }
        closedir(d);
    }
    rmdir(path);
#endif
}

/* 逐级创建父目录 */
static void jm_make_parents(const char *path)
{
    char tmp[JM_MAX_PATH];
    char *p;

    snprintf(tmp, sizeof(tmp), "%s", path);
    p = tmp;
    for (;;) {
        char *sep = p;
        while (*sep && *sep != '/' && *sep != '\\')
            sep++;
        if (!*sep)
            break;
        /* 太短的前缀是盘符或根目录，跳过 */
        if (sep - tmp >= 3) {
            char saved = *sep;
            *sep = '\0';
            jm_mkdir(tmp);
            *sep = saved;
        }
        p = sep + 1;
    }
}

/* ------------------------------------------------------------------ */
/* 小端读写                                                            */
/* ------------------------------------------------------------------ */

static unsigned int jm_rd32(const unsigned char *p)
{
    return (unsigned int)p[0] | ((unsigned int)p[1] << 8) |
           ((unsigned int)p[2] << 16) | ((unsigned int)p[3] << 24);
}

static unsigned long long jm_rd64(const unsigned char *p)
{
    return (unsigned long long)jm_rd32(p) |
           ((unsigned long long)jm_rd32(p + 4) << 32);
}

/* ------------------------------------------------------------------ */
/* 附加包读取                                                          */
/* ------------------------------------------------------------------ */

typedef struct {
    unsigned long long data_offset;
    unsigned long long meta_offset;
    unsigned int     file_count;
} jm_pkg;

static int jm_pkg_read(const char *self, jm_pkg *pkg)
{
    long long size = jm_file_size(self);
    FILE *f;
    unsigned char footer[JM_FOOTER_LEN];
    size_t got;

    if (size < JM_FOOTER_LEN)
        return 0;

    f = fopen(self, "rb");
    if (!f)
        return 0;

    if (fseek(f, -(long)JM_FOOTER_LEN, SEEK_END) != 0) {
        fclose(f);
        return 0;
    }
    got = fread(footer, 1, JM_FOOTER_LEN, f);
    fclose(f);

    if (got != JM_FOOTER_LEN)
        return 0;
    if (memcmp(footer, JM_MAGIC, 8) != 0)
        return 0;

    pkg->data_offset = jm_rd64(footer + 8);
    pkg->meta_offset = jm_rd64(footer + 16);
    pkg->file_count  = jm_rd32(footer + 24);
    return 1;
}

/* 解包到 dest_dir。launcher_out 写入 "__run__" 里的可执行文件名。 */
static int jm_pkg_extract(const char *self, const char *dest_dir,
                          char *launcher_out, size_t launcher_len)
{
    jm_pkg pkg;
    FILE *f;
    char rel[JM_MAX_PATH];
    char dest[JM_MAX_PATH];
    unsigned int i;

    if (!jm_pkg_read(self, &pkg))
        return 0;

    f = fopen(self, "rb");
    if (!f)
        return 0;

    if (fseek(f, (long)pkg.meta_offset, SEEK_SET) != 0) {
        fclose(f);
        return 0;
    }

    for (i = 0; i < pkg.file_count; i++) {
        unsigned char hdr[2];
        unsigned int namelen;
        unsigned char meta[16];
        unsigned long long fsize, fmode;
        FILE *out;

        if (fread(hdr, 1, 2, f) != 2)
            break;

        namelen = (unsigned int)hdr[0] | ((unsigned int)hdr[1] << 8);
        if (namelen == 0 || namelen >= sizeof(rel))
            break;

        if (fread(rel, 1, namelen, f) != namelen)
            break;
        rel[namelen] = '\0';

        if (fread(meta, 1, 16, f) != 16)
            break;
        fsize = jm_rd64(meta);
        fmode = jm_rd64(meta + 8);

        jm_join(dest, sizeof(dest), dest_dir, rel);
        jm_make_parents(dest);

        /* __run__ 只记录名字，不落盘 */
        if (strcmp(rel, "__run__") == 0 && launcher_out && launcher_len) {
            size_t n = (size_t)fsize;
            if (n >= launcher_len)
                n = launcher_len - 1;
            if (n > 0 && fread(launcher_out, 1, n, f) < n)
                n = 0;
            launcher_out[n] = '\0';
            if (fsize > n)
                fseek(f, (long)(fsize - n), SEEK_CUR);
            continue;
        }

        out = fopen(dest, "wb");
        if (!out) {
            fclose(f);
            return 0;
        }

        {
            char *buf = (char *)malloc(JM_CHUNK);
            unsigned long long left = fsize;
            if (!buf) {
                fclose(out);
                fclose(f);
                return 0;
            }
            while (left > 0) {
                size_t want = (left > JM_CHUNK) ? JM_CHUNK : (size_t)left;
                size_t got = fread(buf, 1, want, f);
                if (got == 0)
                    break;
                fwrite(buf, 1, got, out);
                left -= got;
            }
            free(buf);
        }
        fclose(out);

#if !JM_ISWIN
        if (fmode != 0)
            chmod(dest, (mode_t)(fmode & 0777));
#else
        (void)fmode;
#endif
    }

    fclose(f);
    return 1;
}

/* ------------------------------------------------------------------ */
/* 临时目录                                                            */
/* ------------------------------------------------------------------ */

static void jm_temp_root(char *out, size_t outlen)
{
#if JM_ISWIN
    char tmp[MAX_PATH];
    DWORD n = GetTempPathA(MAX_PATH, tmp);
    if (n == 0)
        snprintf(tmp, sizeof(tmp), "C:\\Windows\\Temp");
    else {
        size_t l = strlen(tmp);
        while (l > 0 && (tmp[l - 1] == '\\' || tmp[l - 1] == '/'))
            tmp[--l] = '\0';
    }
    snprintf(out, outlen, "%s", tmp);
#else
    const char *t = getenv("TMPDIR");
    if (!t || !*t)
        t = "/tmp";
    snprintf(out, outlen, "%s", t);
#endif
}

static void jm_unique_dir(char *out, size_t outlen, const char *prefix)
{
    char root[JM_MAX_PATH];
    int attempt;

    jm_temp_root(root, sizeof(root));

#if JM_ISWIN
    unsigned int pid = (unsigned int)GetCurrentProcessId();
#else
    unsigned int pid = (unsigned int)getpid();
#endif

    for (attempt = 0; attempt < 64; attempt++) {
        char name[64];
        snprintf(name, sizeof(name), "%s_%u_%d", prefix, pid, attempt);
        jm_join(out, outlen, root, name);
        if (!jm_file_exists(out)) {
            jm_mkdir(out);
            if (jm_file_exists(out))
                return;
        }
    }
    snprintf(out, outlen, "%s", root);
}

/* ------------------------------------------------------------------ */
/* 提权                                                                */
/* ------------------------------------------------------------------ */

/* 当前进程是不是管理员 / root */
static int jm_is_elevated(void)
{
#if JM_ISWIN
    HANDLE token = NULL;
    TOKEN_ELEVATION elev;
    DWORD len = 0;
    int elevated = 0;

    /* 直接看令牌的提升标志，比 IsUserAnAdmin 可靠 */
    if (!OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &token))
        return 0;
    if (GetTokenInformation(token, TokenElevation, &elev, sizeof(elev), &len))
        elevated = elev.TokenIsElevated ? 1 : 0;
    CloseHandle(token);
    return elevated;
#else
    return geteuid() == 0 ? 1 : 0;
#endif
}

#if JM_ISWIN
/* 把除 argv[0] 之外的参数拼成一行（Windows 用） */
static void jm_join_args(char *out, size_t outlen, int argc, char **argv)
{
    size_t used = 0;
    int i;
    out[0] = '\0';
    for (i = 1; i < argc; i++) {
        size_t need = strlen(argv[i]) + 3;
        if (used + need >= outlen)
            break;
        if (used > 0)
            out[used++] = ' ';
        used += (size_t)snprintf(out + used, outlen - used, "\"%s\"", argv[i]);
    }
}

/*
 * Windows：用 ShellExecuteEx 的 "runas" 触发 UAC 提权，
 * 提权后的进程干完活退出，这边等着它结束。
 * 返回 1 表示已经（成功）用提权进程跑完了。
 */
static int jm_elevate_windows(const char *self, int argc, char **argv)
{
    SHELLEXECUTEINFOA sei;
    char params[JM_MAX_PATH];

    jm_join_args(params, sizeof(params), argc, argv);

    memset(&sei, 0, sizeof(sei));
    sei.cbSize = sizeof(sei);
    sei.fMask = SEE_MASK_NOCLOSEPROCESS;
    sei.lpVerb = "runas";
    sei.lpFile = self;
    sei.lpParameters = params;
    sei.lpDirectory = NULL;
    sei.nShow = SW_HIDE;

    if (!ShellExecuteExA(&sei))
        return 0;   /* 用户拒绝 UAC，或者提权失败 */

    if (sei.hProcess) {
        WaitForSingleObject(sei.hProcess, INFINITE);
        CloseHandle(sei.hProcess);
    }
    return 1;
}

#endif /* JM_ISWIN */

/*
 * Linux：依次尝试 pkexec（polkit）和 sudo。
 * 返回 1 表示已经（成功）用提权进程跑完了。
 */
static int jm_elevate_linux(const char *self, int argc, char **argv)
{
#if !JM_ISWIN
    const char *helpers[2];
    int helper_count = 2;
    int h;
    char **args;

    helpers[0] = "pkexec";
    helpers[1] = "sudo";

    args = (char **)calloc((size_t)argc + 2, sizeof(char *));
    if (!args)
        return 0;

    for (h = 0; h < helper_count; h++) {
        pid_t pid;
        int i;
        int n = 0;

        args[n++] = (char *)helpers[h];
        args[n++] = (char *)self;
        for (i = 1; i < argc; i++)
            args[n++] = argv[i];
        args[n] = NULL;

        printf("[JumpMeow] 正在请求管理员权限（%s）...\n", helpers[h]);
        fflush(stdout);

        pid = fork();
        if (pid == 0) {
            execvp(helpers[h], args);
            _exit(127);
        }
        if (pid > 0) {
            int status = 0;
            waitpid(pid, &status, 0);
            if (WIFEXITED(status) && WEXITSTATUS(status) == 0)
                return 1;
        }
    }

    free(args);
    return 0;
#else
    (void)self; (void)argc; (void)argv;
    return 0;
#endif
}

/* 提权后重新跑自己；成功返回 1 */
static int jm_elevate(const char *self, int argc, char **argv)
{
#if JM_ISWIN
    return jm_elevate_windows(self, argc, argv);
#else
    return jm_elevate_linux(self, argc, argv);
#endif
}

/* 把命令行的参数转发给安装器（去掉引导器自己的参数） */
static int jm_forward_args(int argc, char **argv, char **out, int max)
{
    int n = 0;
    int i;
    for (i = 1; i < argc && n < max - 1; i++) {
        if (strcmp(argv[i], "uninstall") == 0)
            continue;
        if (strcmp(argv[i], "--no-elevate") == 0)
            continue;
        out[n++] = argv[i];
    }
    out[n] = NULL;
    return n;
}

/* ------------------------------------------------------------------ */
/* 引导流程                                                            */
/* ------------------------------------------------------------------ */

static int jm_run_bootstrap(const char *self, int argc, char **argv)
{
    char workdir[JM_MAX_PATH];
    char launcher[JM_MAX_PATH];
    char exefull[JM_MAX_PATH];

    jm_unique_dir(workdir, sizeof(workdir), "jumpmeow");
    launcher[0] = '\0';

    printf("[JumpMeow] 正在解压安装包...\n");
    fflush(stdout);

    if (!jm_pkg_extract(self, workdir, launcher, sizeof(launcher))) {
        fprintf(stderr, "[JumpMeow] 解压失败：这个文件不是 JumpMeow 安装包。\n");
        jm_remove_tree(workdir);
        return 2;
    }

    if (!launcher[0]) {
        fprintf(stderr, "[JumpMeow] 安装包里缺少 __run__ 条目。\n");
        jm_remove_tree(workdir);
        return 2;
    }

    jm_join(exefull, sizeof(exefull), workdir, launcher);
    if (!jm_file_exists(exefull)) {
        fprintf(stderr, "[JumpMeow] 找不到安装器：%s\n", exefull);
        jm_remove_tree(workdir);
        return 2;
    }

    printf("[JumpMeow] 正在启动安装器...\n");
    fflush(stdout);

#if JM_ISWIN
    {
        STARTUPINFOA si;
        PROCESS_INFORMATION pi;
        char cmd[JM_MAX_PATH * 4];
        char **fwd;
        int n, j;
        size_t used;

        memset(&si, 0, sizeof(si));
        memset(&pi, 0, sizeof(pi));
        si.cb = sizeof(si);

        /* 转发命令行参数，让 --auto-install 之类的开关能传下去 */
        fwd = (char **)calloc((size_t)argc + 1, sizeof(char *));
        n = fwd ? jm_forward_args(argc, argv, fwd, argc + 1) : 0;

        used = (size_t)snprintf(cmd, sizeof(cmd), "\"%s\"", exefull);
        for (j = 0; j < n && used + 4 < sizeof(cmd); j++) {
            used += (size_t)snprintf(cmd + used, sizeof(cmd) - used, " \"%s\"", fwd[j]);
        }

        if (!CreateProcessA(NULL, cmd, NULL, NULL, FALSE, 0, NULL, workdir, &si, &pi)) {
            fprintf(stderr, "[JumpMeow] 启动安装器失败。\n");
            if (fwd) free(fwd);
            jm_remove_tree(workdir);
            return 3;
        }
        WaitForSingleObject(pi.hProcess, INFINITE);
        CloseHandle(pi.hThread);
        CloseHandle(pi.hProcess);
        if (fwd) free(fwd);
    }
#else
    {
        pid_t pid;
        char **fwd;
        int n;

        fwd = (char **)calloc((size_t)argc + 1, sizeof(char *));
        n = fwd ? jm_forward_args(argc, argv, fwd, argc + 1) : 0;

        pid = fork();
        if (pid == 0) {
            if (chdir(workdir) != 0)
                _exit(127);

            /*
             * Unity 的 Linux 播放器要从自己所在目录找 UnityPlayer.so。
             * 解压到临时目录后必须把 LD_LIBRARY_PATH 指过去，
             * 否则会报 "error while loading shared libraries: UnityPlayer.so"。
             */
            {
                const char *old = getenv("LD_LIBRARY_PATH");
                char buf[4096];
                if (old && *old)
                    snprintf(buf, sizeof(buf), "%s:%s", workdir, old);
                else
                    snprintf(buf, sizeof(buf), "%s", workdir);
                setenv("LD_LIBRARY_PATH", buf, 1);
            }

            /*
             * 必须用 execv：execl 是可变参数，传数组指针进去会把指针本身
             * 当成第一个参数，Mono 拿到乱码会报
             * "Cannot determine the text encoding for argument 1"。
             */
            {
                char **argv2 = (char **)calloc((size_t)(n + 2), sizeof(char *));
                int j;
                if (!argv2)
                    _exit(127);
                argv2[0] = (char *)exefull;
                for (j = 0; j < n; j++)
                    argv2[j + 1] = fwd[j];
                argv2[n + 1] = NULL;
                execv(exefull, argv2);
            }

            _exit(127);
        }
        if (pid < 0) {
            fprintf(stderr, "[JumpMeow] 启动安装器失败。\n");
            if (fwd) free(fwd);
            jm_remove_tree(workdir);
            return 3;
        }
        int status = 0;
        waitpid(pid, &status, 0);
        if (fwd) free(fwd);
    }
#endif

    printf("[JumpMeow] 安装器已退出，清理临时目录...\n");
    fflush(stdout);
    jm_remove_tree(workdir);
    return 0;
}

/* ------------------------------------------------------------------ */
/* PATH 处理（卸载时把它加进去的目录撤掉）                             */
/* ------------------------------------------------------------------ */

#if JM_ISWIN
static int jm_win_remove_from_user_path(const char *dir)
{
    HKEY key;
    DWORD type = 0, size = 0;
    char *value = NULL;
    char *out = NULL;
    size_t outlen = 1;
    int result = 0;

    if (RegOpenKeyExA(HKEY_CURRENT_USER, "Environment", 0, KEY_QUERY_VALUE | KEY_SET_VALUE,
                      &key) != ERROR_SUCCESS)
        return 0;

    if (RegQueryValueExA(key, "Path", NULL, &type, NULL, &size) != ERROR_SUCCESS || size == 0)
        goto done;
    if (type != REG_SZ && type != REG_EXPAND_SZ)
        goto done;

    value = (char *)malloc(size);
    if (!value)
        goto done;
    if (RegQueryValueExA(key, "Path", NULL, &type, (LPBYTE)value, &size) != ERROR_SUCCESS)
        goto done;

    /* 重新拼一遍，跳过要删的那段 */
    {
        char *p = value;
        size_t dirlen = strlen(dir);
        int first = 1;
        outlen = 1;
        out = (char *)malloc(size + 64);
        if (!out)
            goto done;
        out[0] = '\0';

        while (*p) {
            char *end = strchr(p, ';');
            size_t seglen = end ? (size_t)(end - p) : strlen(p);
            if (seglen > 0 && seglen == dirlen && strncmp(p, dir, dirlen) == 0) {
                /* 跳过 */
            } else if (seglen > 0) {
                if (!first)
                    strcat(out, ";");
                strncat(out, p, seglen);
                first = 0;
            }
            if (!end)
                break;
            p = end + 1;
        }
    }

    {
        DWORD bytes = (DWORD)(strlen(out) + 1);
        if (RegSetValueExA(key, "Path", 0, type, (LPBYTE)out, bytes) == ERROR_SUCCESS)
            result = 1;
    }

done:
    if (out)
        free(out);
    if (value)
        free(value);
    RegCloseKey(key);
    return result;
}
#else
static int jm_linux_remove_from_path_files(const char *dir)
{
    const char *home = getenv("HOME");
    char file[JM_MAX_PATH];
    FILE *f;
    char line[1024];
    char *kept[512];
    int nkept = 0;
    int i;
    int changed = 0;

    if (!home || !*home)
        return 0;

    for (i = 0; i < 2; i++) {
        const char *names[2];
        names[0] = ".profile";
        names[1] = ".bashrc";
        snprintf(file, sizeof(file), "%s/%s", home, names[i]);

        f = fopen(file, "r");
        if (!f)
            continue;

        while (fgets(line, sizeof(line), f)) {
            if (strstr(line, "export PATH=") && strstr(line, dir)) {
                changed = 1;
                continue;
            }
            if (nkept < (int)(sizeof(kept) / sizeof(kept[0])))
                kept[nkept++] = strdup(line);
        }
        fclose(f);

        if (!changed)
            continue;

        f = fopen(file, "w");
        if (!f)
            continue;
        for (i = 0; i < nkept; i++) {
            fputs(kept[i], f);
            free(kept[i]);
        }
        fclose(f);
        nkept = 0;
    }
    return changed;
}
#endif

static void jm_remove_from_path(const char *dir)
{
    if (!dir || !*dir)
        return;
#if JM_ISWIN
    jm_win_remove_from_user_path(dir);
#else
    jm_linux_remove_from_path_files(dir);
#endif
}

/* ------------------------------------------------------------------ */
/* 注册表键删除（卸载"应用和功能"里的条目）                            */
/* ------------------------------------------------------------------ */

#if JM_ISWIN
/* 递归删掉一个键下的所有子键 */
static int jm_reg_delete_tree(HKEY root, LPCWSTR subkey)
{
    HKEY key;
    wchar_t name[256];
    DWORD size;

    if (RegOpenKeyExW(root, subkey, 0, KEY_ALL_ACCESS | KEY_ENUMERATE_SUB_KEYS, &key) != ERROR_SUCCESS)
        return 0;

    for (;;) {
        size = 256;
        if (RegEnumKeyExW(key, 0, name, &size, NULL, NULL, NULL, NULL) != ERROR_SUCCESS)
            break;
        jm_reg_delete_tree(key, name);
    }

    RegCloseKey(key);
    return RegDeleteKeyW(root, subkey) == ERROR_SUCCESS;
}

static int jm_delete_regkey(const char *subkey)
{
    wchar_t wide[512];
    int n = MultiByteToWideChar(CP_ACP, 0, subkey, -1, wide, 512);
    if (n <= 0)
        return 0;
    return jm_reg_delete_tree(HKEY_CURRENT_USER, wide);
}
#else
static int jm_delete_regkey(const char *subkey)
{
    (void)subkey;
    return 0;
}
#endif

/* ------------------------------------------------------------------ */
/* 卸载流程                                                            */
/* ------------------------------------------------------------------ */

/* 自己删不掉自己，交给一个稍后执行的辅助进程 */
static void jm_self_delete(const char *self, const char *dir)
{
#if JM_ISWIN
    char cmd[JM_MAX_PATH * 2];
    STARTUPINFOA si;
    PROCESS_INFORMATION pi;

    memset(&si, 0, sizeof(si));
    memset(&pi, 0, sizeof(pi));
    si.cb = sizeof(si);

    snprintf(cmd, sizeof(cmd),
             "cmd /c \"ping -n 3 127.0.0.1 >nul & del /f /q \\\"%s\\\" & rmdir \\\"%s\\\"\"",
             self, dir);
    if (CreateProcessA(NULL, cmd, NULL, NULL, FALSE, 0, NULL, NULL, &si, &pi)) {
        CloseHandle(pi.hThread);
        CloseHandle(pi.hProcess);
    }
#else
    pid_t pid = fork();
    if (pid == 0) {
        usleep(800000);
        remove(self);
        if (dir && *dir)
            rmdir(dir);
        _exit(0);
    }
    if (pid > 0)
        waitpid(pid, NULL, WNOHANG);
#endif
}

static int jm_run_uninstall(const char *self)
{
    char dir[JM_MAX_PATH];
    char manifest[JM_MAX_PATH];
    FILE *f;
    char line[JM_MAX_PATH];
    int removed = 0;
    char selfname[JM_MAX_PATH];

    jm_dirname(self, dir, sizeof(dir));
    jm_join(manifest, sizeof(manifest), dir, "uninstall.txt");

    f = fopen(manifest, "r");
    if (!f) {
        fprintf(stderr, "[JumpMeow] 找不到卸载清单：%s\n", manifest);
        return 2;
    }

    /* 记住自己的文件名，删的时候跳过 */
    {
        const char *slash = strrchr(self, '/');
        const char *bslash = strrchr(self, '\\');
        const char *base = self;
        if (slash) base = slash + 1;
        if (bslash && bslash + 1 > base) base = bslash + 1;
        snprintf(selfname, sizeof(selfname), "%s", base);
    }

    while (fgets(line, sizeof(line), f)) {
        size_t l = strlen(line);
        char verb[16];
        const char *arg;

        while (l > 0 && (line[l - 1] == '\n' || line[l - 1] == '\r'))
            line[--l] = '\0';
        if (l == 0 || line[0] == '#')
            continue;

        arg = strchr(line, ' ');
        if (!arg)
            continue;
        arg++;

        {
            size_t vlen = (size_t)(arg - line);
            if (vlen >= sizeof(verb))
                vlen = sizeof(verb) - 1;
            memcpy(verb, line, vlen);
            verb[vlen] = '\0';
        }

        if (strcmp(verb, "file") == 0 || strcmp(verb, "shortcut") == 0) {
            const char *base = strrchr(arg, '/');
            const char *bbase = strrchr(arg, '\\');
            const char *bn = arg;
            if (base) bn = base + 1;
            if (bbase && bbase + 1 > bn) bn = bbase + 1;

            if (strcmp(bn, selfname) == 0)
                continue;   /* 别删自己 */

            if (jm_file_exists(arg)) {
                if (remove(arg) == 0)
                    removed++;
                else
                    fprintf(stderr, "[JumpMeow] 删除失败：%s\n", arg);
            }
        } else if (strcmp(verb, "path") == 0) {
            jm_remove_from_path(arg);
        } else if (strcmp(verb, "regkey") == 0) {
            if (jm_delete_regkey(arg))
                removed++;
            else
                fprintf(stderr, "[JumpMeow] 删除注册表项失败：%s\n", arg);
        }
    }
    fclose(f);

    remove(manifest);

    /* 清掉安装目录里剩下的东西（除了正在跑的卸载器自己） */
    {
        char child[JM_MAX_PATH];
        const char *skip1 = "uninstall.txt";
        const char *skip2 = "installed.json";

#if JM_ISWIN
        WIN32_FIND_DATAA fd;
        HANDLE h;
        char pattern[JM_MAX_PATH];

        snprintf(pattern, sizeof(pattern), "%s\\*", dir);
        h = FindFirstFileA(pattern, &fd);
        if (h != INVALID_HANDLE_VALUE) {
            do {
                const char *bn = fd.cFileName;
                if (strcmp(bn, ".") == 0 || strcmp(bn, "..") == 0)
                    continue;
                if (strcmp(bn, selfname) == 0 || strcmp(bn, skip1) == 0 || strcmp(bn, skip2) == 0)
                    continue;
                snprintf(child, sizeof(child), "%s\\%s", dir, bn);
                if (fd.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY)
                    jm_remove_tree(child);
                else
                    DeleteFileA(child);
            } while (FindNextFileA(h, &fd));
            FindClose(h);
        }
#else
        DIR *d = opendir(dir);
        if (d) {
            struct dirent *e;
            while ((e = readdir(d)) != NULL) {
                const char *bn = e->d_name;
                if (strcmp(bn, ".") == 0 || strcmp(bn, "..") == 0)
                    continue;
                if (strcmp(bn, selfname) == 0 || strcmp(bn, skip1) == 0 || strcmp(bn, skip2) == 0)
                    continue;
                snprintf(child, sizeof(child), "%s/%s", dir, bn);
                if (jm_is_dir(child))
                    jm_remove_tree(child);
                else
                    remove(child);
            }
            closedir(d);
        }
#endif
    }

    printf("[JumpMeow] 卸载完成，共删除 %d 个文件。\n", removed);
    fflush(stdout);

    jm_self_delete(self, dir);
    return 0;
}

/* ------------------------------------------------------------------ */

int main(int argc, char **argv)
{
    char self[JM_MAX_PATH];
    int want_no_elevate = 0;
    int i;

#if JM_ISWIN
    /* 控制台按 UTF-8 输出，中文提示才不会乱码 */
    SetConsoleOutputCP(CP_UTF8);
    SetConsoleCP(CP_UTF8);
#endif

    if (!jm_exe_path(self, sizeof(self))) {
        fprintf(stderr, "[JumpMeow] 无法确定自身路径。\n");
        return 2;
    }

    for (i = 1; i < argc; i++) {
        if (strcmp(argv[i], "--help") == 0 || strcmp(argv[i], "-h") == 0) {
            printf("用法：\n");
            printf("  setup.exe                    解包并启动安装向导\n");
            printf("  setup.exe uninstall          卸载已安装的程序\n");
            printf("  setup.exe --no-elevate       不申请管理员权限（装到用户目录时用）\n");
            return 0;
        }
        if (strcmp(argv[i], "--no-elevate") == 0)
            want_no_elevate = 1;
    }

    /* 装到 Program Files / /opt 这类地方需要管理员权限，先提权再干活。
     * 卸载同理（要删系统目录里的文件）。 */
    if (!want_no_elevate && !jm_is_elevated()) {
        printf("[JumpMeow] 需要管理员权限，正在请求...\n");
        fflush(stdout);

        if (jm_elevate(self, argc, argv))
            return 0;

        fprintf(stderr,
                "[JumpMeow] 没能拿到管理员权限，将以普通权限继续。\n"
                "[JumpMeow] 装到系统目录可能会失败，可以改装到用户目录。\n");
    }

    if (argc >= 2 && strcmp(argv[1], "uninstall") == 0)
        return jm_run_uninstall(self);

    return jm_run_bootstrap(self, argc, argv);
}

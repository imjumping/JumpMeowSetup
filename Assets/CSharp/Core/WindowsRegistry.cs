using System;
using System.Runtime.InteropServices;
using System.Text;

/// <summary>
/// Windows 注册表读写。
///
/// 为什么不用 Microsoft.Win32.Registry：项目的 API 兼容级别是 .NET Standard 2.1，
/// 该配置下 Registry 类不存在。P/Invoke 在任何 API 级别、任何后端（Mono/IL2CPP）下都能用。
///
/// 两个踩过的坑（别再改回去）：
/// 1) RegCreateKeyEx 的 lpClass 必须声明成 string。声明成 IntPtr 再传 IntPtr.Zero
///    会在调用瞬间直接触发 AccessViolationException（进程当场崩，catch 都来不及）。
/// 2) 读 REG_EXPAND_SZ 时字节长度必须取偶数。奇数长度会让 UTF-16 解码出孤立的
///    替换字符 U+FFFD，一旦再写回去就固化成乱码，还会污染 PATH。
///    所以读写都改成手动分配非托管内存，字节精确可控。
/// </summary>
internal static class RegistryHelper
{
    private const int HKEY_CURRENT_USER = unchecked((int)0x80000001);
    private const int KEY_QUERY_VALUE = 0x0001;
    private const int KEY_SET_VALUE = 0x0002;
    private const int KEY_ALL_ACCESS = 0xF003F;

    private const int REG_SZ = 1;
    private const int REG_EXPAND_SZ = 2;

    private const int HWND_BROADCAST = 0xffff;
    private const int WM_SETTINGCHANGE = 0x001A;
    private const string ENVIRONMENT = "Environment";

    [DllImport("advapi32.dll", EntryPoint = "RegOpenKeyExW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int RegOpenKeyEx(IntPtr hKey, string subKey, int options, int samDesired,
        out IntPtr result);

    [DllImport("advapi32.dll", EntryPoint = "RegQueryValueExW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int RegQueryValueEx(IntPtr hKey, string valueName, IntPtr reserved,
        out int type, IntPtr data, out int dataSize);

    [DllImport("advapi32.dll", EntryPoint = "RegSetValueExW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int RegSetValueEx(IntPtr hKey, string valueName, int reserved, int type,
        IntPtr data, int dataSize);

    [DllImport("advapi32.dll", EntryPoint = "RegCreateKeyExW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int RegCreateKeyEx(IntPtr hKey, string subKey, int reserved,
        string className, int options, int samDesired, IntPtr securityAttributes, out IntPtr result);

    [DllImport("advapi32.dll", EntryPoint = "RegDeleteValueW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int RegDeleteValue(IntPtr hKey, string valueName);

    [DllImport("advapi32.dll", EntryPoint = "RegDeleteKeyW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int RegDeleteKey(IntPtr hKey, string subKey);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern int RegCloseKey(IntPtr hKey);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, int msg, IntPtr wParam,
        string lParam, int flags, int timeout, out IntPtr result);

    // ------------------------------------------------------------------
    // 底层：字节精确的读写
    // ------------------------------------------------------------------

    /// <summary>读一个字符串值（REG_SZ / REG_EXPAND_SZ）。读不到返回 null。</summary>
    private static string ReadString(IntPtr key, string valueName)
    {
        int type, size;
        if (RegQueryValueEx(key, valueName, IntPtr.Zero, out type, IntPtr.Zero, out size) != 0 || size <= 0)
            return null;
        if (type != REG_SZ && type != REG_EXPAND_SZ)
            return null;

        IntPtr mem = Marshal.AllocHGlobal(size);
        try
        {
            int got = size;
            if (RegQueryValueEx(key, valueName, IntPtr.Zero, out type, mem, out got) != 0)
                return null;

            int len = got;
            while (len > 0 && Marshal.ReadByte(mem, len - 1) == 0)
                len--;
            len -= len % 2;     // 必须是偶数，否则会解出替换字符

            if (len <= 0)
                return "";

            var buf = new byte[len];
            Marshal.Copy(mem, buf, 0, len);
            return Encoding.Unicode.GetString(buf);
        }
        finally
        {
            Marshal.FreeHGlobal(mem);
        }
    }

    /// <summary>写一个字符串值。</summary>
    private static bool WriteString(IntPtr key, string valueName, string data, int type)
    {
        byte[] raw = Encoding.Unicode.GetBytes((data ?? "") + "\0");
        IntPtr mem = Marshal.AllocHGlobal(raw.Length);
        try
        {
            Marshal.Copy(raw, 0, mem, raw.Length);
            return RegSetValueEx(key, valueName, 0, type, mem, raw.Length) == 0;
        }
        finally
        {
            Marshal.FreeHGlobal(mem);
        }
    }

    // ------------------------------------------------------------------
    // 环境变量 PATH
    // ------------------------------------------------------------------

    /// <summary>读取 HKCU\Environment 的 PATH（未展开环境变量的原始值）。</summary>
    public static string ReadUserPath()
    {
        IntPtr key;
        if (RegOpenKeyEx(new IntPtr(HKEY_CURRENT_USER), ENVIRONMENT, 0, KEY_QUERY_VALUE, out key) != 0)
            return null;
        try
        {
            return ReadString(key, "Path");
        }
        finally
        {
            RegCloseKey(key);
        }
    }

    public static bool WriteUserPath(string value)
    {
        IntPtr key;
        if (RegOpenKeyEx(new IntPtr(HKEY_CURRENT_USER), ENVIRONMENT, 0, KEY_SET_VALUE, out key) != 0)
            return false;
        try
        {
            return WriteString(key, "Path", value, REG_EXPAND_SZ);
        }
        finally
        {
            RegCloseKey(key);
        }
    }

    /// <summary>通知系统环境变量已变化，让新开的进程能读到。</summary>
    public static void BroadcastEnvironmentChange()
    {
        IntPtr result;
        SendMessageTimeout(new IntPtr(HWND_BROADCAST), WM_SETTINGCHANGE, IntPtr.Zero,
            "Environment", 0x0002, 5000, out result);
    }

    // ------------------------------------------------------------------
    // 通用键值
    // ------------------------------------------------------------------

    /// <summary>在 HKCU 下创建/写入一个字符串值（自动建键）。</summary>
    public static bool SetStringValue(string subKey, string valueName, string data)
    {
        IntPtr key;
        if (!RegCreateKeyRecursive(new IntPtr(HKEY_CURRENT_USER), subKey, out key))
            return false;
        try
        {
            return WriteString(key, valueName, data, REG_SZ);
        }
        finally
        {
            RegCloseKey(key);
        }
    }

    /// <summary>读取 HKCU 下某个字符串值，读不到返回 null。</summary>
    public static string GetStringValue(string subKey, string valueName)
    {
        IntPtr key;
        if (RegOpenKeyEx(new IntPtr(HKEY_CURRENT_USER), subKey, 0, KEY_QUERY_VALUE, out key) != 0)
            return null;
        try
        {
            return ReadString(key, valueName);
        }
        finally
        {
            RegCloseKey(key);
        }
    }

    public static bool DeleteValue(string subKey, string valueName)
    {
        IntPtr key;
        if (RegOpenKeyEx(new IntPtr(HKEY_CURRENT_USER), subKey, 0, KEY_SET_VALUE, out key) != 0)
            return false;
        try
        {
            return RegDeleteValue(key, valueName) == 0;
        }
        finally
        {
            RegCloseKey(key);
        }
    }

    /// <summary>递归删除 HKCU 下的一个键（删除不存在的键返回 false，不抛异常）。</summary>
    public static bool DeleteKeyTree(string subKey)
    {
        IntPtr key;
        if (RegOpenKeyEx(new IntPtr(HKEY_CURRENT_USER), subKey, 0, KEY_ALL_ACCESS, out key) != 0)
            return false;
        try
        {
            while (true)
            {
                IntPtr sub;
                if (RegOpenKeyEx(key, null, 0, KEY_ALL_ACCESS, out sub) != 0)
                    break;
                string name = ReadSubKeyName(sub);
                RegCloseKey(sub);
                if (string.IsNullOrEmpty(name))
                    break;
                if (RegDeleteKey(key, name) != 0)
                    break;
            }
            return RegDeleteKey(new IntPtr(HKEY_CURRENT_USER), subKey) == 0;
        }
        finally
        {
            RegCloseKey(key);
        }
    }

    /// <summary>
    /// 逐级创建键。每一级只传一段名字，避免出现
    /// HKCU\Software\Software\... 这种嵌套出来的垃圾键。
    /// </summary>
    private static bool RegCreateKeyRecursive(IntPtr root, string subKey, out IntPtr key)
    {
        key = IntPtr.Zero;

        if (string.IsNullOrEmpty(subKey))
            return false;

        string[] parts = subKey.Split('\\');
        IntPtr cur = root;
        bool opened = false;

        for (int i = 0; i < parts.Length; i++)
        {
            string name = parts[i];
            if (name.Length == 0)
                continue;

            IntPtr next;
            // lpClass 是"可写"的指针：原生函数会往里写类名。
            // 声明成 IntPtr 并传 IntPtr.Zero 会当场 AccessViolation，
            // 所以声明成 string 并传空串，给它一个真实缓冲区。
            int rc = RegCreateKeyEx(cur, name, 0, "", 0, KEY_ALL_ACCESS, IntPtr.Zero, out next);
            if (rc != 0)
            {
                if (opened)
                    RegCloseKey(cur);
                return false;
            }

            if (opened)
                RegCloseKey(cur);
            cur = next;
            opened = true;
        }

        if (!opened)
            return false;

        key = cur;
        return true;
    }

    [DllImport("advapi32.dll", EntryPoint = "RegEnumKeyExW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int RegEnumKeyEx(IntPtr hKey, int index, StringBuilder name,
        int nameLength, IntPtr reserved, string className, IntPtr classNameLength,
        IntPtr keyClass, IntPtr options);

    private static string ReadSubKeyName(IntPtr key)
    {
        var sb = new StringBuilder(256);
        // lpClass 同样是可写指针，必须给一个真实缓冲区（空串即可）
        int len = RegEnumKeyEx(key, 0, sb, sb.Capacity, IntPtr.Zero, "", IntPtr.Zero,
            IntPtr.Zero, IntPtr.Zero);
        return len > 0 ? sb.ToString() : null;
    }
}

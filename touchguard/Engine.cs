using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;

namespace TouchGuard
{
    public enum Act { LockTouch, UnlockTouch, FullLock, UnlockAll, LockKeyboard, LockMouse }

    // A shortcut is any 2-4 keys held down together
    public class Hotkey
    {
        public int[] Keys { get; set; } = Array.Empty<int>();

        static readonly Dictionary<int, string> Names = new()
        {
            [8] = "Backspace", [9] = "Tab", [13] = "Enter", [16] = "Shift", [17] = "Ctrl", [18] = "Alt",
            [20] = "Caps Lock", [32] = "Space", [33] = "Page Up", [34] = "Page Down", [91] = "Win",
            [186] = ";", [187] = "=", [188] = ",", [189] = "-", [190] = ".", [191] = "/",
            [192] = "`", [219] = "[", [220] = "\\", [221] = "]", [222] = "'"
        };

        public string[] Parts()
        {
            var parts = new List<string>();
            foreach (var vk in Keys)
            {
                if (Names.TryGetValue(vk, out var name)) { parts.Add(name); continue; }
                var k = KeyInterop.KeyFromVirtualKey(vk).ToString();
                parts.Add(k.Length == 2 && k[0] == 'D' ? k.Substring(1) : k);
            }
            return parts.ToArray();
        }
    }

    public class Settings
    {
        public Dictionary<Act, Hotkey> Chords { get; set; } = new();
        public int Minutes { get; set; } = 5;
        public bool Notify { get; set; } = true;

        static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TouchGuard");
        static readonly string FilePath = Path.Combine(Dir, "settings.json");

        public static Settings Load()
        {
            Settings s = null;
            try { s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)); } catch { }
            s ??= new Settings();
            // Ctrl+Alt + L, U, K, U, J, M
            int[] defaults = { 'L', 'U', 'K', 'U', 'J', 'M' };
            for (int i = 0; i < defaults.Length; i++)
                s.Chords.TryAdd((Act)i, new Hotkey { Keys = new[] { 17, 18, defaults[i] } });
            if (s.Minutes < 1) s.Minutes = 5;
            return s;
        }
        public void Save()
        {
            try { Directory.CreateDirectory(Dir); File.WriteAllText(FilePath, JsonSerializer.Serialize(this)); } catch { }
        }
    }

    public class Hooks : IDisposable
    {
        delegate IntPtr Proc(int code, IntPtr w, IntPtr l);
        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, Proc p, IntPtr mod, uint thread);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);

        public bool Keyboard, Mouse, AnyLock;
        public Func<int[], bool> Shortcut;
        public Action<int[]> Capture;   // null result = cancelled
        public Action Emergency;

        readonly Proc kProc, mProc;   // kept in fields so they are not garbage-collected
        readonly IntPtr kHook, mHook;
        readonly Dictionary<int, long> held = new();   // key -> last time seen
        readonly SortedSet<int> recorded = new();
        long escSince;

        public Hooks()
        {
            kProc = OnKey; mProc = OnMouse;
            var module = GetModuleHandle(null);
            kHook = SetWindowsHookEx(13, kProc, module, 0);
            mHook = SetWindowsHookEx(14, mProc, module, 0);
            if (kHook == IntPtr.Zero || mHook == IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
        }

        public void Reset() { held.Clear(); recorded.Clear(); escSince = 0; }

        // left and right Shift/Ctrl/Alt/Win count as the same key
        static int Normal(int vk) => vk switch { 160 or 161 => 16, 162 or 163 => 17, 164 or 165 => 18, 92 => 91, _ => vk };

        IntPtr OnKey(int code, IntPtr w, IntPtr l)
        {
            if (code < 0) return CallNextHookEx(kHook, code, w, l);
            int vk = Normal(Marshal.ReadInt32(l));
            int msg = (int)w;
            if (msg is 0x100 or 0x104)
            {
                long now = Environment.TickCount64;
                // Emergency exit: hold Esc for 5 seconds
                if (vk == 27 && AnyLock)
                {
                    if (escSince == 0) escSince = now;
                    else if (now - escSince >= 5000) { escSince = 0; Emergency?.Invoke(); }
                }
                bool repeat = held.ContainsKey(vk);
                // forget keys whose release Windows never reported
                foreach (var old in new List<int>(held.Keys))
                    if (now - held[old] > 10000) held.Remove(old);
                held[vk] = now;

                if (Capture != null)
                {
                    if (vk == 27) { recorded.Clear(); Capture(null); }
                    else if (recorded.Count < 4) recorded.Add(vk);
                    return 1;
                }
                if (!repeat && held.Count >= 2 && Shortcut != null)
                {
                    var keys = new List<int>(held.Keys);
                    keys.Sort();
                    if (Shortcut(keys.ToArray())) return 1;
                }
                if (Keyboard) return 1;
            }
            else
            {
                held.Remove(vk);
                if (vk == 27) escSince = 0;
                // recording ends when the first key is released
                if (Capture != null && recorded.Count > 0)
                {
                    var keys = new int[recorded.Count];
                    recorded.CopyTo(keys);
                    recorded.Clear();
                    Capture(keys);
                }
                // key releases always pass, so keys never stay stuck
            }
            return CallNextHookEx(kHook, code, w, l);
        }

        IntPtr OnMouse(int code, IntPtr w, IntPtr l)
        {
            // block everything except button releases
            if (code >= 0 && Mouse && (int)w is not (0x202 or 0x205 or 0x208 or 0x20C)) return 1;
            return CallNextHookEx(mHook, code, w, l);
        }

        public void Dispose() { UnhookWindowsHookEx(kHook); UnhookWindowsHookEx(mHook); }
    }

    // Disables the real HID touchscreen device (usage page 0x0D, usage 0x04). Works on any Windows language.
    public static class Touch
    {
        static readonly SemaphoreSlim gate = new(1, 1);

        public static async Task<string> SetAsync(bool enable)
        {
            await gate.WaitAsync();
            try { return await Task.Run(() => Run(enable)); }
            finally { gate.Release(); }
        }

        public static string Run(bool enable)
        {
            string script = "$ProgressPreference='SilentlyContinue'; try { " +
                "$d = Get-PnpDevice -PresentOnly -Class HIDClass | Where-Object { $_.HardwareID -contains 'HID_DEVICE_UP:000D_U:0004' }; " +
                "if (-not $d) { exit 2 }; " +
                "$d | " + (enable ? "Enable" : "Disable") + "-PnpDevice -Confirm:$false -ErrorAction Stop; exit 0 } catch { exit 1 }";
            try
            {
                var exe = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
                var info = new ProcessStartInfo(exe, "-NoProfile -NonInteractive -EncodedCommand " +
                    Convert.ToBase64String(Encoding.Unicode.GetBytes(script)))
                { UseShellExecute = false, CreateNoWindow = true };
                using var p = Process.Start(info);
                if (!p.WaitForExit(20000)) { p.Kill(); return "Windows did not respond in time."; }
                return p.ExitCode switch
                {
                    0 => null,
                    2 => "No touchscreen device was found.",
                    _ => "Windows refused to change the device. Check Device Manager."
                };
            }
            catch (Exception ex) { return ex.Message; }
        }
    }
}

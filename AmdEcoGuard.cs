using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Management;
using System.Media;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace AmdEcoGuard
{
    static class Program
    {
        // =====================================================================
        // CREATOR & RELEASE CONFIGURATION (Edit your profile links below)
        // =====================================================================
        public static readonly string AppVersion = "3.1.0 (Beta)";
        public static readonly string CreatorHandle = "zed-py";
        public static readonly string GitHubProfileUrl = "https://github.com/zed-py";
        public static readonly string GitHubRepoUrl = "https://github.com/zed-py/System-Controls";
        public static readonly string PatreonUrl = "https://www.patreon.com/zed_py";
        public static readonly string ko-fiUrl = "https://ko-fi.com/zed_py";
        public static readonly string UpiId = "zed.py@axl"; // Replace with your creator UPI ID

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        static void Main(string[] args)
        {
            bool argExit = false, argManual = false, argAutoStart = false;
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    if (args[i].Equals("/exit", StringComparison.OrdinalIgnoreCase)) argExit = true;
                    if (args[i].Equals("/manual", StringComparison.OrdinalIgnoreCase)) argManual = true;
                    if (args[i].Equals("/autostart", StringComparison.OrdinalIgnoreCase)) argAutoStart = true;
                }
            }

            if (argExit)
            {
                try { using (EventWaitHandle ev = EventWaitHandle.OpenExisting("Local\\SystemControls_Exit_Event")) ev.Set(); }
                catch { }
                return;
            }

            if (!IsRunningAsAdmin())
            {
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo(Application.ExecutablePath) { Verb = "runas", UseShellExecute = true };
                    if (argManual) psi.Arguments = "/manual";
                    else if (argAutoStart) psi.Arguments = "/autostart";
                    Process.Start(psi);
                }
                catch { }
                return;
            }

            try { SetProcessDPIAware(); } catch { }

            bool createdNew;
            using (Mutex mutex = new Mutex(true, "Local\\SystemControls_SingleInstance_Mutex", out createdNew))
            {
                EventWaitHandle showEv = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\SystemControls_ShowDashboard_Event");
                EventWaitHandle manEv = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\SystemControls_ShowManual_Event");
                EventWaitHandle exitEv = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\SystemControls_Exit_Event");

                if (!createdNew)
                {
                    if (argManual) manEv.Set(); else showEv.Set();
                    showEv.Dispose(); manEv.Dispose(); exitEv.Dispose();
                    return;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new EcoGuardContext(showEv, manEv, exitEv, argManual, !argAutoStart));
            }
        }

        private static bool IsRunningAsAdmin()
        {
            try { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); }
            catch { return false; }
        }

        public static void OpenUrlSafe(string url)
        {
            try
            {
                if (!string.IsNullOrEmpty(url) && url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                    using (Process p = Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })) { }
            }
            catch { }
        }
    }

    public static class DiagLog
    {
        private static readonly object LogLock = new object();
        private static readonly List<string> Entries = new List<string>();
        public static void Add(string msg)
        {
            lock (LogLock)
            {
                Entries.Add(DateTime.Now.ToString("HH:mm:ss") + " | " + msg);
                if (Entries.Count > 80) Entries.RemoveAt(0);
            }
        }
        public static string Dump() { lock (LogLock) { return string.Join(Environment.NewLine, Entries.ToArray()); } }
    }

    // =========================================================================
    // 1. PERSISTENT SYSTEM & MINMEM PROFILE
    // =========================================================================
    public class SystemProfile
    {
        public bool FirstRunSeeded = false;
        public bool CompatNoticeShown = false;
        public bool PowerSaverActive = false;
        public string PrevSchemeGuid = "";
        public int PrevBrightness = 70;
        public bool AutoSwitchHz = true;
        public bool LiveStatsWindowedDefault = false;
        public int ChargeLimitPercent = 0;
        public bool ChargeAlarmSound = true;
        public bool AutoEcoAt20Percent = true;
        public int EcoCpuBoostMode = 0;

        // MinMem RAM Optimizer Preferences
        public bool MinMemTrimWorkingSets = true;
        public bool MinMemReclaimStandby = true;
        public bool MinMemPurgeLowPriority = true;
        public bool MinMemFlushModified = true;
        public bool MinMemCompactFileCache = true;
        public bool MinMemAutoThresholdOn = false;
        public int MinMemThresholdPercent = 82;
        public int MinMemIntervalMinutes = 0;

        public DateTime LastThreeDayScanUtc = DateTime.MinValue;
        public HashSet<string> AutoSuppressProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> MutedCriticalAlerts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static readonly object SyncLock = new object();
        private static readonly string DataDir = @"C:\ProgramData\AmdEcoGuard";
        private static readonly string ProfilePath = @"C:\ProgramData\AmdEcoGuard\profile.json";

        public static SystemProfile Load()
        {
            SystemProfile p = new SystemProfile();
            lock (SyncLock)
            {
                try
                {
                    if (!Directory.Exists(DataDir)) Directory.CreateDirectory(DataDir);
                    if (!File.Exists(ProfilePath)) return p;
                    string text = File.ReadAllText(ProfilePath, Encoding.UTF8);
                    p.FirstRunSeeded = ExtractBool(text, "FirstRunSeeded", false);
                    p.CompatNoticeShown = ExtractBool(text, "CompatNoticeShown", false);
                    p.PowerSaverActive = ExtractBool(text, "PowerSaverActive", false);
                    p.PrevSchemeGuid = ExtractString(text, "PrevSchemeGuid", "");
                    p.PrevBrightness = ExtractInt(text, "PrevBrightness", 70);
                    p.AutoSwitchHz = ExtractBool(text, "AutoSwitchHz", true);
                    p.LiveStatsWindowedDefault = ExtractBool(text, "LiveStatsWindowedDefault", false);
                    p.ChargeLimitPercent = ExtractInt(text, "ChargeLimitPercent", 0);
                    if (p.ChargeLimitPercent < 0 || p.ChargeLimitPercent > 99) p.ChargeLimitPercent = 0;
                    p.ChargeAlarmSound = ExtractBool(text, "ChargeAlarmSound", true);
                    p.AutoEcoAt20Percent = ExtractBool(text, "AutoEcoAt20Percent", true);
                    p.EcoCpuBoostMode = ExtractInt(text, "EcoCpuBoostMode", 0);

                    p.MinMemTrimWorkingSets = ExtractBool(text, "MinMemTrimWorkingSets", true);
                    p.MinMemReclaimStandby = ExtractBool(text, "MinMemReclaimStandby", true);
                    p.MinMemPurgeLowPriority = ExtractBool(text, "MinMemPurgeLowPriority", true);
                    p.MinMemFlushModified = ExtractBool(text, "MinMemFlushModified", true);
                    p.MinMemCompactFileCache = ExtractBool(text, "MinMemCompactFileCache", true);
                    p.MinMemAutoThresholdOn = ExtractBool(text, "MinMemAutoThresholdOn", false);
                    p.MinMemThresholdPercent = ExtractInt(text, "MinMemThresholdPercent", 82);
                    p.MinMemIntervalMinutes = ExtractInt(text, "MinMemIntervalMinutes", 0);

                    DateTime dt;
                    if (DateTime.TryParse(ExtractString(text, "LastThreeDayScanUtc", ""), null, System.Globalization.DateTimeStyles.RoundtripKind, out dt))
                        p.LastThreeDayScanUtc = dt;
                    foreach (string s in ExtractArray(text, "AutoSuppressProcesses"))
                        if (CriticalityAdvisor.IsAllowlistedPoller(s)) p.AutoSuppressProcesses.Add(s);
                    foreach (string s in ExtractArray(text, "MutedCriticalAlerts"))
                        p.MutedCriticalAlerts.Add(s);
                }
                catch { }
            }
            return p;
        }

        public void Save()
        {
            lock (SyncLock)
            {
                try
                {
                    if (!Directory.Exists(DataDir)) Directory.CreateDirectory(DataDir);
                    StringBuilder sb = new StringBuilder();
                    sb.AppendLine("{");
                    sb.AppendLine("  \"FirstRunSeeded\": " + (FirstRunSeeded ? "true" : "false") + ",");
                    sb.AppendLine("  \"CompatNoticeShown\": " + (CompatNoticeShown ? "true" : "false") + ",");
                    sb.AppendLine("  \"PowerSaverActive\": " + (PowerSaverActive ? "true" : "false") + ",");
                    sb.AppendLine("  \"PrevSchemeGuid\": \"" + Esc(PrevSchemeGuid) + "\",");
                    sb.AppendLine("  \"PrevBrightness\": " + PrevBrightness + ",");
                    sb.AppendLine("  \"AutoSwitchHz\": " + (AutoSwitchHz ? "true" : "false") + ",");
                    sb.AppendLine("  \"LiveStatsWindowedDefault\": " + (LiveStatsWindowedDefault ? "true" : "false") + ",");
                    sb.AppendLine("  \"ChargeLimitPercent\": " + ChargeLimitPercent + ",");
                    sb.AppendLine("  \"ChargeAlarmSound\": " + (ChargeAlarmSound ? "true" : "false") + ",");
                    sb.AppendLine("  \"AutoEcoAt20Percent\": " + (AutoEcoAt20Percent ? "true" : "false") + ",");
                    sb.AppendLine("  \"EcoCpuBoostMode\": " + EcoCpuBoostMode + ",");
                    sb.AppendLine("  \"MinMemTrimWorkingSets\": " + (MinMemTrimWorkingSets ? "true" : "false") + ",");
                    sb.AppendLine("  \"MinMemReclaimStandby\": " + (MinMemReclaimStandby ? "true" : "false") + ",");
                    sb.AppendLine("  \"MinMemPurgeLowPriority\": " + (MinMemPurgeLowPriority ? "true" : "false") + ",");
                    sb.AppendLine("  \"MinMemFlushModified\": " + (MinMemFlushModified ? "true" : "false") + ",");
                    sb.AppendLine("  \"MinMemCompactFileCache\": " + (MinMemCompactFileCache ? "true" : "false") + ",");
                    sb.AppendLine("  \"MinMemAutoThresholdOn\": " + (MinMemAutoThresholdOn ? "true" : "false") + ",");
                    sb.AppendLine("  \"MinMemThresholdPercent\": " + MinMemThresholdPercent + ",");
                    sb.AppendLine("  \"MinMemIntervalMinutes\": " + MinMemIntervalMinutes + ",");
                    sb.AppendLine("  \"LastThreeDayScanUtc\": \"" + LastThreeDayScanUtc.ToString("o") + "\",");
                    sb.AppendLine("  \"AutoSuppressProcesses\": " + FmtArr(AutoSuppressProcesses) + ",");
                    sb.AppendLine("  \"MutedCriticalAlerts\": " + FmtArr(MutedCriticalAlerts));
                    sb.AppendLine("}");
                    File.WriteAllText(ProfilePath, sb.ToString(), Encoding.UTF8);
                }
                catch { }
            }
        }

        public List<string> GetSuppressSnapshot() { lock (SyncLock) { return new List<string>(AutoSuppressProcesses); } }
        public int GetSuppressCount() { lock (SyncLock) { return AutoSuppressProcesses.Count; } }
        public bool ContainsSuppress(string n) { lock (SyncLock) { return AutoSuppressProcesses.Contains(n); } }
        public bool AddSuppress(string n) { lock (SyncLock) { return AutoSuppressProcesses.Add(n); } }
        public bool ContainsMuted(string n) { lock (SyncLock) { return MutedCriticalAlerts.Contains(n); } }
        public void AddMuted(string n) { lock (SyncLock) { MutedCriticalAlerts.Add(n); } }
        public void ClearLearnedLists() { lock (SyncLock) { AutoSuppressProcesses.Clear(); MutedCriticalAlerts.Clear(); } Save(); }

        private static string Esc(string s) { return (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\""); }
        private static string FmtArr(IEnumerable<string> items) { List<string> q = new List<string>(); foreach (string i in items) q.Add("\"" + Esc(i) + "\""); return "[" + string.Join(", ", q.ToArray()) + "]"; }
        private static bool ExtractBool(string j, string k, bool d) { Match m = Regex.Match(j, "\"" + k + "\"\\s*:\\s*(true|false)", RegexOptions.IgnoreCase); return m.Success ? m.Groups[1].Value.Equals("true", StringComparison.OrdinalIgnoreCase) : d; }
        private static int ExtractInt(string j, string k, int d) { Match m = Regex.Match(j, "\"" + k + "\"\\s*:\\s*(-?\\d+)"); int v; return (m.Success && int.TryParse(m.Groups[1].Value, out v)) ? v : d; }
        private static string ExtractString(string j, string k, string d) { Match m = Regex.Match(j, "\"" + k + "\"\\s*:\\s*\"([^\"]*)\""); return m.Success ? m.Groups[1].Value.Replace("\\\\", "\\") : d; }
        private static List<string> ExtractArray(string j, string k)
        {
            List<string> l = new List<string>();
            Match m = Regex.Match(j, "\"" + k + "\"\\s*:\\s*\\[([^\\]]*)\\]");
            if (m.Success) foreach (Match i in Regex.Matches(m.Groups[1].Value, "\"([^\"]+)\"")) l.Add(i.Groups[1].Value);
            return l;
        }
    }

    // =========================================================================
    // 2. MINMEM NATIVE WINDOWS NT MEMORY OPTIMIZATION ENGINE
    // =========================================================================
    public class MinMemSnapshot
    {
        public double TotalGB, ActiveAppGB, StandbyCacheGB, FreeHeadroomGB;
        public int LoadPercent;
    }

    public static class MinMemEngine
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct MEMORYSTATUSEX
        {
            public uint dwLength, dwMemoryLoad;
            public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)] private struct LUID { public uint LowPart; public int HighPart; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] private struct TOKEN_PRIVILEGES { public int PrivilegeCount; public LUID Luid; public int Attributes; }

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)] private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetSystemFileCacheSize(IntPtr MinimumFileCacheSize, IntPtr MaximumFileCacheSize, int Flags);
        [DllImport("psapi.dll", SetLastError = true)] private static extern bool EmptyWorkingSet(IntPtr hProcess);
        [DllImport("ntdll.dll", SetLastError = true)] private static extern int NtSetSystemInformation(int SystemInformationClass, ref int SystemInformation, int SystemInformationLength);
        [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)] private static extern bool OpenProcessToken(IntPtr ProcessHandle, int DesiredAccess, out IntPtr TokenHandle);
        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern bool LookupPrivilegeValue(string lpSystemName, string lpName, ref LUID lpLuid);
        [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)] private static extern bool AdjustTokenPrivileges(IntPtr TokenHandle, bool DisableAllPrivileges, ref TOKEN_PRIVILEGES NewState, int BufferLength, IntPtr PreviousState, IntPtr ReturnLength);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CloseHandle(IntPtr hObject);

        private static bool privilegesEnabled = false;
        private static readonly object CleanLock = new object();
        private static PerformanceCounter standbyNormalCounter, standbyReserveCounter, modifiedBytesCounter;
        private static bool countersInitDone = false;

        public static double LastFreedMB = 0;
        public static double SessionFreedMB = 0;

        private static void EnsurePrivileges()
        {
            if (privilegesEnabled) return;
            try
            {
                IntPtr hToken;
                if (OpenProcessToken(Process.GetCurrentProcess().Handle, 0x0028, out hToken))
                {
                    try
                    {
                        EnableSinglePrivilege(hToken, "SeProfileSingleProcessPrivilege");
                        EnableSinglePrivilege(hToken, "SeIncreaseQuotaPrivilege");
                        privilegesEnabled = true;
                    }
                    finally { CloseHandle(hToken); }
                }
            }
            catch { }
        }

        private static void EnableSinglePrivilege(IntPtr hToken, string privName)
        {
            LUID luid = new LUID();
            if (LookupPrivilegeValue(null, privName, ref luid))
            {
                TOKEN_PRIVILEGES tp = new TOKEN_PRIVILEGES { PrivilegeCount = 1, Luid = luid, Attributes = 0x00000002 };
                AdjustTokenPrivileges(hToken, false, ref tp, Marshal.SizeOf(typeof(TOKEN_PRIVILEGES)), IntPtr.Zero, IntPtr.Zero);
            }
        }

        private static void EnsureCacheCounters()
        {
            if (countersInitDone) return;
            countersInitDone = true;
            try { standbyNormalCounter = new PerformanceCounter("Memory", "Standby Cache Normal Priority Bytes", true); standbyNormalCounter.NextValue(); } catch { }
            try { standbyReserveCounter = new PerformanceCounter("Memory", "Standby Cache Reserve Bytes", true); standbyReserveCounter.NextValue(); } catch { }
            try { modifiedBytesCounter = new PerformanceCounter("Memory", "Modified Page List Bytes", true); modifiedBytesCounter.NextValue(); } catch { }
        }

        public static MinMemSnapshot GetSnapshot()
        {
            MinMemSnapshot snap = new MinMemSnapshot();
            try
            {
                MEMORYSTATUSEX m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX)) };
                if (GlobalMemoryStatusEx(ref m))
                {
                    snap.TotalGB = Math.Round(m.ullTotalPhys / 1073741824.0, 2);
                    double availGB = m.ullAvailPhys / 1073741824.0;
                    snap.ActiveAppGB = Math.Round(Math.Max(0.1, snap.TotalGB - availGB), 2);
                    snap.LoadPercent = (int)m.dwMemoryLoad;

                    EnsureCacheCounters();
                    double cacheBytes = 0;
                    try { if (standbyNormalCounter != null) cacheBytes += standbyNormalCounter.NextValue(); } catch { }
                    try { if (standbyReserveCounter != null) cacheBytes += standbyReserveCounter.NextValue(); } catch { }
                    try { if (modifiedBytesCounter != null) cacheBytes += modifiedBytesCounter.NextValue(); } catch { }

                    double cacheGB = cacheBytes / 1073741824.0;
                    if (cacheGB > availGB) cacheGB = availGB * 0.75;
                    snap.StandbyCacheGB = Math.Round(Math.Max(0.0, cacheGB), 2);
                    snap.FreeHeadroomGB = Math.Round(Math.Max(0.0, availGB - snap.StandbyCacheGB), 2);
                }
            }
            catch { }
            return snap;
        }

        public static double OptimizeNow(SystemProfile profile)
        {
            lock (CleanLock)
            {
                EnsurePrivileges();
                ulong availBefore = GetAvailableBytes();

                if (profile.MinMemTrimWorkingSets)
                {
                    int cmdWorkingSets = 2;
                    try { NtSetSystemInformation(80, ref cmdWorkingSets, 4); } catch { }

                    Process[] procs = null;
                    try
                    {
                        procs = Process.GetProcesses();
                        foreach (Process p in procs)
                        {
                            try
                            {
                                if (p.Id > 4 && !CriticalityAdvisor.IsKernelCritical(p))
                                    EmptyWorkingSet(p.Handle);
                            }
                            catch { }
                        }
                    }
                    catch { }
                    finally { if (procs != null) foreach (Process p in procs) p.Dispose(); }
                }

                if (profile.MinMemFlushModified)
                {
                    int cmdModified = 3;
                    try { NtSetSystemInformation(80, ref cmdModified, 4); } catch { }
                }

                if (profile.MinMemReclaimStandby)
                {
                    int cmdStandby = 4;
                    try { NtSetSystemInformation(80, ref cmdStandby, 4); } catch { }
                }

                if (profile.MinMemPurgeLowPriority)
                {
                    int cmdLowPri = 5;
                    try { NtSetSystemInformation(80, ref cmdLowPri, 4); } catch { }
                }

                if (profile.MinMemCompactFileCache)
                {
                    try { SetSystemFileCacheSize(new IntPtr(-1), new IntPtr(-1), 0); } catch { }
                    int cmdCombine = 8;
                    try { NtSetSystemInformation(80, ref cmdCombine, 4); } catch { }
                }

                Thread.Sleep(180);
                ulong availAfter = GetAvailableBytes();
                double freedMB = (availAfter > availBefore) ? Math.Round((availAfter - availBefore) / 1048576.0, 1) : 0.0;
                LastFreedMB = freedMB;
                SessionFreedMB = Math.Round(SessionFreedMB + freedMB, 1);
                DiagLog.Add("MinMem reclaimed " + freedMB.ToString("0.0") + " MB");
                return freedMB;
            }
        }

        private static ulong GetAvailableBytes()
        {
            try
            {
                MEMORYSTATUSEX m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX)) };
                if (GlobalMemoryStatusEx(ref m)) return m.ullAvailPhys;
            }
            catch { }
            return 0;
        }
    }

    // =========================================================================
    // 3. MINMEM POPUP WINDOW (Warm Amber / Carbon Theme, Custom Layout)
    // =========================================================================
    public class MinMemForm : Form
    {
        private System.Windows.Forms.Timer uiTimer;
        private readonly List<Font> ownedFonts = new List<Font>();
        private SystemProfile profile;
        private float dpiScale = 1.0f;
        private volatile bool isOptimizing = false;

        private Label lblLoadPct, lblActiveVal, lblStandbyVal, lblFreeVal, lblResultStats;
        private Panel barTrack, barActive, barStandby;
        private CheckBox chkWorkSet, chkStandby, chkLowPri, chkModified, chkFileCache, chkAutoThresh;
        private NumericUpDown numThresh;
        private ComboBox cmbInterval;
        private Button btnOptimize;

        private int S(int px) { return (int)Math.Round(px * dpiScale); }
        private Font MakeFont(string fam, float sz, FontStyle st) { Font f = new Font(fam, sz, st); ownedFonts.Add(f); return f; }

        public MinMemForm(SystemProfile sysProfile)
        {
            profile = sysProfile;
            using (Graphics g = CreateGraphics()) dpiScale = Math.Max(1.0f, g.DpiX / 96.0f);

            Text = "MinMem — Smart RAM Optimizer (" + Program.AppVersion + ")";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(26, 24, 22);
            ForeColor = Color.FromArgb(245, 240, 232);
            ClientSize = new Size(S(436), S(412));

            BuildLayout();
            uiTimer = new System.Windows.Forms.Timer { Interval = 1200 };
            uiTimer.Tick += delegate { RefreshStats(); };
            uiTimer.Start();
            RefreshStats();
        }

        private void BuildLayout()
        {
            Panel headerCard = new Panel { Location = new Point(S(14), S(12)), Size = new Size(S(408), S(116)), BackColor = Color.FromArgb(36, 33, 29) };
            Controls.Add(headerCard);

            headerCard.Controls.Add(new Label { Text = "MINMEM  //  PHYSICAL MEMORY TELEMETRY", Font = MakeFont("Segoe UI", 8.2f, FontStyle.Bold), ForeColor = Color.FromArgb(245, 175, 55), Location = new Point(S(12), S(8)), Size = new Size(S(260), S(16)) });
            lblLoadPct = new Label { Text = "--% Used", Font = MakeFont("Segoe UI", 12.5f, FontStyle.Bold), ForeColor = Color.FromArgb(255, 195, 70), Location = new Point(S(280), S(4)), Size = new Size(S(116), S(24)), TextAlign = ContentAlignment.TopRight };
            headerCard.Controls.Add(lblLoadPct);

            barTrack = new Panel { Location = new Point(S(12), S(32)), Size = new Size(S(384), S(16)), BackColor = Color.FromArgb(22, 20, 18) };
            headerCard.Controls.Add(barTrack);

            barActive = new Panel { Location = new Point(0, 0), Size = new Size(S(120), S(16)), BackColor = Color.FromArgb(240, 155, 45) };
            barStandby = new Panel { Location = new Point(S(120), 0), Size = new Size(S(80), S(16)), BackColor = Color.FromArgb(65, 185, 175) };
            barTrack.Controls.Add(barActive);
            barTrack.Controls.Add(barStandby);

            lblActiveVal = new Label { Text = "Active App Footprint: -- GB", Font = MakeFont("Segoe UI", 8.5f, FontStyle.Bold), ForeColor = Color.FromArgb(250, 185, 85), Location = new Point(S(12), S(56)), Size = new Size(S(384), S(18)) };
            lblStandbyVal = new Label { Text = "Cached Standby Pool: -- GB", Font = MakeFont("Segoe UI", 8.5f, FontStyle.Regular), ForeColor = Color.FromArgb(95, 210, 200), Location = new Point(S(12), S(75)), Size = new Size(S(384), S(18)) };
            lblFreeVal = new Label { Text = "Available Free Headroom: -- GB", Font = MakeFont("Segoe UI", 8.5f, FontStyle.Regular), ForeColor = Color.FromArgb(190, 185, 178), Location = new Point(S(12), S(94)), Size = new Size(S(384), S(18)) };
            headerCard.Controls.Add(lblActiveVal); headerCard.Controls.Add(lblStandbyVal); headerCard.Controls.Add(lblFreeVal);

            Panel targetCard = new Panel { Location = new Point(S(14), S(138)), Size = new Size(S(408), S(142)), BackColor = Color.FromArgb(34, 31, 28) };
            Controls.Add(targetCard);
            targetCard.Controls.Add(new Label { Text = "RECLAIM OPERATIONS", Font = MakeFont("Segoe UI", 8.2f, FontStyle.Bold), ForeColor = Color.FromArgb(245, 175, 55), Location = new Point(S(12), S(8)), Size = new Size(S(260), S(16)) });

            chkWorkSet = new CheckBox { Text = "Trim App Working Sets (Release unused app pages)", Font = MakeFont("Segoe UI", 8.4f, FontStyle.Regular), ForeColor = Color.FromArgb(235, 230, 222), Checked = profile.MinMemTrimWorkingSets, Location = new Point(S(12), S(28)), Size = new Size(S(384), S(21)) };
            chkStandby = new CheckBox { Text = "Reclaim Standby Cache (Clear inactive file cache)", Font = MakeFont("Segoe UI", 8.4f, FontStyle.Regular), ForeColor = Color.FromArgb(235, 230, 222), Checked = profile.MinMemReclaimStandby, Location = new Point(S(12), S(50)), Size = new Size(S(384), S(21)) };
            chkLowPri = new CheckBox { Text = "Purge Low-Priority Standby Pages", Font = MakeFont("Segoe UI", 8.4f, FontStyle.Regular), ForeColor = Color.FromArgb(235, 230, 222), Checked = profile.MinMemPurgeLowPriority, Location = new Point(S(12), S(72)), Size = new Size(S(384), S(21)) };
            chkModified = new CheckBox { Text = "Flush Modified Page List to Disk", Font = MakeFont("Segoe UI", 8.4f, FontStyle.Regular), ForeColor = Color.FromArgb(235, 230, 222), Checked = profile.MinMemFlushModified, Location = new Point(S(12), S(94)), Size = new Size(S(384), S(21)) };
            chkFileCache = new CheckBox { Text = "Compact System File Cache & Combine Pages", Font = MakeFont("Segoe UI", 8.4f, FontStyle.Regular), ForeColor = Color.FromArgb(235, 230, 222), Checked = profile.MinMemCompactFileCache, Location = new Point(S(12), S(116)), Size = new Size(S(384), S(21)) };

            EventHandler saveTargets = delegate
            {
                profile.MinMemTrimWorkingSets = chkWorkSet.Checked;
                profile.MinMemReclaimStandby = chkStandby.Checked;
                profile.MinMemPurgeLowPriority = chkLowPri.Checked;
                profile.MinMemFlushModified = chkModified.Checked;
                profile.MinMemCompactFileCache = chkFileCache.Checked;
                profile.Save();
            };
            chkWorkSet.CheckedChanged += saveTargets; chkStandby.CheckedChanged += saveTargets; chkLowPri.CheckedChanged += saveTargets; chkModified.CheckedChanged += saveTargets; chkFileCache.CheckedChanged += saveTargets;
            targetCard.Controls.Add(chkWorkSet); targetCard.Controls.Add(chkStandby); targetCard.Controls.Add(chkLowPri); targetCard.Controls.Add(chkModified); targetCard.Controls.Add(chkFileCache);

            Panel autoCard = new Panel { Location = new Point(S(14), S(288)), Size = new Size(S(408), S(64)), BackColor = Color.FromArgb(34, 31, 28) };
            Controls.Add(autoCard);

            chkAutoThresh = new CheckBox { Text = "Auto-Optimize when RAM exceeds (%):", Font = MakeFont("Segoe UI", 8.3f, FontStyle.Regular), ForeColor = Color.FromArgb(225, 220, 212), Checked = profile.MinMemAutoThresholdOn, Location = new Point(S(12), S(8)), Size = new Size(S(246), S(22)) };
            chkAutoThresh.CheckedChanged += delegate { profile.MinMemAutoThresholdOn = chkAutoThresh.Checked; profile.Save(); };
            autoCard.Controls.Add(chkAutoThresh);

            numThresh = new NumericUpDown { Minimum = 60, Maximum = 95, Value = Math.Max(60, Math.Min(95, profile.MinMemThresholdPercent)), Font = MakeFont("Segoe UI", 8.4f, FontStyle.Bold), BackColor = Color.FromArgb(46, 42, 38), ForeColor = Color.White, Location = new Point(S(266), S(7)), Size = new Size(S(64), S(24)) };
            numThresh.ValueChanged += delegate { profile.MinMemThresholdPercent = (int)numThresh.Value; profile.Save(); };
            autoCard.Controls.Add(numThresh);

            autoCard.Controls.Add(new Label { Text = "Periodic Background Trim:", Font = MakeFont("Segoe UI", 8.3f, FontStyle.Regular), ForeColor = Color.FromArgb(225, 220, 212), Location = new Point(S(12), S(36)), Size = new Size(S(175), S(20)) });
            cmbInterval = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, BackColor = Color.FromArgb(46, 42, 38), ForeColor = Color.White, Font = MakeFont("Segoe UI", 8.2f, FontStyle.Regular), Location = new Point(S(195), S(33)), Size = new Size(S(135), S(24)) };
            cmbInterval.Items.AddRange(new object[] { "Off (Manual Only)", "Every 15 Minutes", "Every 30 Minutes", "Every 60 Minutes" });
            cmbInterval.SelectedIndex = (profile.MinMemIntervalMinutes == 15) ? 1 : (profile.MinMemIntervalMinutes == 30 ? 2 : (profile.MinMemIntervalMinutes == 60 ? 3 : 0));
            cmbInterval.SelectedIndexChanged += delegate
            {
                profile.MinMemIntervalMinutes = (cmbInterval.SelectedIndex == 1) ? 15 : (cmbInterval.SelectedIndex == 2 ? 30 : (cmbInterval.SelectedIndex == 3 ? 60 : 0));
                profile.Save();
            };
            autoCard.Controls.Add(cmbInterval);

            btnOptimize = new Button { Text = "Optimize RAM Now", FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(215, 130, 25), ForeColor = Color.White, Font = MakeFont("Segoe UI", 9.2f, FontStyle.Bold), Location = new Point(S(14), S(362)), Size = new Size(S(180), S(36)) };
            btnOptimize.FlatAppearance.BorderSize = 0;
            btnOptimize.Click += delegate { RunOptimizeAsync(); };
            Controls.Add(btnOptimize);

            lblResultStats = new Label { Text = string.Format("Last Freed: {0:0.0} MB  |  Session: {1:0.0} MB", MinMemEngine.LastFreedMB, MinMemEngine.SessionFreedMB), Font = MakeFont("Segoe UI", 8.2f, FontStyle.Bold), ForeColor = Color.FromArgb(95, 210, 200), Location = new Point(S(202), S(362)), Size = new Size(S(220), S(36)), TextAlign = ContentAlignment.MiddleRight };
            Controls.Add(lblResultStats);
        }

        private void RunOptimizeAsync()
        {
            if (isOptimizing) return;
            isOptimizing = true;
            btnOptimize.Enabled = false;
            btnOptimize.Text = "Optimizing...";
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { MinMemEngine.OptimizeNow(profile); }
                finally
                {
                    isOptimizing = false;
                    if (!IsDisposed && IsHandleCreated)
                        BeginInvoke((Action)delegate { btnOptimize.Enabled = true; btnOptimize.Text = "Optimize RAM Now"; RefreshStats(); });
                }
            });
        }

        private void RefreshStats()
        {
            if (IsDisposed) return;
            MinMemSnapshot s = MinMemEngine.GetSnapshot();
            lblLoadPct.Text = s.LoadPercent + "% Used";
            lblActiveVal.Text = string.Format("Active App Footprint: {0:0.00} GB / {1:0.00} GB", s.ActiveAppGB, s.TotalGB);
            lblStandbyVal.Text = string.Format("Cached Standby Pool: {0:0.00} GB (Reclaimable)", s.StandbyCacheGB);
            lblFreeVal.Text = string.Format("Available Free Headroom: {0:0.00} GB", s.FreeHeadroomGB);
            lblResultStats.Text = string.Format("Last Freed: {0:0.0} MB  |  Session: {1:0.0} MB", MinMemEngine.LastFreedMB, MinMemEngine.SessionFreedMB);

            if (s.TotalGB > 0)
            {
                int wAct = (int)Math.Max(4, Math.Round((s.ActiveAppGB / s.TotalGB) * barTrack.Width));
                int wStb = (int)Math.Max(0, Math.Round((s.StandbyCacheGB / s.TotalGB) * barTrack.Width));
                if (wAct + wStb > barTrack.Width) wStb = Math.Max(0, barTrack.Width - wAct);
                barActive.Width = wAct;
                barStandby.Location = new Point(wAct, 0);
                barStandby.Width = wStb;
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e) { if (uiTimer != null) { uiTimer.Stop(); uiTimer.Dispose(); uiTimer = null; } base.OnFormClosing(e); }
        protected override void Dispose(bool disposing) { base.Dispose(disposing); if (disposing) { foreach (Font f in ownedFonts) f.Dispose(); ownedFonts.Clear(); } }
    }

    // =========================================================================
    // 4. DATA STRUCTURES & MULTI-SYSTEM AMD HARDWARE ENGINE
    // =========================================================================
    public class BatterySnapshot
    {
        public bool HasBattery, PowerOnline, Discharging, Charging;
        public double DesignCapacityWh, FullChargedCapacityWh, RemainingCapacityWh, HealthPercent, WearPercent, ChargePercent, DischargeWatts, ChargeWatts, VoltageV;
        public int CycleCount = -1, EstimatedMinutesLeft = -1;
    }

    public class LiveTelemetry
    {
        public BatterySnapshot Battery;
        public double CpuLoadPercent, CpuClockGHz, CpuMaxClockGHz, CpuWatts, TotalSystemWatts, RamUsedGB, RamTotalGB, StandbyGB;
        public string TotalWattsLabel;
        public int GpuPowerState, RefreshRateHz, BrightnessPercent;
    }

    public static class NativeHardware
    {
        private static readonly Guid GUID_DEVCLASS_DISPLAY = new Guid("4d36e968-e325-11ce-bfc1-08002be10318");
        private const int DIGCF_PRESENT = 0x00000002;

        [StructLayout(LayoutKind.Sequential)] private struct SP_DEVINFO_DATA { public uint cbSize; public Guid ClassGuid; public uint DevInst; public IntPtr Reserved; }
        [StructLayout(LayoutKind.Sequential)] private struct DEVPROPKEY { public Guid fmtid; public uint pid; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
        private struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
            public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
            public int dmFields, dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
            public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
            public short dmLogPixels; public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
        }

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr SetupDiGetClassDevs(ref Guid ClassGuid, string Enumerator, IntPtr hwndParent, uint Flags);
        [DllImport("setupapi.dll", SetLastError = true)] private static extern bool SetupDiEnumDeviceInfo(IntPtr DeviceInfoSet, uint MemberIndex, ref SP_DEVINFO_DATA DeviceInfoData);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool SetupDiGetDeviceInstanceId(IntPtr DeviceInfoSet, ref SP_DEVINFO_DATA DeviceInfoData, StringBuilder DeviceInstanceId, int DeviceInstanceIdSize, out int RequiredSize);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool SetupDiGetDevicePropertyW(IntPtr DeviceInfoSet, ref SP_DEVINFO_DATA DeviceInfoData, ref DEVPROPKEY PropertyKey, out uint PropertyType, byte[] PropertyBuffer, int PropertyBufferSize, out int RequiredSize, uint Flags);
        [DllImport("setupapi.dll", SetLastError = true)] private static extern bool SetupDiDestroyDeviceInfoList(IntPtr DeviceInfoSet);
        [DllImport("user32.dll")] private static extern bool EnumDisplaySettings(string deviceName, int modeNum, ref DEVMODE devMode);
        [DllImport("user32.dll")] private static extern int ChangeDisplaySettings(ref DEVMODE devMode, int flags);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool DestroyIcon(IntPtr hIcon);
        [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        private static readonly string[] IntegratedAmdDevIds = new string[]
        {
            "DEV_1636", "DEV_1638", "DEV_164C", "DEV_15E7", "DEV_15BF", "DEV_150E",
            "DEV_1506", "DEV_15D8", "DEV_1681", "DEV_1900", "DEV_1901", "DEV_15C8", "DEV_15DD", "DEV_164E"
        };

        // Personalized System Hardware Identity & Compatibility Flags
        public static string CpuName = "Detecting CPU...";
        public static string CpuManufacturer = "";
        public static int CpuBaseClockMHz = 3000;
        public static string IntegratedGpuName = "";
        public static string DiscreteGpuName = "None Detected";
        public static string DiscreteGpuInstanceId = "";
        public static string AllGpusDisplaySummary = "Detecting GPU...";
        public static bool IsAmdCpu = false;
        public static bool HasAmdIntegratedGpu = false;
        public static bool HasAmdDiscreteGpu = false;
        public static bool IsFullAmdReady = false;
        public static string CompatBadgeText = "Checking Hardware...";
        public static string CompatDetailedNotice = "";

        public static List<int> SupportedRefreshRates = new List<int>();
        public static bool HardwareChargeControlSupported = false;

        private static double cachedDesignWh = -1, cachedFullWh = -1;
        private static int cachedCycles = -2;
        private static DateTime lastFullWhRead = DateTime.MinValue;

        public static void DetectHardware()
        {
            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher("SELECT Name, Manufacturer, MaxClockSpeed FROM Win32_Processor"))
                {
                    foreach (ManagementObject obj in s.Get())
                    {
                        if (obj["Name"] != null) CpuName = obj["Name"].ToString().Trim();
                        if (obj["Manufacturer"] != null) CpuManufacturer = obj["Manufacturer"].ToString().Trim();
                        if (obj["MaxClockSpeed"] != null) CpuBaseClockMHz = Convert.ToInt32(obj["MaxClockSpeed"]);
                        break;
                    }
                }
            }
            catch { }

            IsAmdCpu = (CpuManufacturer.IndexOf("AMD", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        CpuName.IndexOf("AMD", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        CpuName.IndexOf("Ryzen", StringComparison.OrdinalIgnoreCase) >= 0);

            try
            {
                List<string> allGpuNames = new List<string>();
                List<KeyValuePair<string, string>> amdGpus = new List<KeyValuePair<string, string>>();

                using (ManagementObjectSearcher s = new ManagementObjectSearcher("SELECT Name, PNPDeviceID FROM Win32_VideoController"))
                {
                    foreach (ManagementObject obj in s.Get())
                    {
                        string pnp = obj["PNPDeviceID"] != null ? obj["PNPDeviceID"].ToString() : "";
                        string name = obj["Name"] != null ? obj["Name"].ToString().Trim() : "";
                        if (!string.IsNullOrEmpty(name)) allGpuNames.Add(name);
                        if (pnp.IndexOf("VEN_1002", StringComparison.OrdinalIgnoreCase) >= 0)
                            amdGpus.Add(new KeyValuePair<string, string>(pnp, name));
                    }
                }

                foreach (KeyValuePair<string, string> gpu in amdGpus)
                {
                    bool isIgpu = false;
                    foreach (string id in IntegratedAmdDevIds)
                        if (gpu.Key.IndexOf(id, StringComparison.OrdinalIgnoreCase) >= 0) { isIgpu = true; break; }
                    if (!isIgpu && Regex.IsMatch(gpu.Value, @"Radeon\(TM\)\s+Graphics|Radeon\s+(610M|660M|680M|740M|760M|780M|880M|890M|Vega)", RegexOptions.IgnoreCase))
                        isIgpu = true;

                    if (isIgpu)
                    {
                        HasAmdIntegratedGpu = true;
                        IntegratedGpuName = gpu.Value;
                    }
                    else
                    {
                        HasAmdDiscreteGpu = true;
                        DiscreteGpuInstanceId = gpu.Key;
                        DiscreteGpuName = gpu.Value;
                    }
                }

                AllGpusDisplaySummary = (allGpuNames.Count > 0) ? string.Join(" + ", allGpuNames.ToArray()) : "Standard Display Adapter";
            }
            catch { }

            EvaluateCompatibility();
            RefreshSupportedRates();
            try { using (ManagementObjectSearcher s = new ManagementObjectSearcher(@"root\dcim\sysman", "SELECT * FROM DCIM_BIOSService")) foreach (ManagementObject o in s.Get()) { HardwareChargeControlSupported = true; break; } } catch { }
            try { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Control Panel\Keyboard", true)) if (k != null) k.SetValue("InitialKeyboardIndicators", "2", RegistryValueKind.String); } catch { }
            DiagLog.Add("CPU: " + CpuName + " | GPUs: " + AllGpusDisplaySummary + " | FullAmd=" + IsFullAmdReady);
        }

        private static void EvaluateCompatibility()
        {
            if (IsAmdCpu && HasAmdDiscreteGpu)
            {
                IsFullAmdReady = true;
                CompatBadgeText = "AMD Ryzen + Radeon Ready (Good to Go)";
                CompatDetailedNotice =
                    "Hardware Verified: " + CpuName + " + " + DiscreteGpuName + ".\n\n" +
                    "Good to go! Your system meets all hardware requirements for full AMD Ryzen + Radeon D3cold power management, CPU boost tuning, refresh rate switching, and MinMem RAM optimization.";
            }
            else if (IsAmdCpu && HasAmdIntegratedGpu && !HasAmdDiscreteGpu)
            {
                IsFullAmdReady = false;
                CompatBadgeText = "AMD APU Detected (dGPU Features Greyed Out)";
                CompatDetailedNotice =
                    "Detected CPU: " + CpuName + "\nDetected GPU: " + AllGpusDisplaySummary + " (Integrated Only)\n\n" +
                    "Because no separate discrete AMD Radeon GPU (RX dGPU) is installed, the following dGPU-only features are greyed out to prevent anomalies:\n" +
                    "  • Clean dGPU Pollers & Enforce D3cold Sleep\n" +
                    "  • dGPU Wakeup Poller Guard & iGPU App Shifting\n\n" +
                    "Active & Ready on Your PC: Eco CPU Boost Mode, Screen Refresh Rate, Brightness, Battery Charging Limit, and MinMem RAM Optimizer.\n\n" +
                    "Stay tuned for upcoming versions — we are working toward maximum compatibility across all hardware configurations!";
            }
            else
            {
                IsFullAmdReady = false;
                List<string> disabledFeatures = new List<string>();
                if (!HasAmdDiscreteGpu)
                {
                    disabledFeatures.Add("• Clean dGPU Pollers & Enforce D3cold Sleep (Requires AMD Radeon dGPU)");
                    disabledFeatures.Add("• dGPU Wakeup Poller Guard & AMD ULPS Registry Control");
                }
                if (!IsAmdCpu)
                {
                    disabledFeatures.Add("• Eco CPU Boost Mode (Requires AMD Ryzen Processor)");
                }

                CompatBadgeText = "Partial Compatibility (Click for Details)";
                CompatDetailedNotice =
                    "Detected CPU: " + CpuName + "\nDetected GPU: " + AllGpusDisplaySummary + "\n\n" +
                    "All features may not work properly on non-AMD hardware. To prevent system anomalies, the following unsupported features have been greyed out:\n" +
                    string.Join("\n", disabledFeatures.ToArray()) + "\n\n" +
                    "Fully Supported & Active on Your PC:\n" +
                    "  • MinMem Smart RAM Optimizer\n" +
                    "  • Screen Refresh Rate & Brightness Controls\n" +
                    "  • Battery Health & Charging Limit Alarm\n" +
                    "  • Live Power Telemetry & Flush DNS Cache\n\n" +
                    "Stay tuned for upcoming versions — we are working toward maximum compatibility!";
            }
        }

        public static void BindExecutableToIgpu(string exeFullPath)
        {
            try
            {
                if (!HasAmdDiscreteGpu || string.IsNullOrEmpty(exeFullPath) || !File.Exists(exeFullPath)) return;
                if (exeFullPath.IndexOf("\\Windows\\", StringComparison.OrdinalIgnoreCase) >= 0) return;
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\DirectX\UserGpuPreferences"))
                    if (key != null) key.SetValue(exeFullPath, "GpuPreference=1;", RegistryValueKind.String);
            }
            catch { }
        }

        public static bool TrySetHardwareChargeLimit(int stopPercent)
        {
            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher(@"root\dcim\sysman", "SELECT * FROM DCIM_BIOSService"))
                    foreach (ManagementObject bios in s.Get())
                    {
                        if (stopPercent <= 0) bios.InvokeMethod("SetBIOSAttributes", new object[] { null, null, new string[] { "PrimaryBattChargeCfg" }, new string[] { "Standard" }, "" });
                        else { int st = Math.Max(50, stopPercent - 5); bios.InvokeMethod("SetBIOSAttributes", new object[] { null, null, new string[] { "PrimaryBattChargeCfg", "CustomChargeStart", "CustomChargeStop" }, new string[] { "Custom", st.ToString(), stopPercent.ToString() }, "" }); }
                        return true;
                    }
            }
            catch { }
            return false;
        }

        public static List<int> RefreshSupportedRates()
        {
            HashSet<int> rates = new HashSet<int>();
            DEVMODE cur = new DEVMODE { dmSize = (short)Marshal.SizeOf(typeof(DEVMODE)) };
            if (EnumDisplaySettings(null, -1, ref cur) && cur.dmPelsWidth > 0)
            {
                int m = 0; DEVMODE dm = new DEVMODE { dmSize = (short)Marshal.SizeOf(typeof(DEVMODE)) };
                while (EnumDisplaySettings(null, m++, ref dm))
                    if (dm.dmPelsWidth == cur.dmPelsWidth && dm.dmPelsHeight == cur.dmPelsHeight && dm.dmBitsPerPel == cur.dmBitsPerPel && dm.dmDisplayFrequency >= 40) rates.Add(dm.dmDisplayFrequency);
                if (cur.dmDisplayFrequency >= 40) rates.Add(cur.dmDisplayFrequency);
            }
            if (rates.Count > 0) { List<int> sorted = new List<int>(rates); sorted.Sort(); sorted.Reverse(); SupportedRefreshRates = sorted; }
            else if (SupportedRefreshRates.Count == 0) SupportedRefreshRates.Add(60);
            return SupportedRefreshRates;
        }

        public static int GetMaxRefreshRate() { if (SupportedRefreshRates.Count == 0) RefreshSupportedRates(); return SupportedRefreshRates[0]; }
        public static int GetMinRefreshRate() { if (SupportedRefreshRates.Count == 0) RefreshSupportedRates(); return SupportedRefreshRates.Contains(60) ? 60 : SupportedRefreshRates[SupportedRefreshRates.Count - 1]; }

        public static int GetDiscreteGpuPowerState()
        {
            if (!HasAmdDiscreteGpu || string.IsNullOrEmpty(DiscreteGpuInstanceId)) return 0;
            Guid cg = GUID_DEVCLASS_DISPLAY;
            IntPtr h = SetupDiGetClassDevs(ref cg, null, IntPtr.Zero, DIGCF_PRESENT);
            if (h == IntPtr.Zero || h.ToInt64() == -1) return 0;
            try
            {
                SP_DEVINFO_DATA d = new SP_DEVINFO_DATA { cbSize = (uint)Marshal.SizeOf(typeof(SP_DEVINFO_DATA)) };
                DEVPROPKEY pk = new DEVPROPKEY { fmtid = new Guid("540B947E-8B40-45BC-A8A2-6A0B894CBDA2"), pid = 10 };
                for (uint i = 0; SetupDiEnumDeviceInfo(h, i, ref d); i++)
                {
                    int req; StringBuilder sb = new StringBuilder(512);
                    if (SetupDiGetDeviceInstanceId(h, ref d, sb, sb.Capacity, out req) && sb.ToString().Equals(DiscreteGpuInstanceId, StringComparison.OrdinalIgnoreCase))
                    {
                        uint pt; byte[] buf = new byte[64]; int ob;
                        if (SetupDiGetDevicePropertyW(h, ref d, ref pk, out pt, buf, buf.Length, out ob, 0) && ob >= 8) return BitConverter.ToInt32(buf, 4);
                    }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(h); }
            return 0;
        }

        public static int GetRefreshRate() { DEVMODE dm = new DEVMODE { dmSize = (short)Marshal.SizeOf(typeof(DEVMODE)) }; return EnumDisplaySettings(null, -1, ref dm) ? dm.dmDisplayFrequency : 0; }
        public static bool SetRefreshRate(int hz)
        {
            DEVMODE dm = new DEVMODE { dmSize = (short)Marshal.SizeOf(typeof(DEVMODE)) };
            if (EnumDisplaySettings(null, -1, ref dm)) { if (dm.dmDisplayFrequency == hz) return true; dm.dmDisplayFrequency = hz; dm.dmFields = 0x400000; return ChangeDisplaySettings(ref dm, 0) == 0; }
            return false;
        }

        public static void TurnOffDisplayNow() { ThreadPool.QueueUserWorkItem(delegate { Thread.Sleep(400); PostMessage((IntPtr)0xFFFF, 0x0112, (IntPtr)0xF170, (IntPtr)2); }); }

        public static int GetBrightness()
        {
            try { using (ManagementObjectSearcher s = new ManagementObjectSearcher(@"root\WMI", "SELECT CurrentBrightness FROM WmiMonitorBrightness")) foreach (ManagementObject o in s.Get()) return Convert.ToInt32(o["CurrentBrightness"]); } catch { }
            return -1;
        }

        public static void SetBrightness(int target)
        {
            try
            {
                int cur = GetBrightness(); if (cur < 0 || cur == target) return;
                byte c = (byte)Math.Max(0, Math.Min(100, target));
                using (ManagementObjectSearcher s = new ManagementObjectSearcher(@"root\WMI", "SELECT * FROM WmiMonitorBrightnessMethods"))
                    foreach (ManagementObject o in s.Get()) { o.InvokeMethod("WmiSetBrightness", new object[] { (uint)1, c }); break; }
            }
            catch { }
        }

        public static bool HasPhysicalExternalMonitor()
        {
            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher(@"root\WMI", "SELECT Active, VideoOutputTechnology FROM WmiMonitorConnectionParams"))
                    foreach (ManagementObject o in s.Get())
                    {
                        bool a = o["Active"] != null && Convert.ToBoolean(o["Active"]);
                        int t = o["VideoOutputTechnology"] != null ? Convert.ToInt32(o["VideoOutputTechnology"]) : 0;
                        if (a && (t == 4 || t == 5 || t == 10 || t == 11)) return true;
                    }
            }
            catch { }
            return false;
        }

        public static BatterySnapshot GetBatterySnapshot()
        {
            BatterySnapshot snap = new BatterySnapshot();
            PowerStatus ps = SystemInformation.PowerStatus;
            snap.PowerOnline = (ps.PowerLineStatus == PowerLineStatus.Online);
            snap.HasBattery = ((ps.BatteryChargeStatus & BatteryChargeStatus.NoSystemBattery) == 0);
            if (ps.BatteryLifePercent <= 1.0f && ps.BatteryLifePercent >= 0f) snap.ChargePercent = Math.Round(ps.BatteryLifePercent * 100.0, 1);
            if (!snap.HasBattery) return snap;

            if (cachedDesignWh < 0)
            {
                try { using (ManagementObjectSearcher s = new ManagementObjectSearcher(@"root\WMI", "SELECT DesignedCapacity FROM BatteryStaticData")) foreach (ManagementObject o in s.Get()) { if (o["DesignedCapacity"] != null) { cachedDesignWh = Math.Round(Convert.ToDouble(o["DesignedCapacity"]) / 1000.0, 2); break; } } }
                catch { cachedDesignWh = 0; }
            }
            snap.DesignCapacityWh = cachedDesignWh;

            if (cachedFullWh < 0 || (DateTime.UtcNow - lastFullWhRead).TotalSeconds > 60)
            {
                lastFullWhRead = DateTime.UtcNow;
                try { using (ManagementObjectSearcher s = new ManagementObjectSearcher(@"root\WMI", "SELECT FullChargedCapacity FROM BatteryFullChargedCapacity")) foreach (ManagementObject o in s.Get()) { if (o["FullChargedCapacity"] != null) { cachedFullWh = Math.Round(Convert.ToDouble(o["FullChargedCapacity"]) / 1000.0, 2); break; } } }
                catch { if (cachedFullWh < 0) cachedFullWh = 0; }
            }
            snap.FullChargedCapacityWh = cachedFullWh;

            if (cachedCycles == -2)
            {
                try { using (ManagementObjectSearcher s = new ManagementObjectSearcher(@"root\WMI", "SELECT CycleCount FROM BatteryCycleCount")) foreach (ManagementObject o in s.Get()) { if (o["CycleCount"] != null) { cachedCycles = Convert.ToInt32(o["CycleCount"]); break; } } } catch { }
                if (cachedCycles == -2) cachedCycles = -1;
            }
            snap.CycleCount = cachedCycles;

            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher(@"root\WMI", "SELECT Discharging, Charging, DischargeRate, ChargeRate, RemainingCapacity, Voltage, PowerOnline FROM BatteryStatus"))
                    foreach (ManagementObject o in s.Get())
                    {
                        if (o["PowerOnline"] != null) snap.PowerOnline = Convert.ToBoolean(o["PowerOnline"]);
                        if (o["Discharging"] != null) snap.Discharging = Convert.ToBoolean(o["Discharging"]);
                        if (o["Charging"] != null) snap.Charging = Convert.ToBoolean(o["Charging"]);
                        if (o["RemainingCapacity"] != null) snap.RemainingCapacityWh = Math.Round(Convert.ToDouble(o["RemainingCapacity"]) / 1000.0, 2);
                        if (o["Voltage"] != null) snap.VoltageV = Math.Round(Convert.ToDouble(o["Voltage"]) / 1000.0, 2);
                        if (o["DischargeRate"] != null) snap.DischargeWatts = Math.Round(Convert.ToDouble(o["DischargeRate"]) / 1000.0, 2);
                        if (o["ChargeRate"] != null) snap.ChargeWatts = Math.Round(Convert.ToDouble(o["ChargeRate"]) / 1000.0, 2);
                        break;
                    }
            }
            catch { }

            if (snap.DesignCapacityWh > 0 && snap.FullChargedCapacityWh > 0) { snap.HealthPercent = Math.Round(Math.Min(100.0, (snap.FullChargedCapacityWh / snap.DesignCapacityWh) * 100.0), 1); snap.WearPercent = Math.Round(Math.Max(0.0, 100.0 - snap.HealthPercent), 1); }
            if (snap.FullChargedCapacityWh > 0 && snap.RemainingCapacityWh > 0) snap.ChargePercent = Math.Round(Math.Min(100.0, (snap.RemainingCapacityWh / snap.FullChargedCapacityWh) * 100.0), 1);
            if (snap.Discharging && snap.DischargeWatts > 0.5 && snap.RemainingCapacityWh > 0) snap.EstimatedMinutesLeft = (int)Math.Round((snap.RemainingCapacityWh / snap.DischargeWatts) * 60.0);
            return snap;
        }
    }

    public static class TrayIconRenderer
    {
        public static Icon CreateStatusIcon(bool powerSaverOn, bool dgpuAwakeBadge)
        {
            try
            {
                int sz = Math.Max(20, Math.Min(48, SystemInformation.SmallIconSize.Width));
                float k = sz / 32.0f;
                using (Bitmap bmp = new Bitmap(sz, sz))
                using (Graphics g = Graphics.FromImage(bmp))
                using (GraphicsPath shield = new GraphicsPath())
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);
                    shield.AddPolygon(new PointF[] { new PointF(15f * k, 2f * k), new PointF(27f * k, 6f * k), new PointF(25f * k, 19f * k), new PointF(15f * k, 29f * k), new PointF(5f * k, 19f * k), new PointF(3f * k, 6f * k) });

                    if (powerSaverOn)
                    {
                        using (LinearGradientBrush br = new LinearGradientBrush(new RectangleF(2f * k, 2f * k, 26f * k, 28f * k), Color.FromArgb(0, 230, 145), Color.FromArgb(0, 140, 210), LinearGradientMode.ForwardDiagonal)) g.FillPath(br, shield);
                        using (Pen p = new Pen(Color.FromArgb(220, 255, 255), Math.Max(1.2f, 1.5f * k))) g.DrawPath(p, shield);
                    }
                    else
                    {
                        using (SolidBrush br = new SolidBrush(Color.FromArgb(115, 122, 130))) g.FillPath(br, shield);
                        using (Pen p = new Pen(Color.FromArgb(175, 182, 190), Math.Max(1.1f, 1.3f * k))) g.DrawPath(p, shield);
                    }

                    PointF[] bolt = new PointF[] { new PointF(16f * k, 7f * k), new PointF(10f * k, 16f * k), new PointF(15f * k, 16f * k), new PointF(13f * k, 24f * k), new PointF(20f * k, 14f * k), new PointF(15f * k, 14f * k) };
                    using (SolidBrush bb = new SolidBrush(powerSaverOn ? Color.White : Color.FromArgb(220, 224, 228))) g.FillPolygon(bb, bolt);

                    if (powerSaverOn && dgpuAwakeBadge)
                    {
                        RectangleF r = new RectangleF(17.5f * k, 0.5f * k, 13.5f * k, 13.5f * k);
                        using (SolidBrush halo = new SolidBrush(Color.FromArgb(20, 20, 20))) g.FillEllipse(halo, 16.5f * k, 0f, 15f * k, 15f * k);
                        using (SolidBrush rd = new SolidBrush(Color.FromArgb(255, 38, 38))) g.FillEllipse(rd, r);
                        using (Pen ring = new Pen(Color.White, Math.Max(1.1f, 1.2f * k))) g.DrawEllipse(ring, r);
                    }

                    IntPtr hIcon = bmp.GetHicon();
                    try { using (Icon temp = Icon.FromHandle(hIcon)) return (Icon)temp.Clone(); }
                    finally { NativeHardware.DestroyIcon(hIcon); }
                }
            }
            catch { return (Icon)SystemIcons.Shield.Clone(); }
        }
    }

    public class SpeedometerGauge : Panel
    {
        public string Title = "METRIC", PrimaryText = "0", SecondaryText = "";
        public double Value = 0, MaxValue = 100;
        public Color AccentColor = Color.FromArgb(0, 230, 145);

        public SpeedometerGauge() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true); BackColor = Color.FromArgb(24, 28, 35); }
        public void UpdateReading(double val, double maxVal, string primary, string secondary, Color accent) { Value = val; MaxValue = Math.Max(1.0, maxVal); PrimaryText = primary; SecondaryText = secondary; AccentColor = accent; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (Pen border = new Pen(Color.FromArgb(44, 52, 64), 1f)) g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
            using (Font fTitle = new Font("Segoe UI", 8.2f, FontStyle.Bold)) using (SolidBrush bTitle = new SolidBrush(Color.FromArgb(150, 165, 182))) g.DrawString(Title, fTitle, bTitle, 10, 8);

            int dial = Math.Max(52, Math.Min(Width - 36, Height - 48));
            Rectangle arc = new Rectangle((Width - dial) / 2, 28, dial, dial);
            float ratio = (float)Math.Max(0.0, Math.Min(1.0, Value / MaxValue));

            using (Pen trk = new Pen(Color.FromArgb(42, 48, 58), 9f) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawArc(trk, arc, 135f, 270f);
            if (ratio > 0.005f) using (Pen vp = new Pen(AccentColor, 9f) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawArc(vp, arc, 135f, 270f * ratio);

            using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            using (Font fMain = new Font("Segoe UI", 13.0f, FontStyle.Bold)) using (SolidBrush bMain = new SolidBrush(Color.White))
            using (Font fSub = new Font("Segoe UI", 8.2f)) using (SolidBrush bSub = new SolidBrush(Color.FromArgb(170, 182, 195)))
            {
                g.DrawString(PrimaryText, fMain, bMain, new RectangleF(4, arc.Top + dial * 0.28f, Width - 8, 28), sf);
                g.DrawString(SecondaryText, fSub, bSub, new RectangleF(4, Height - 26, Width - 8, 22), sf);
            }
        }
    }

    public class SparklinePanel : Panel
    {
        private readonly List<double> values = new List<double>();
        public SparklinePanel() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true); BackColor = Color.FromArgb(18, 21, 26); }
        public void AddSample(double w) { values.Add(w); if (values.Count > 60) values.RemoveAt(0); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (Pen border = new Pen(Color.FromArgb(45, 52, 62), 1f)) g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
            if (values.Count < 2) { using (SolidBrush b = new SolidBrush(Color.FromArgb(120, 130, 140))) using (Font f = new Font("Segoe UI", 8f)) g.DrawString("Collecting live power samples...", f, b, 10, Height / 2 - 8); return; }

            double maxVal = 15.0;
            for (int i = 0; i < values.Count; i++) if (values[i] > maxVal) maxVal = Math.Ceiling(values[i] / 5.0) * 5.0;
            using (Pen grid = new Pen(Color.FromArgb(30, 35, 42), 1f)) g.DrawLine(grid, 1, Height / 2, Width - 2, Height / 2);

            PointF[] pts = new PointF[values.Count];
            float stepX = (float)(Width - 8) / 59f;
            float startX = Width - 4 - (values.Count - 1) * stepX;
            for (int i = 0; i < values.Count; i++)
            {
                float norm = (float)Math.Max(0.0, Math.Min(1.0, values[i] / maxVal));
                pts[i] = new PointF(startX + i * stepX, (Height - 6) - norm * (Height - 14));
            }
            using (Pen lp = new Pen(Color.FromArgb(0, 225, 150), 2f)) g.DrawLines(lp, pts);
            using (SolidBrush lb = new SolidBrush(Color.FromArgb(130, 142, 155))) using (Font f = new Font("Segoe UI", 7.5f)) g.DrawString("Peak scale: " + maxVal.ToString("0") + " W (60s)", f, lb, 6, 3);
        }
    }

    public class ProcessVerdict { public string ProcessName; public bool IsCritical, CanAutoKill, ShiftedToIgpu; public string Summary; }

    public static class CriticalityAdvisor
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool IsProcessCritical(IntPtr hProcess, out bool Critical);

        private static readonly HashSet<string> SafeToKillAllowlist = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "AMDRSServ", "amdows", "RadeonSoftware", "AWCC", "HWiNFO64", "MSIAfterburner", "GPU-Z", "copilotapp"
        };

        private static readonly HashSet<string> CriticalOsProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "System", "Idle", "smss", "csrss", "wininit", "services", "lsass", "svchost", "dwm", "explorer",
            "LogonUI", "consent", "winlogon", "fontdrvhost", "audiodg", "atiesrxx", "atieclxx", "amdfendrsr",
            "RtkAudUService64", "NahimicService", "WUDFHost", "RuntimeBroker", "ShellExperienceHost",
            "StartMenuExperienceHost", "SearchHost", "TextInputHost", "sihost", "ctfmon", "conhost", "dllhost",
            "spoolsv", "WmiPrvSE", "dasHost", "taskhostw", "SecurityHealthService", "MsMpEng", "SystemControls"
        };

        private static readonly HashSet<string> ProtectedUserApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "firefox", "zen", "msedge", "chrome", "brave", "opera", "xournalpp", "WhatsApp", "ApplicationFrameHost", "Code", "devenv", "obs64"
        };

        public static bool IsKernelCritical(Process p)
        {
            try
            {
                if (CriticalOsProcesses.Contains(p.ProcessName)) return true;
                bool crit = false;
                if (!IsProcessCritical(p.Handle, out crit)) return true;
                return crit;
            }
            catch { return true; }
        }

        public static bool IsAllowlistedPoller(string procName)
        {
            string clean = Path.GetFileNameWithoutExtension(procName ?? "").Trim();
            if (string.IsNullOrEmpty(clean) || CriticalOsProcesses.Contains(clean) || ProtectedUserApps.Contains(clean)) return false;
            return SafeToKillAllowlist.Contains(clean);
        }

        public static void SafeTerminatePoller(string procName)
        {
            if (!IsAllowlistedPoller(procName)) return;
            Process[] ps = null;
            try
            {
                ps = Process.GetProcessesByName(procName);
                foreach (Process p in ps)
                {
                    try { if (!IsKernelCritical(p)) p.Kill(); }
                    catch { }
                }
            }
            catch { }
            finally { if (ps != null) foreach (Process p in ps) p.Dispose(); }
        }

        public static ProcessVerdict EvaluateAndHandle(string procName)
        {
            string clean = Path.GetFileNameWithoutExtension(procName ?? "").Trim();
            if (string.IsNullOrEmpty(clean)) clean = "UnknownProcess";

            if (IsAllowlistedPoller(clean))
                return new ProcessVerdict { ProcessName = clean, IsCritical = false, CanAutoKill = true, Summary = "Non-critical user-space sensor poller. Safe to stop on battery." };

            if (CriticalOsProcesses.Contains(clean))
                return new ProcessVerdict { ProcessName = clean, IsCritical = true, CanAutoKill = false, Summary = "Critical Windows or driver process. Kept running so your laptop never crashes." };

            bool shifted = false;
            Process[] procs = null;
            try
            {
                procs = Process.GetProcessesByName(clean);
                if (procs.Length > 0)
                {
                    if (IsKernelCritical(procs[0]))
                        return new ProcessVerdict { ProcessName = clean, IsCritical = true, CanAutoKill = false, Summary = "Kernel-protected critical process. Kept running for crash safety." };

                    string exe = procs[0].MainModule.FileName;
                    if (!string.IsNullOrEmpty(exe) && exe.IndexOf("\\Windows\\", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        NativeHardware.BindExecutableToIgpu(exe);
                        shifted = true;
                    }
                }
            }
            catch { }
            finally { if (procs != null) foreach (Process p in procs) p.Dispose(); }

            if (shifted)
                return new ProcessVerdict { ProcessName = clean, IsCritical = false, ShiftedToIgpu = true, Summary = "User app kept running (not killed) and bound to Integrated Graphics (iGPU) for future launches." };

            return new ProcessVerdict { ProcessName = clean, IsCritical = true, Summary = "Protected process holding the dGPU awake. Kept running for stability." };
        }
    }

    public class WakeAlertForm : Form
    {
        private CheckBox chkDontShow;
        private System.Windows.Forms.Timer autoCloseTimer;
        private readonly List<Font> ownedFonts = new List<Font>();
        private float dpiScale = 1.0f;
        private int S(int px) { return (int)Math.Round(px * dpiScale); }
        protected override bool ShowWithoutActivation { get { return true; } }

        public WakeAlertForm(ProcessVerdict v, Action<ProcessVerdict, bool, bool> callback)
        {
            using (Graphics g = CreateGraphics()) dpiScale = Math.Max(1.0f, g.DpiX / 96.0f);
            FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.Manual; TopMost = true; ShowInTaskbar = false;
            BackColor = Color.FromArgb(24, 27, 32); Size = new Size(S(380), S(182));
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(wa.Right - Width - S(14), wa.Bottom - Height - S(14));
            Paint += delegate (object s, PaintEventArgs e) { using (Pen b = new Pen(v.CanAutoKill ? Color.FromArgb(220, 55, 55) : Color.FromArgb(245, 175, 55), 1.5f)) e.Graphics.DrawRectangle(b, 0, 0, Width - 1, Height - 1); };

            Font fT = new Font("Segoe UI", 9.5f, FontStyle.Bold), fB = new Font("Segoe UI", 7.8f, FontStyle.Bold), fM = new Font("Segoe UI", 8.3f), fC = new Font("Segoe UI", 8.2f), fBtn = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            ownedFonts.Add(fT); ownedFonts.Add(fB); ownedFonts.Add(fM); ownedFonts.Add(fC); ownedFonts.Add(fBtn);

            Controls.Add(new Label { Text = "AMD dGPU Awake: " + v.ProcessName + ".exe", Font = fT, ForeColor = Color.White, Location = new Point(S(12), S(10)), Size = new Size(S(328), S(20)) });
            Button btnX = new Button { Text = "X", FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(38, 42, 48), ForeColor = Color.LightGray, Font = fB, Location = new Point(S(344), S(8)), Size = new Size(S(26), S(24)) };
            btnX.FlatAppearance.BorderSize = 0; btnX.Click += delegate { Close(); }; Controls.Add(btnX);

            Controls.Add(new Label { Text = v.CanAutoKill ? "SAFE SENSOR POLLER - CAN AUTO-STOP" : (v.ShiftedToIgpu ? "USER APP - BOUND TO INTEGRATED GPU" : "CRITICAL / PROTECTED - KEPT RUNNING"), Font = fB, ForeColor = v.CanAutoKill ? Color.FromArgb(85, 235, 155) : (v.ShiftedToIgpu ? Color.FromArgb(100, 210, 255) : Color.FromArgb(255, 195, 70)), Location = new Point(S(12), S(32)), Size = new Size(S(356), S(16)) });
            Controls.Add(new Label { Text = v.Summary, Font = fM, ForeColor = Color.FromArgb(205, 212, 220), Location = new Point(S(12), S(52)), Size = new Size(S(356), S(56)) });

            chkDontShow = new CheckBox { Text = v.CanAutoKill ? "Don't show again (Auto-stop poller)" : "Don't show again (Mute alert only)", Font = fC, ForeColor = Color.FromArgb(180, 190, 200), Location = new Point(S(12), S(112)), Size = new Size(S(356), S(22)) };
            Controls.Add(chkDontShow);

            Button btn1 = new Button { Text = v.CanAutoKill ? "Stop Poller" : "Re-Apply Eco", FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(0, 145, 110), ForeColor = Color.White, Font = fBtn, Location = new Point(S(12), S(140)), Size = new Size(S(172), S(30)) };
            btn1.FlatAppearance.BorderSize = 0; btn1.Click += delegate { if (callback != null) callback(v, true, chkDontShow.Checked); Close(); }; Controls.Add(btn1);

            Button btn2 = new Button { Text = "Ignore", FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(48, 52, 60), ForeColor = Color.White, Font = fC, Location = new Point(S(194), S(140)), Size = new Size(S(174), S(30)) };
            btn2.FlatAppearance.BorderSize = 0; btn2.Click += delegate { if (callback != null) callback(v, false, chkDontShow.Checked); Close(); }; Controls.Add(btn2);

            autoCloseTimer = new System.Windows.Forms.Timer { Interval = 22000 };
            autoCloseTimer.Tick += delegate { Close(); }; autoCloseTimer.Start();
        }

        protected override void OnFormClosing(FormClosingEventArgs e) { if (autoCloseTimer != null) { autoCloseTimer.Stop(); autoCloseTimer.Dispose(); autoCloseTimer = null; } base.OnFormClosing(e); }
        protected override void Dispose(bool disposing) { base.Dispose(disposing); if (disposing) { foreach (Font f in ownedFonts) f.Dispose(); ownedFonts.Clear(); } }
    }

    // =========================================================================
    // 5. SYSTEM CONTROLS WINDOW (Compact Popup + Edge-to-Edge Full Screen)
    // =========================================================================
    public class SystemControlsForm : Form
    {
        private System.Windows.Forms.Timer uiTimer;
        private PerformanceCounter cpuUtilCounter, cpuPerfCounter, acpiPowerCounter;
        private readonly List<Font> ownedFonts = new List<Font>();
        private volatile bool isSampling = false;
        private bool isExpandedMode = false, ignoreControlEvents = false;
        private float dpiScale = 1.0f;

        private SystemProfile profile;
        private Action<string> executeAction;
        private Action<int> setChargeLimitPreset;

        // Compact Popup Controls
        private Panel pnlCompact;
        private Label lblC_HwIdent, lblC_Compat, lblC_PowerMode, lblC_TotalWatts, lblC_Stats, lblC_Cpu, lblC_Gpu, lblC_DispRam, lblC_Bat;
        private SparklinePanel sparkCompact;
        private CheckBox chkCompactOpenFull;

        // Full-Screen Responsive Controls
        private Panel pnlFull, topBar, graphCard, cardPower, cardDisplay, cardBat, footerBar;
        private Label lblF_Title, lblF_Hardware, lblF_CompatPill, lblF_Clock, lblF_PowerBanner, lblF_StatsLine, lblF_LimitBadge, lblBrightVal, lblF_BatDetails, lblF_MinMemBadge;
        private Button btnToCompact, btnF_MinMem, btnF_Ai, btnF_Manual, btnF_DonateTop;
        private SpeedometerGauge gaugeWatts, gaugeCpu, gaugeGpu, gaugeRam;
        private SparklinePanel sparkFull;
        private Button btnF_EcoToggle, btnF_SleepGpu, btnF_Scan3Day, btnF_ResetLearned, btnF_ScreenOff, btnF_CustomLim, btnF_BatReport, btnF_TrimRamNow, btnF_FlushDns;
        private List<Button> limButtons = new List<Button>();
        private Label lblBoostTitle, lblHzTitle, lblFootCredit;
        private LinkLabel lnkFootDonate, lnkFootGithub, lnkFootBug;
        private ComboBox cmbBoost;
        private CheckBox chkF_AutoEco20, chkF_AutoHz, chkF_ChargeSound, chkF_OpenFullDefault;
        private TrackBar trkBrightness;
        private FlowLayoutPanel flowHzButtons;
        private int lastKnownHz = -1;
        private double sumWatts = 0, minWatts = 9999, maxWatts = 0;
        private int sampleCount = 0;

        private int S(int px) { return (int)Math.Round(px * dpiScale); }
        private Font MakeFont(string fam, float sz, FontStyle st) { Font f = new Font(fam, sz, st); ownedFonts.Add(f); return f; }

        public SystemControlsForm(SystemProfile sysProfile, Action<string> actionDispatcher, Action<int> chargePresetSetter)
        {
            profile = sysProfile; executeAction = actionDispatcher; setChargeLimitPreset = chargePresetSetter;
            using (Graphics g = CreateGraphics()) dpiScale = Math.Max(1.0f, g.DpiX / 96.0f);

            Text = "System Controls v" + Program.AppVersion;
            BackColor = Color.FromArgb(16, 19, 24); ForeColor = Color.White; KeyPreview = true; StartPosition = FormStartPosition.CenterScreen;
            KeyDown += delegate (object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.F11 || (e.KeyCode == Keys.Escape && isExpandedMode)) SwitchViewMode(!isExpandedMode);
                else if (e.KeyCode == Keys.F1 && executeAction != null) executeAction("OPEN_MANUAL");
                else if (e.KeyCode == Keys.F5 && executeAction != null) executeAction("OPTIMIZE_RAM_NOW");
            };

            Resize += delegate { if (isExpandedMode) LayoutFullScreenControls(); };

            try { cpuUtilCounter = new PerformanceCounter("Processor Information", "% Processor Utility", "_Total", true); cpuUtilCounter.NextValue(); } catch { }
            try { cpuPerfCounter = new PerformanceCounter("Processor Information", "% Processor Performance", "_Total", true); cpuPerfCounter.NextValue(); } catch { }
            try { if (PerformanceCounterCategory.Exists("Power Meter")) { acpiPowerCounter = new PerformanceCounter("Power Meter", "Power", "_Total", true); acpiPowerCounter.NextValue(); } } catch { }

            BuildCompactPopupView();
            BuildFullAdrenalinView();

            uiTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            uiTimer.Tick += delegate { TriggerAsyncRefresh(); };
            uiTimer.Start();
            TriggerAsyncRefresh();
        }

        private void BuildCompactPopupView()
        {
            pnlCompact = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(22, 25, 30) };
            Controls.Add(pnlCompact);

            lblC_HwIdent = new Label
            {
                Text = NativeHardware.CpuName + "  |  " + NativeHardware.AllGpusDisplaySummary,
                Font = MakeFont("Segoe UI", 7.9f, FontStyle.Regular), ForeColor = Color.FromArgb(160, 174, 190),
                Location = new Point(S(14), S(8)), Size = new Size(S(432), S(16))
            };
            pnlCompact.Controls.Add(lblC_HwIdent);

            lblC_Compat = new Label
            {
                Text = NativeHardware.CompatBadgeText,
                Font = MakeFont("Segoe UI", 7.9f, FontStyle.Bold),
                ForeColor = NativeHardware.IsFullAmdReady ? Color.FromArgb(0, 230, 145) : Color.FromArgb(255, 195, 70),
                Cursor = Cursors.Hand,
                Location = new Point(S(14), S(25)), Size = new Size(S(432), S(16))
            };
            lblC_Compat.Click += delegate { if (executeAction != null) executeAction("SHOW_COMPAT_INFO"); };
            pnlCompact.Controls.Add(lblC_Compat);

            lblC_PowerMode = new Label { Text = "Power Source: Reading...", Font = MakeFont("Segoe UI", 8.9f, FontStyle.Bold), ForeColor = Color.FromArgb(100, 210, 255), Location = new Point(S(14), S(45)), Size = new Size(S(432), S(19)) };
            pnlCompact.Controls.Add(lblC_PowerMode);

            lblC_TotalWatts = new Label { Text = "--.- W", Font = MakeFont("Segoe UI", 19.0f, FontStyle.Bold), ForeColor = Color.FromArgb(0, 235, 150), Location = new Point(S(14), S(65)), Size = new Size(S(432), S(35)) };
            pnlCompact.Controls.Add(lblC_TotalWatts);

            lblC_Stats = new Label { Text = "Avg: -- W   |   Min: -- W   |   Max: -- W", Font = MakeFont("Segoe UI", 8.2f, FontStyle.Regular), ForeColor = Color.FromArgb(165, 175, 188), Location = new Point(S(14), S(101)), Size = new Size(S(432), S(17)) };
            pnlCompact.Controls.Add(lblC_Stats);

            sparkCompact = new SparklinePanel { Location = new Point(S(14), S(122)), Size = new Size(S(432), S(70)) };
            pnlCompact.Controls.Add(sparkCompact);

            lblC_Cpu = new Label { Text = "CPU Package: --", Font = MakeFont("Segoe UI", 8.9f, FontStyle.Regular), ForeColor = Color.White, Location = new Point(S(14), S(200)), Size = new Size(S(432), S(20)) };
            pnlCompact.Controls.Add(lblC_Cpu);

            lblC_Gpu = new Label { Text = "GPU State: --", Font = MakeFont("Segoe UI", 8.9f, FontStyle.Bold), ForeColor = Color.FromArgb(255, 220, 100), Location = new Point(S(14), S(223)), Size = new Size(S(432), S(20)) };
            pnlCompact.Controls.Add(lblC_Gpu);

            lblC_DispRam = new Label { Text = "Display & RAM: --", Font = MakeFont("Segoe UI", 8.7f, FontStyle.Regular), ForeColor = Color.FromArgb(205, 212, 220), Location = new Point(S(14), S(246)), Size = new Size(S(432), S(20)) };
            pnlCompact.Controls.Add(lblC_DispRam);

            lblC_Bat = new Label { Text = "Battery: --", Font = MakeFont("Segoe UI", 8.5f, FontStyle.Regular), ForeColor = Color.FromArgb(180, 220, 200), Location = new Point(S(14), S(270)), Size = new Size(S(432), S(36)) };
            pnlCompact.Controls.Add(lblC_Bat);

            Button btnExpand = new Button { Text = "Full Screen Controls", FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(0, 135, 195), ForeColor = Color.White, Font = MakeFont("Segoe UI", 8.3f, FontStyle.Bold), Location = new Point(S(14), S(314)), Size = new Size(S(140), S(33)) };
            btnExpand.FlatAppearance.BorderSize = 0; btnExpand.Click += delegate { SwitchViewMode(true); }; pnlCompact.Controls.Add(btnExpand);

            Button btnMinMemQuick = new Button { Text = "MinMem RAM", FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(215, 130, 25), ForeColor = Color.White, Font = MakeFont("Segoe UI", 8.3f, FontStyle.Bold), Location = new Point(S(160), S(314)), Size = new Size(S(138), S(33)) };
            btnMinMemQuick.FlatAppearance.BorderSize = 0; btnMinMemQuick.Click += delegate { if (executeAction != null) executeAction("OPEN_MINMEM"); }; pnlCompact.Controls.Add(btnMinMemQuick);

            Button btnEcoQuick = new Button { Text = "Toggle Eco Mode", FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(0, 145, 110), ForeColor = Color.White, Font = MakeFont("Segoe UI", 8.3f, FontStyle.Bold), Location = new Point(S(304), S(314)), Size = new Size(S(142), S(33)) };
            btnEcoQuick.FlatAppearance.BorderSize = 0; btnEcoQuick.Click += delegate { if (executeAction != null) executeAction(profile.PowerSaverActive ? "DISABLE_ECO" : "ENABLE_ECO"); }; pnlCompact.Controls.Add(btnEcoQuick);

            chkCompactOpenFull = new CheckBox { Text = "Always open Live Stats in Full-Screen / Windowed mode", Font = MakeFont("Segoe UI", 8.1f, FontStyle.Regular), ForeColor = Color.FromArgb(165, 178, 192), Checked = profile.LiveStatsWindowedDefault, Location = new Point(S(14), S(354)), Size = new Size(S(432), S(21)) };
            chkCompactOpenFull.CheckedChanged += delegate { if (!ignoreControlEvents) { profile.LiveStatsWindowedDefault = chkCompactOpenFull.Checked; profile.Save(); } };
            pnlCompact.Controls.Add(chkCompactOpenFull);

            // Bottom Creator Credit & Support Strip (Compact View)
            Panel cFooter = new Panel { Location = new Point(0, S(382)), Size = new Size(S(460), S(28)), BackColor = Color.FromArgb(15, 18, 22) };
            pnlCompact.Controls.Add(cFooter);

            cFooter.Controls.Add(new Label
            {
                Text = "Made with ♥ by " + Program.CreatorHandle,
                Font = MakeFont("Segoe UI", 8.0f, FontStyle.Regular), ForeColor = Color.FromArgb(145, 158, 172),
                Location = new Point(S(14), S(6)), Size = new Size(S(200), S(18))
            });

            LinkLabel lnkCDonate = new LinkLabel
            {
                Text = "Support / Donate", Font = MakeFont("Segoe UI", 8.0f, FontStyle.Bold),
                LinkColor = Color.FromArgb(245, 175, 55), ActiveLinkColor = Color.White,
                Location = new Point(S(266), S(6)), Size = new Size(S(105), S(18)), TextAlign = ContentAlignment.TopRight
            };
            lnkCDonate.LinkClicked += delegate { if (executeAction != null) executeAction("OPEN_SUPPORT"); };
            cFooter.Controls.Add(lnkCDonate);

            LinkLabel lnkCGit = new LinkLabel
            {
                Text = "GitHub", Font = MakeFont("Segoe UI", 8.0f, FontStyle.Bold),
                LinkColor = Color.FromArgb(100, 210, 255), ActiveLinkColor = Color.White,
                Location = new Point(S(382), S(6)), Size = new Size(S(64), S(18)), TextAlign = ContentAlignment.TopRight
            };
            lnkCGit.LinkClicked += delegate { Program.OpenUrlSafe(Program.GitHubProfileUrl); };
            cFooter.Controls.Add(lnkCGit);
        }

        private void BuildFullAdrenalinView()
        {
            pnlFull = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(16, 19, 24), Visible = false };
            Controls.Add(pnlFull);

            topBar = new Panel { BackColor = Color.FromArgb(24, 28, 35) };
            pnlFull.Controls.Add(topBar);
            lblF_Title = new Label { Text = "SYSTEM CONTROLS v" + Program.AppVersion + "  //  PERFORMANCE & POWER CENTER", Font = MakeFont("Segoe UI", 11.5f, FontStyle.Bold), ForeColor = Color.FromArgb(0, 235, 155) };
            lblF_Hardware = new Label { Text = NativeHardware.CpuName + "   |   " + NativeHardware.AllGpusDisplaySummary, Font = MakeFont("Segoe UI", 8.3f, FontStyle.Regular), ForeColor = Color.FromArgb(165, 178, 192) };
            lblF_CompatPill = new Label
            {
                Text = NativeHardware.CompatBadgeText,
                Font = MakeFont("Segoe UI", 8.1f, FontStyle.Bold),
                ForeColor = NativeHardware.IsFullAmdReady ? Color.FromArgb(0, 230, 145) : Color.FromArgb(255, 195, 70),
                Cursor = Cursors.Hand,
                TextAlign = ContentAlignment.MiddleRight
            };
            lblF_CompatPill.Click += delegate { if (executeAction != null) executeAction("SHOW_COMPAT_INFO"); };

            lblF_Clock = new Label { Text = "--:--", Font = MakeFont("Segoe UI", 9.0f, FontStyle.Bold), ForeColor = Color.FromArgb(120, 215, 255), TextAlign = ContentAlignment.MiddleRight };
            topBar.Controls.Add(lblF_Title); topBar.Controls.Add(lblF_Hardware); topBar.Controls.Add(lblF_CompatPill); topBar.Controls.Add(lblF_Clock);

            btnToCompact = new Button { Text = "Exit Full Screen (Esc)", FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(46, 52, 62), ForeColor = Color.White, Font = MakeFont("Segoe UI", 8.2f, FontStyle.Bold) };
            btnToCompact.FlatAppearance.BorderSize = 0; btnToCompact.Click += delegate { SwitchViewMode(false); }; topBar.Controls.Add(btnToCompact);

            btnF_MinMem = new Button { Text = "MinMem RAM", FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(215, 130, 25), ForeColor = Color.White, Font = MakeFont("Segoe UI", 8.2f, FontStyle.Bold) };
            btnF_MinMem.FlatAppearance.BorderSize = 0; btnF_MinMem.Click += delegate { if (executeAction != null) executeAction("OPEN_MINMEM"); }; topBar.Controls.Add(btnF_MinMem);

            btnF_Ai = new Button { Text = "AI Guide", FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(0, 135, 185), ForeColor = Color.White, Font = MakeFont("Segoe UI", 8.2f, FontStyle.Bold) };
            btnF_Ai.FlatAppearance.BorderSize = 0; btnF_Ai.Click += delegate { if (executeAction != null) executeAction("OPEN_AI"); }; topBar.Controls.Add(btnF_Ai);

            btnF_Manual = new Button { Text = "Manual", FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(46, 52, 62), ForeColor = Color.White, Font = MakeFont("Segoe UI", 8.2f, FontStyle.Bold) };
            btnF_Manual.FlatAppearance.BorderSize = 0; btnF_Manual.Click += delegate { if (executeAction != null) executeAction("OPEN_MANUAL"); }; topBar.Controls.Add(btnF_Manual);

            btnF_DonateTop = new Button { Text = "Support / Donate", FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(145, 75, 185), ForeColor = Color.White, Font = MakeFont("Segoe UI", 8.2f, FontStyle.Bold) };
            btnF_DonateTop.FlatAppearance.BorderSize = 0; btnF_DonateTop.Click += delegate { if (executeAction != null) executeAction("OPEN_SUPPORT"); }; topBar.Controls.Add(btnF_DonateTop);

            gaugeWatts = new SpeedometerGauge { Title = "TOTAL SYSTEM POWER" };
            gaugeCpu = new SpeedometerGauge { Title = NativeHardware.IsAmdCpu ? "RYZEN CPU CLOCK & LOAD" : "CPU CLOCK & LOAD" };
            gaugeGpu = new SpeedometerGauge { Title = NativeHardware.HasAmdDiscreteGpu ? "RADEON dGPU STATE" : "GRAPHICS ADAPTER" };
            gaugeRam = new SpeedometerGauge { Title = "SYSTEM MEMORY (MINMEM)" };
            pnlFull.Controls.Add(gaugeWatts); pnlFull.Controls.Add(gaugeCpu); pnlFull.Controls.Add(gaugeGpu); pnlFull.Controls.Add(gaugeRam);

            graphCard = new Panel { BackColor = Color.FromArgb(24, 28, 35) };
            pnlFull.Controls.Add(graphCard);
            lblF_PowerBanner = new Label { Text = "Live Power Telemetry", Font = MakeFont("Segoe UI", 9.3f, FontStyle.Bold), ForeColor = Color.FromArgb(100, 215, 255) };
            lblF_StatsLine = new Label { Text = "Session Avg: -- W  |  Min: -- W  |  Max: -- W", Font = MakeFont("Segoe UI", 8.7f, FontStyle.Regular), ForeColor = Color.FromArgb(185, 195, 208), TextAlign = ContentAlignment.TopRight };
            sparkFull = new SparklinePanel();
            graphCard.Controls.Add(lblF_PowerBanner); graphCard.Controls.Add(lblF_StatsLine); graphCard.Controls.Add(sparkFull);

            // Card 1: Power & GPU Controls (Grey out unsupported features if hardware requirements are not met)
            cardPower = new Panel { BackColor = Color.FromArgb(24, 28, 35) };
            pnlFull.Controls.Add(cardPower);
            cardPower.Controls.Add(new Label { Text = "POWER & GPU CONTROLS", Font = MakeFont("Segoe UI", 9.1f, FontStyle.Bold), ForeColor = Color.FromArgb(0, 230, 145), Location = new Point(S(14), S(10)), Size = new Size(S(280), S(20)) });

            btnF_EcoToggle = new Button { Text = "Turn Power Saver ON", FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(0, 145, 110), ForeColor = Color.White, Font = MakeFont("Segoe UI", 9.1f, FontStyle.Bold) };
            btnF_EcoToggle.FlatAppearance.BorderSize = 0; btnF_EcoToggle.Click += delegate { if (executeAction != null) executeAction(profile.PowerSaverActive ? "DISABLE_ECO" : "ENABLE_ECO"); }; cardPower.Controls.Add(btnF_EcoToggle);

            btnF_SleepGpu = new Button
            {
                Text = NativeHardware.HasAmdDiscreteGpu ? "Clean dGPU Pollers & Enforce Eco" : "Clean dGPU Pollers (AMD dGPU Only)",
                FlatStyle = FlatStyle.Flat,
                BackColor = NativeHardware.HasAmdDiscreteGpu ? Color.FromArgb(44, 52, 64) : Color.FromArgb(32, 35, 40),
                ForeColor = NativeHardware.HasAmdDiscreteGpu ? Color.White : Color.FromArgb(105, 112, 122),
                Enabled = NativeHardware.HasAmdDiscreteGpu,
                Font = MakeFont("Segoe UI", 8.5f, FontStyle.Bold)
            };
            btnF_SleepGpu.FlatAppearance.BorderSize = 0; btnF_SleepGpu.Click += delegate { if (executeAction != null) executeAction("FORCE_D3COLD"); }; cardPower.Controls.Add(btnF_SleepGpu);

            lblBoostTitle = new Label
            {
                Text = NativeHardware.IsAmdCpu ? "Eco CPU Boost:" : "CPU Boost (AMD Only):",
                Font = MakeFont("Segoe UI", 8.4f, FontStyle.Regular),
                ForeColor = NativeHardware.IsAmdCpu ? Color.FromArgb(190, 200, 212) : Color.FromArgb(105, 112, 122)
            };
            cardPower.Controls.Add(lblBoostTitle);

            cmbBoost = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = Color.FromArgb(36, 42, 52),
                ForeColor = Color.White,
                Enabled = NativeHardware.IsAmdCpu,
                Font = MakeFont("Segoe UI", 8.3f, FontStyle.Regular)
            };
            cmbBoost.Items.AddRange(new object[] { "Disabled (Coolest)", "Efficient Enabled", "Aggressive (Full)" });
            cmbBoost.SelectedIndex = (profile.EcoCpuBoostMode == 4) ? 1 : (profile.EcoCpuBoostMode == 2 ? 2 : 0);
            cmbBoost.SelectedIndexChanged += delegate { if (!ignoreControlEvents) { profile.EcoCpuBoostMode = (cmbBoost.SelectedIndex == 1) ? 4 : (cmbBoost.SelectedIndex == 2 ? 2 : 0); profile.Save(); if (profile.PowerSaverActive && executeAction != null) executeAction("REAPPLY_CLAMPS"); } };
            cardPower.Controls.Add(cmbBoost);

            chkF_AutoEco20 = new CheckBox { Text = "Auto Eco Mode at 20% Battery", Font = MakeFont("Segoe UI", 8.3f, FontStyle.Regular), ForeColor = Color.FromArgb(205, 214, 224), Checked = profile.AutoEcoAt20Percent };
            chkF_AutoEco20.CheckedChanged += delegate { if (!ignoreControlEvents) { profile.AutoEcoAt20Percent = chkF_AutoEco20.Checked; profile.Save(); } }; cardPower.Controls.Add(chkF_AutoEco20);

            chkF_OpenFullDefault = new CheckBox { Text = "Always open Live Stats in Full-Screen mode", Font = MakeFont("Segoe UI", 8.3f, FontStyle.Regular), ForeColor = Color.FromArgb(130, 215, 255), Checked = profile.LiveStatsWindowedDefault };
            chkF_OpenFullDefault.CheckedChanged += delegate { if (!ignoreControlEvents) { profile.LiveStatsWindowedDefault = chkF_OpenFullDefault.Checked; profile.Save(); } }; cardPower.Controls.Add(chkF_OpenFullDefault);

            btnF_Scan3Day = new Button
            {
                Text = "Run 3-Day Safe Scan", FlatStyle = FlatStyle.Flat,
                BackColor = NativeHardware.HasAmdDiscreteGpu ? Color.FromArgb(38, 44, 54) : Color.FromArgb(30, 33, 38),
                ForeColor = NativeHardware.HasAmdDiscreteGpu ? Color.FromArgb(190, 210, 225) : Color.FromArgb(100, 108, 118),
                Enabled = NativeHardware.HasAmdDiscreteGpu,
                Font = MakeFont("Segoe UI", 8.1f, FontStyle.Bold)
            };
            btnF_Scan3Day.FlatAppearance.BorderSize = 0; btnF_Scan3Day.Click += delegate { if (executeAction != null) executeAction("RUN_3DAY_SCAN"); }; cardPower.Controls.Add(btnF_Scan3Day);

            btnF_ResetLearned = new Button
            {
                Text = "Reset Learned List", FlatStyle = FlatStyle.Flat,
                BackColor = NativeHardware.HasAmdDiscreteGpu ? Color.FromArgb(38, 44, 54) : Color.FromArgb(30, 33, 38),
                ForeColor = NativeHardware.HasAmdDiscreteGpu ? Color.FromArgb(190, 210, 225) : Color.FromArgb(100, 108, 118),
                Enabled = NativeHardware.HasAmdDiscreteGpu,
                Font = MakeFont("Segoe UI", 8.1f, FontStyle.Bold)
            };
            btnF_ResetLearned.FlatAppearance.BorderSize = 0; btnF_ResetLearned.Click += delegate { if (executeAction != null) executeAction("RESET_LEARNED"); }; cardPower.Controls.Add(btnF_ResetLearned);

            // Card 2: Display, Memory & Quick Utilities
            cardDisplay = new Panel { BackColor = Color.FromArgb(24, 28, 35) };
            pnlFull.Controls.Add(cardDisplay);
            cardDisplay.Controls.Add(new Label { Text = "DISPLAY, MEMORY & QUICK TOOLS", Font = MakeFont("Segoe UI", 9.1f, FontStyle.Bold), ForeColor = Color.FromArgb(0, 230, 145), Location = new Point(S(14), S(10)), Size = new Size(S(290), S(20)) });
            lblHzTitle = new Label { Text = "Supported Panel Refresh Rates:", Font = MakeFont("Segoe UI", 8.3f, FontStyle.Regular), ForeColor = Color.FromArgb(185, 195, 208) };
            cardDisplay.Controls.Add(lblHzTitle);
            flowHzButtons = new FlowLayoutPanel { BackColor = Color.Transparent, WrapContents = false };
            cardDisplay.Controls.Add(flowHzButtons);

            chkF_AutoHz = new CheckBox { Text = "Auto-Switch Hz on AC / Battery", Font = MakeFont("Segoe UI", 8.3f, FontStyle.Regular), ForeColor = Color.FromArgb(205, 214, 224), Checked = profile.AutoSwitchHz };
            chkF_AutoHz.CheckedChanged += delegate { if (!ignoreControlEvents) { profile.AutoSwitchHz = chkF_AutoHz.Checked; profile.Save(); } }; cardDisplay.Controls.Add(chkF_AutoHz);

            lblBrightVal = new Label { Text = "Screen Brightness: --%", Font = MakeFont("Segoe UI", 8.4f, FontStyle.Bold), ForeColor = Color.White };
            cardDisplay.Controls.Add(lblBrightVal);

            trkBrightness = new TrackBar { Minimum = 10, Maximum = 100, TickFrequency = 10, Value = 50 };
            trkBrightness.Scroll += delegate { lblBrightVal.Text = "Screen Brightness: " + trkBrightness.Value + "%"; NativeHardware.SetBrightness(trkBrightness.Value); }; cardDisplay.Controls.Add(trkBrightness);

            btnF_TrimRamNow = new Button { Text = "MinMem Trim RAM (F5)", FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(215, 130, 25), ForeColor = Color.White, Font = MakeFont("Segoe UI", 8.2f, FontStyle.Bold) };
            btnF_TrimRamNow.FlatAppearance.BorderSize = 0; btnF_TrimRamNow.Click += delegate { if (executeAction != null) executeAction("OPTIMIZE_RAM_NOW"); }; cardDisplay.Controls.Add(btnF_TrimRamNow);

            btnF_FlushDns = new Button { Text = "Flush DNS Cache", FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(46, 54, 66), ForeColor = Color.White, Font = MakeFont("Segoe UI", 8.2f, FontStyle.Bold) };
            btnF_FlushDns.FlatAppearance.BorderSize = 0; btnF_FlushDns.Click += delegate { if (executeAction != null) executeAction("FLUSH_DNS"); }; cardDisplay.Controls.Add(btnF_FlushDns);

            btnF_ScreenOff = new Button { Text = "Turn Screen Off Now", FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(52, 62, 78), ForeColor = Color.White, Font = MakeFont("Segoe UI", 8.4f, FontStyle.Bold) };
            btnF_ScreenOff.FlatAppearance.BorderSize = 0; btnF_ScreenOff.Click += delegate { NativeHardware.TurnOffDisplayNow(); }; cardDisplay.Controls.Add(btnF_ScreenOff);

            // Card 3: Battery Health & Charging Limit
            cardBat = new Panel { BackColor = Color.FromArgb(24, 28, 35) };
            pnlFull.Controls.Add(cardBat);
            cardBat.Controls.Add(new Label { Text = "BATTERY HEALTH & CHARGING LIMIT", Font = MakeFont("Segoe UI", 9.1f, FontStyle.Bold), ForeColor = Color.FromArgb(0, 230, 145), Location = new Point(S(14), S(10)), Size = new Size(S(290), S(20)) });

            lblF_BatDetails = new Label { Text = "Reading battery telemetry...", Font = MakeFont("Consolas", 8.3f, FontStyle.Regular), ForeColor = Color.FromArgb(215, 222, 230) };
            cardBat.Controls.Add(lblF_BatDetails);

            lblF_LimitBadge = new Label { Text = "Charging Limit & Alarm: OFF", Font = MakeFont("Segoe UI", 8.4f, FontStyle.Bold), ForeColor = Color.FromArgb(120, 215, 255) };
            cardBat.Controls.Add(lblF_LimitBadge);

            int[] limVals = new int[] { 0, 70, 80, 90 };
            string[] limLabels = new string[] { "Off", "70%", "80%", "90%" };
            for (int i = 0; i < limVals.Length; i++)
            {
                int v = limVals[i];
                Button lb = new Button { Text = limLabels[i], FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(42, 48, 58), ForeColor = Color.White, Font = MakeFont("Segoe UI", 8.0f, FontStyle.Bold) };
                lb.FlatAppearance.BorderSize = 0; lb.Click += delegate { if (setChargeLimitPreset != null) setChargeLimitPreset(v); }; cardBat.Controls.Add(lb);
                limButtons.Add(lb);
            }

            btnF_CustomLim = new Button { Text = "Custom", FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(0, 145, 110), ForeColor = Color.White, Font = MakeFont("Segoe UI", 8.0f, FontStyle.Bold) };
            btnF_CustomLim.FlatAppearance.BorderSize = 0; btnF_CustomLim.Click += delegate { if (executeAction != null) executeAction("OPEN_CHARGE_LIMIT"); }; cardBat.Controls.Add(btnF_CustomLim);

            chkF_ChargeSound = new CheckBox { Text = "Play audible chime at limit", Font = MakeFont("Segoe UI", 8.2f, FontStyle.Regular), ForeColor = Color.FromArgb(195, 205, 215), Checked = profile.ChargeAlarmSound };
            chkF_ChargeSound.CheckedChanged += delegate { if (!ignoreControlEvents) { profile.ChargeAlarmSound = chkF_ChargeSound.Checked; profile.Save(); } }; cardBat.Controls.Add(chkF_ChargeSound);

            lblF_MinMemBadge = new Label { Text = "MinMem Freed: 0.0 MB", Font = MakeFont("Segoe UI", 8.1f, FontStyle.Bold), ForeColor = Color.FromArgb(245, 175, 55) };
            cardBat.Controls.Add(lblF_MinMemBadge);

            btnF_BatReport = new Button { Text = "Battery Health & Windows Report", FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(0, 125, 180), ForeColor = Color.White, Font = MakeFont("Segoe UI", 8.3f, FontStyle.Bold) };
            btnF_BatReport.FlatAppearance.BorderSize = 0; btnF_BatReport.Click += delegate { if (executeAction != null) executeAction("OPEN_BATTERY_HEALTH"); }; cardBat.Controls.Add(btnF_BatReport);

            // Bottom Full-Screen Footer Bar ("Made with ♥ by zed-py", Donate, GitHub, Report Bug)
            footerBar = new Panel { BackColor = Color.FromArgb(12, 14, 18) };
            pnlFull.Controls.Add(footerBar);

            lblFootCredit = new Label
            {
                Text = "Made with ♥ by " + Program.CreatorHandle + "   •   System Controls v" + Program.AppVersion,
                Font = MakeFont("Segoe UI", 8.4f, FontStyle.Regular),
                ForeColor = Color.FromArgb(155, 168, 184)
            };
            footerBar.Controls.Add(lblFootCredit);

            lnkFootDonate = new LinkLabel
            {
                Text = "Donate (Patreon • UPI • Buy Me a Coffee)",
                Font = MakeFont("Segoe UI", 8.4f, FontStyle.Bold),
                LinkColor = Color.FromArgb(245, 175, 55), ActiveLinkColor = Color.White,
                TextAlign = ContentAlignment.MiddleRight
            };
            lnkFootDonate.LinkClicked += delegate { if (executeAction != null) executeAction("OPEN_SUPPORT"); };
            footerBar.Controls.Add(lnkFootDonate);

            lnkFootGithub = new LinkLabel
            {
                Text = "GitHub (@" + Program.CreatorHandle + ")",
                Font = MakeFont("Segoe UI", 8.4f, FontStyle.Bold),
                LinkColor = Color.FromArgb(100, 210, 255), ActiveLinkColor = Color.White,
                TextAlign = ContentAlignment.MiddleRight
            };
            lnkFootGithub.LinkClicked += delegate { Program.OpenUrlSafe(Program.GitHubProfileUrl); };
            footerBar.Controls.Add(lnkFootGithub);

            lnkFootBug = new LinkLabel
            {
                Text = "Report a Bug",
                Font = MakeFont("Segoe UI", 8.4f, FontStyle.Regular),
                LinkColor = Color.FromArgb(175, 185, 198), ActiveLinkColor = Color.White,
                TextAlign = ContentAlignment.MiddleRight
            };
            lnkFootBug.LinkClicked += delegate { if (executeAction != null) executeAction("OPEN_BUG"); };
            footerBar.Controls.Add(lnkFootBug);
        }

        private void LayoutFullScreenControls()
        {
            int W = pnlFull.ClientSize.Width;
            int H = pnlFull.ClientSize.Height;
            if (W < 600 || H < 450) return;

            int pad = S(16);
            int gap = S(12);
            int innerW = W - (pad * 2);
            int footH = S(30);

            // 1. Top Header Bar
            int topH = S(52);
            topBar.SetBounds(pad, S(10), innerW, topH);
            lblF_Title.SetBounds(S(14), S(5), S(560), S(22));
            lblF_Hardware.SetBounds(S(14), S(28), S(560), S(18));

            int rx = innerW - S(12);
            int btnH = S(30);
            int by = (topH - btnH) / 2;

            btnF_DonateTop.SetBounds(rx - S(126), by, S(126), btnH); rx -= S(134);
            btnF_Manual.SetBounds(rx - S(72), by, S(72), btnH); rx -= S(80);
            btnF_Ai.SetBounds(rx - S(76), by, S(76), btnH); rx -= S(84);
            btnF_MinMem.SetBounds(rx - S(102), by, S(102), btnH); rx -= S(110);
            btnToCompact.SetBounds(rx - S(146), by, S(146), btnH); rx -= S(154);
            lblF_Clock.SetBounds(Math.Max(S(560), rx - S(105)), by, S(105), btnH);
            lblF_CompatPill.SetBounds(Math.Max(S(500), rx - S(340)), by, S(230), btnH);

            // 2. Speedometer Row
            int gaugeY = topBar.Bottom + gap;
            int gaugeW = (innerW - (gap * 3)) / 4;
            int gaugeH = Math.Max(S(150), (int)((H - footH) * 0.25));
            gaugeWatts.SetBounds(pad, gaugeY, gaugeW, gaugeH);
            gaugeCpu.SetBounds(pad + (gaugeW + gap), gaugeY, gaugeW, gaugeH);
            gaugeGpu.SetBounds(pad + (gaugeW + gap) * 2, gaugeY, gaugeW, gaugeH);
            gaugeRam.SetBounds(pad + (gaugeW + gap) * 3, gaugeY, gaugeW, gaugeH);

            // 3. Live 60s Power Graph Row
            int graphY = gaugeY + gaugeH + gap;
            int graphH = Math.Max(S(110), (int)((H - footH) * 0.20));
            graphCard.SetBounds(pad, graphY, innerW, graphH);
            lblF_PowerBanner.SetBounds(S(14), S(5), innerW / 2, S(20));
            lblF_StatsLine.SetBounds(innerW / 2, S(6), (innerW / 2) - S(14), S(20));
            sparkFull.SetBounds(S(14), S(28), innerW - S(28), graphH - S(38));

            // 4. Bottom 3 Control Columns
            int colY = graphY + graphH + gap;
            int colW = (innerW - (gap * 2)) / 3;
            int colH = Math.Max(S(240), H - colY - footH - S(10));
            int cInner = colW - S(28);

            cardPower.SetBounds(pad, colY, colW, colH);
            cardDisplay.SetBounds(pad + colW + gap, colY, colW, colH);
            cardBat.SetBounds(pad + (colW + gap) * 2, colY, colW, colH);

            // Card 1
            btnF_EcoToggle.SetBounds(S(14), S(34), cInner, S(35));
            btnF_SleepGpu.SetBounds(S(14), S(76), cInner, S(31));
            lblBoostTitle.SetBounds(S(14), S(116), S(125), S(22));
            cmbBoost.SetBounds(S(142), S(113), cInner - S(128), S(26));
            chkF_AutoEco20.SetBounds(S(14), S(146), cInner, S(22));
            chkF_OpenFullDefault.SetBounds(S(14), S(171), cInner, S(22));
            int halfW = (cInner - S(8)) / 2;
            btnF_Scan3Day.SetBounds(S(14), colH - S(42), halfW, S(31));
            btnF_ResetLearned.SetBounds(S(14) + halfW + S(8), colH - S(42), halfW, S(31));

            // Card 2
            lblHzTitle.SetBounds(S(14), S(34), cInner, S(18));
            flowHzButtons.SetBounds(S(14), S(55), cInner, S(34));
            RebuildHzButtons(NativeHardware.GetRefreshRate(), cInner);
            chkF_AutoHz.SetBounds(S(14), S(94), cInner, S(22));
            lblBrightVal.SetBounds(S(14), S(120), cInner, S(18));
            trkBrightness.SetBounds(S(12), S(140), cInner + S(4), S(38));
            btnF_TrimRamNow.SetBounds(S(14), colH - S(80), halfW, S(31));
            btnF_FlushDns.SetBounds(S(14) + halfW + S(8), colH - S(80), halfW, S(31));
            btnF_ScreenOff.SetBounds(S(14), colH - S(42), cInner, S(31));

            // Card 3
            lblF_BatDetails.SetBounds(S(14), S(34), cInner, S(84));
            lblF_LimitBadge.SetBounds(S(14), S(121), cInner, S(18));
            int slotW = (cInner - S(24)) / 5;
            for (int i = 0; i < limButtons.Count; i++)
                limButtons[i].SetBounds(S(14) + i * (slotW + S(6)), S(142), slotW, S(27));
            btnF_CustomLim.SetBounds(S(14) + 4 * (slotW + S(6)), S(142), cInner - 4 * (slotW + S(6)), S(27));
            chkF_ChargeSound.SetBounds(S(14), S(174), cInner, S(20));
            lblF_MinMemBadge.SetBounds(S(14), S(196), cInner, S(18));
            btnF_BatReport.SetBounds(S(14), colH - S(42), cInner, S(31));

            // 5. Bottom Footer Strip
            footerBar.SetBounds(0, H - footH, W, footH);
            lblFootCredit.SetBounds(pad, S(5), S(440), S(20));

            int frx = W - pad;
            lnkFootBug.SetBounds(frx - S(95), S(5), S(95), S(20)); frx -= S(105);
            lnkFootGithub.SetBounds(frx - S(140), S(5), S(140), S(20)); frx -= S(150);
            lnkFootDonate.SetBounds(frx - S(275), S(5), S(275), S(20));
        }

        private void RebuildHzButtons(int activeHz, int containerW)
        {
            lastKnownHz = activeHz;
            flowHzButtons.Controls.Clear();
            List<int> rates = NativeHardware.RefreshSupportedRates();
            int count = Math.Max(1, rates.Count);
            int btnW = Math.Max(S(58), (containerW - ((count - 1) * S(8))) / count);
            foreach (int rate in rates)
            {
                int r = rate;
                Button b = new Button { Text = r + " Hz", FlatStyle = FlatStyle.Flat, BackColor = (r == activeHz) ? Color.FromArgb(0, 145, 110) : Color.FromArgb(42, 48, 58), ForeColor = Color.White, Font = MakeFont("Segoe UI", 8.4f, FontStyle.Bold), Size = new Size(btnW, S(30)), Margin = new Padding(0, 0, S(8), 0) };
                b.FlatAppearance.BorderSize = 0; b.Click += delegate { NativeHardware.SetRefreshRate(r); RebuildHzButtons(r, flowHzButtons.Width); }; flowHzButtons.Controls.Add(b);
            }
        }

        public void SwitchViewMode(bool expandedFull)
        {
            isExpandedMode = expandedFull;
            ignoreControlEvents = true;
            chkCompactOpenFull.Checked = profile.LiveStatsWindowedDefault;
            chkF_OpenFullDefault.Checked = profile.LiveStatsWindowedDefault;
            ignoreControlEvents = false;

            if (isExpandedMode)
            {
                pnlCompact.Visible = false;
                pnlFull.Visible = true;
                WindowState = FormWindowState.Normal;
                FormBorderStyle = FormBorderStyle.None;
                Rectangle wa = Screen.FromControl(this).WorkingArea;
                Bounds = wa;
                LayoutFullScreenControls();
            }
            else
            {
                WindowState = FormWindowState.Normal;
                FormBorderStyle = FormBorderStyle.FixedSingle;
                MaximizeBox = false;
                pnlFull.Visible = false;
                pnlCompact.Visible = true;
                ClientSize = new Size(S(460), S(412));
                CenterToScreen();
            }
        }

        private void TriggerAsyncRefresh()
        {
            if (isSampling || IsDisposed) return;
            isSampling = true;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    MinMemSnapshot mem = MinMemEngine.GetSnapshot();
                    LiveTelemetry t = new LiveTelemetry
                    {
                        Battery = NativeHardware.GetBatterySnapshot(),
                        GpuPowerState = NativeHardware.GetDiscreteGpuPowerState(),
                        RefreshRateHz = NativeHardware.GetRefreshRate(),
                        BrightnessPercent = NativeHardware.GetBrightness(),
                        RamUsedGB = mem.ActiveAppGB,
                        RamTotalGB = mem.TotalGB,
                        StandbyGB = mem.StandbyCacheGB
                    };
                    t.CpuMaxClockGHz = Math.Round(NativeHardware.CpuBaseClockMHz / 1000.0, 2); t.CpuClockGHz = t.CpuMaxClockGHz;
                    try { if (cpuUtilCounter != null) t.CpuLoadPercent = Math.Min(100.0, Math.Round(cpuUtilCounter.NextValue(), 1)); } catch { }
                    try { if (cpuPerfCounter != null) { double p = cpuPerfCounter.NextValue(); if (p > 5) t.CpuClockGHz = Math.Round((NativeHardware.CpuBaseClockMHz * (p / 100.0)) / 1000.0, 2); } } catch { }

                    double acpiW = 0;
                    try { if (acpiPowerCounter != null) { float mw = acpiPowerCounter.NextValue(); if (mw > 100) acpiW = Math.Round(mw / 1000.0, 2); } } catch { }
                    t.CpuWatts = Math.Round(1.6 + (t.CpuLoadPercent / 100.0) * (profile.PowerSaverActive ? 9.5 : 22.0) * Math.Max(0.45, Math.Min(1.6, t.CpuClockGHz / 2.6)), 1);

                    if (t.Battery.Discharging && t.Battery.DischargeWatts > 0.5)
                    {
                        t.TotalSystemWatts = t.Battery.DischargeWatts;
                        t.TotalWattsLabel = t.TotalSystemWatts.ToString("0.00") + " W  (Live Battery Draw)";
                        if (t.CpuWatts > t.TotalSystemWatts - 1.5) t.CpuWatts = Math.Max(1.0, Math.Round(t.TotalSystemWatts - 2.2, 1));
                    }
                    else if (acpiW > 1.0) { t.TotalSystemWatts = acpiW; t.TotalWattsLabel = t.TotalSystemWatts.ToString("0.00") + " W  (Live ACPI Meter)"; }
                    else
                    {
                        double panelW = 2.6 + (t.RefreshRateHz > 75 ? 1.3 : 0.4) + ((t.BrightnessPercent > 0 ? t.BrightnessPercent : 40) / 100.0) * 1.8;
                        t.TotalSystemWatts = Math.Round(t.CpuWatts + (t.GpuPowerState == 1 ? 8.5 : 0.0) + panelW, 1);
                        t.TotalWattsLabel = "~" + t.TotalSystemWatts.ToString("0.0") + " W  (Est. Total on AC)";
                    }
                    if (!IsDisposed && IsHandleCreated) BeginInvoke((Action)delegate { ApplyTelemetryToUi(t); });
                }
                catch { }
                finally { isSampling = false; }
            });
        }

        private void ApplyTelemetryToUi(LiveTelemetry t)
        {
            if (IsDisposed) return;
            if (t.TotalSystemWatts > 0) { sumWatts += t.TotalSystemWatts; sampleCount++; if (t.TotalSystemWatts < minWatts) minWatts = t.TotalSystemWatts; if (t.TotalSystemWatts > maxWatts) maxWatts = t.TotalSystemWatts; sparkCompact.AddSample(t.TotalSystemWatts); sparkFull.AddSample(t.TotalSystemWatts); }

            double avgW = sampleCount > 0 ? Math.Round(sumWatts / sampleCount, 1) : 0;
            string stats = string.Format("Session Avg: {0:0.0} W   |   Min: {1:0.0} W   |   Max: {2:0.0} W", avgW, (minWatts < 9000 ? minWatts : 0), maxWatts);
            string pwrSrc = t.Battery.Discharging ? "Running on Battery (Zero dGPU Wake Telemetry)" : (t.Battery.Charging ? "Plugged In - Charging (+" + t.Battery.ChargeWatts.ToString("0.0") + " W)" : "Plugged In - AC Power");
            string gpuTxt = !NativeHardware.HasAmdDiscreteGpu ? ("Primary GPU (" + NativeHardware.AllGpusDisplaySummary + ")") :
                            ((t.GpuPowerState == 4) ? "D3cold (0.00 W Sleep)" : (t.GpuPowerState == 1 ? "D0 (Awake ~8 W+)" : "Integrated Only / Idle"));
            Color wCol = t.TotalSystemWatts <= 9.0 ? Color.FromArgb(0, 235, 150) : (t.TotalSystemWatts <= 16.0 ? Color.FromArgb(255, 205, 70) : Color.FromArgb(255, 95, 95));

            lblC_PowerMode.Text = pwrSrc; lblC_TotalWatts.Text = t.TotalWattsLabel; lblC_TotalWatts.ForeColor = wCol; lblC_Stats.Text = stats;
            lblC_Cpu.Text = string.Format("CPU Package: ~{0:0.0} W (Est.)  |  Load: {1:0.0}%  |  Clock: {2:0.00} GHz", t.CpuWatts, t.CpuLoadPercent, t.CpuClockGHz);
            lblC_Gpu.Text = "GPU State: " + gpuTxt; lblC_Gpu.ForeColor = (t.GpuPowerState == 1) ? Color.FromArgb(255, 90, 90) : Color.FromArgb(80, 235, 155);
            lblC_DispRam.Text = string.Format("Display: {0} Hz  |  Brightness: {1}%  |  RAM: {2:0.0}/{3:0.0} GB (Cache {4:0.0}G)", t.RefreshRateHz, (t.BrightnessPercent >= 0 ? t.BrightnessPercent.ToString() : "N/A"), t.RamUsedGB, t.RamTotalGB, t.StandbyGB);

            if (t.Battery.HasBattery)
            {
                string limStr = (profile.ChargeLimitPercent > 0) ? (profile.ChargeLimitPercent + "% Alarm") : "No Limit";
                string timeTxt = t.Battery.EstimatedMinutesLeft > 0 ? string.Format("{0}h {1}m left", t.Battery.EstimatedMinutesLeft / 60, t.Battery.EstimatedMinutesLeft % 60) : (t.Battery.Charging ? "Charging" : "AC");
                lblC_Bat.Text = string.Format("Battery: {0:0.0}% ({1:0.00} Wh)  |  Health: {2:0.0}%  |  Limit: {3}\nRuntime: {4}  |  Voltage: {5:0.00} V", t.Battery.ChargePercent, t.Battery.RemainingCapacityWh, t.Battery.HealthPercent, limStr, timeTxt, t.Battery.VoltageV);
            }

            lblF_Clock.Text = DateTime.Now.ToString("hh:mm:ss tt");
            lblF_PowerBanner.Text = pwrSrc + "  |  Eco Mode: " + (profile.PowerSaverActive ? "ON" : "OFF");
            lblF_StatsLine.Text = stats;
            gaugeWatts.UpdateReading(t.TotalSystemWatts, 45.0, t.TotalSystemWatts.ToString("0.0") + " W", "CPU ~" + t.CpuWatts.ToString("0.0") + "W", wCol);
            gaugeCpu.UpdateReading(t.CpuClockGHz, Math.Max(4.2, t.CpuMaxClockGHz * 1.35), t.CpuClockGHz.ToString("0.00") + " GHz", "Load: " + t.CpuLoadPercent.ToString("0.0") + "%", Color.FromArgb(75, 195, 255));

            if (NativeHardware.HasAmdDiscreteGpu)
            {
                gaugeGpu.UpdateReading(t.GpuPowerState == 1 ? 65.0 : 0.0, 100.0, (t.GpuPowerState == 4 ? "D3cold" : (t.GpuPowerState == 1 ? "D0 AWAKE" : "IDLE")), (t.GpuPowerState == 4 ? "0.00 W Sleep" : "~8.5 W Draw"), (t.GpuPowerState == 1 ? Color.FromArgb(255, 85, 85) : Color.FromArgb(0, 235, 150)));
            }
            else
            {
                gaugeGpu.UpdateReading(15.0, 100.0, "iGPU Only", "No AMD dGPU", Color.FromArgb(130, 190, 220));
            }
            gaugeRam.UpdateReading(t.RamUsedGB, Math.Max(1.0, t.RamTotalGB), t.RamUsedGB.ToString("0.0") + " GB", "Standby: " + t.StandbyGB.ToString("0.0") + " GB", Color.FromArgb(245, 175, 55));

            btnF_EcoToggle.Text = profile.PowerSaverActive ? "Power Saver: ON (Click to Restore)" : "Turn Power Saver ON";
            btnF_EcoToggle.BackColor = profile.PowerSaverActive ? Color.FromArgb(0, 145, 110) : Color.FromArgb(52, 60, 74);
            if (t.RefreshRateHz > 0 && t.RefreshRateHz != lastKnownHz && flowHzButtons.Width > 0) RebuildHzButtons(t.RefreshRateHz, flowHzButtons.Width);

            ignoreControlEvents = true;
            chkF_AutoHz.Checked = profile.AutoSwitchHz; chkF_AutoEco20.Checked = profile.AutoEcoAt20Percent; chkF_ChargeSound.Checked = profile.ChargeAlarmSound;
            if (t.BrightnessPercent >= 10 && t.BrightnessPercent <= 100) { trkBrightness.Value = t.BrightnessPercent; lblBrightVal.Text = "Screen Brightness: " + t.BrightnessPercent + "%"; }
            ignoreControlEvents = false;

            if (t.Battery.HasBattery)
                lblF_BatDetails.Text = string.Format("Health : {0:0.0}% (Wear {1:0.0}%)\nCap.   : {2:0.00} / {3:0.00} Wh\nCharge : {4:0.0}% ({5:0.00} V)\nCycles : {6}", t.Battery.HealthPercent, t.Battery.WearPercent, t.Battery.RemainingCapacityWh, t.Battery.FullChargedCapacityWh, t.Battery.ChargePercent, t.Battery.VoltageV, (t.Battery.CycleCount >= 0 ? t.Battery.CycleCount.ToString() : "N/A"));
            lblF_LimitBadge.Text = (profile.ChargeLimitPercent > 0) ? ("Charging Limit & Alarm: Active at " + profile.ChargeLimitPercent + "%") : "Charging Limit & Alarm: OFF (100%)";
            lblF_MinMemBadge.Text = string.Format("MinMem Session Freed: {0:0.0} MB", MinMemEngine.SessionFreedMB);
        }

        protected override void OnFormClosing(FormClosingEventArgs e) { if (uiTimer != null) { uiTimer.Stop(); uiTimer.Dispose(); uiTimer = null; } if (cpuUtilCounter != null) cpuUtilCounter.Dispose(); if (cpuPerfCounter != null) cpuPerfCounter.Dispose(); if (acpiPowerCounter != null) acpiPowerCounter.Dispose(); base.OnFormClosing(e); }
        protected override void Dispose(bool disposing) { base.Dispose(disposing); if (disposing) { foreach (Font f in ownedFonts) f.Dispose(); ownedFonts.Clear(); } }
    }

    // =========================================================================
    // 6. SUPPORT / DONATION & CREATOR PROFILES DIALOG (Patreon, UPI, BMC, GitHub)
    // =========================================================================
    public class SupportCreatorForm : Form
    {
        private readonly List<Font> ownedFonts = new List<Font>();
        private float dpiScale = 1.0f;
        private int S(int px) { return (int)Math.Round(px * dpiScale); }

        public SupportCreatorForm()
        {
            using (Graphics g = CreateGraphics()) dpiScale = Math.Max(1.0f, g.DpiX / 96.0f);
            Text = "Support " + Program.CreatorHandle + " — Donations & Open Source";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(20, 23, 28);
            ForeColor = Color.White;
            ClientSize = new Size(S(450), S(355));

            Font fT = new Font("Segoe UI", 11.5f, FontStyle.Bold); ownedFonts.Add(fT);
            Font fSub = new Font("Segoe UI", 8.8f); ownedFonts.Add(fSub);
            Font fBtn = new Font("Segoe UI", 9.0f, FontStyle.Bold); ownedFonts.Add(fBtn);
            Font fMono = new Font("Consolas", 9.2f, FontStyle.Bold); ownedFonts.Add(fMono);

            Controls.Add(new Label
            {
                Text = "Made with ♥ by " + Program.CreatorHandle,
                Font = fT, ForeColor = Color.FromArgb(0, 235, 155),
                Location = new Point(S(18), S(14)), Size = new Size(S(414), S(24))
            });

            Controls.Add(new Label
            {
                Text = "System Controls (" + Program.AppVersion + ") is free, open-source software.\nIf this tool saves your battery or speeds up your workflow, you can support ongoing development or explore more projects below:",
                Font = fSub, ForeColor = Color.FromArgb(195, 205, 218),
                Location = new Point(S(18), S(42)), Size = new Size(S(414), S(52))
            });

            // UPI Card
            Panel upiCard = new Panel { Location = new Point(S(18), S(102)), Size = new Size(S(414), S(54)), BackColor = Color.FromArgb(28, 33, 40) };
            Controls.Add(upiCard);
            upiCard.Controls.Add(new Label { Text = "UPI Direct Tip (India):", Font = MakeFont("Segoe UI", 8.2f, FontStyle.Regular), ForeColor = Color.FromArgb(150, 165, 182), Location = new Point(S(12), S(6)), Size = new Size(S(240), S(16)) });
            upiCard.Controls.Add(new Label { Text = Program.UpiId, Font = fMono, ForeColor = Color.FromArgb(255, 205, 75), Location = new Point(S(12), S(24)), Size = new Size(S(260), S(22)) });

            Button btnCopyUpi = new Button { Text = "Copy UPI ID", FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(0, 145, 110), ForeColor = Color.White, Font = fBtn, Location = new Point(S(292), S(10)), Size = new Size(S(110), S(34)) };
            btnCopyUpi.FlatAppearance.BorderSize = 0;
            btnCopyUpi.Click += delegate
            {
                try { Clipboard.SetText(Program.UpiId); } catch { }
                MessageBox.Show("UPI ID copied to clipboard:\n" + Program.UpiId, "Thank You!", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };
            upiCard.Controls.Add(btnCopyUpi);

            // Patreon Button
            Button btnPatreon = new Button { Text = "Support on Patreon", FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(225, 82, 65), ForeColor = Color.White, Font = fBtn, Location = new Point(S(18), S(168)), Size = new Size(S(200), S(38)) };
            btnPatreon.FlatAppearance.BorderSize = 0;
            btnPatreon.Click += delegate { Program.OpenUrlSafe(Program.PatreonUrl); };
            Controls.Add(btnPatreon);

            // Buy Me a Coffee Button
            Button btnBmc = new Button { Text = "Buy Me a Coffee", FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(225, 145, 25), ForeColor = Color.White, Font = fBtn, Location = new Point(S(232), S(168)), Size = new Size(S(200), S(38)) };
            btnBmc.FlatAppearance.BorderSize = 0;
            btnBmc.Click += delegate { Program.OpenUrlSafe(Program.BuyMeACoffeeUrl); };
            Controls.Add(btnBmc);

            // GitHub More Creations Button
            Button btnGitHub = new Button { Text = "Explore More Creations on GitHub (@" + Program.CreatorHandle + ")", FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(44, 52, 64), ForeColor = Color.FromArgb(115, 215, 255), Font = fBtn, Location = new Point(S(18), S(218)), Size = new Size(S(414), S(38)) };
            btnGitHub.FlatAppearance.BorderSize = 0;
            btnGitHub.Click += delegate { Program.OpenUrlSafe(Program.GitHubProfileUrl); };
            Controls.Add(btnGitHub);

            // GitHub Repository Star / Source Button
            Button btnRepo = new Button { Text = "View Source Code & Star Repository on GitHub", FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(34, 40, 48), ForeColor = Color.White, Font = fSub, Location = new Point(S(18), S(264)), Size = new Size(S(414), S(32)) };
            btnRepo.FlatAppearance.BorderSize = 0;
            btnRepo.Click += delegate { Program.OpenUrlSafe(Program.GitHubRepoUrl); };
            Controls.Add(btnRepo);

            Button btnClose = new Button { Text = "Close", FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(55, 62, 72), ForeColor = Color.White, Font = fBtn, Location = new Point(S(312), S(308)), Size = new Size(S(120), S(32)) };
            btnClose.FlatAppearance.BorderSize = 0; btnClose.Click += delegate { Close(); };
            Controls.Add(btnClose);
        }

        private Font MakeFont(string fam, float sz, FontStyle st) { Font f = new Font(fam, sz, st); ownedFonts.Add(f); return f; }
        protected override void Dispose(bool disposing) { base.Dispose(disposing); if (disposing) { foreach (Font f in ownedFonts) f.Dispose(); ownedFonts.Clear(); } }
    }

    // =========================================================================
    // 7. USER MANUAL (With System Requirements & Compatibility Matrix)
    // =========================================================================
    public class UserManualForm : Form
    {
        private readonly List<Font> ownedFonts = new List<Font>();
        private float dpiScale = 1.0f;
        private int S(int px) { return (int)Math.Round(px * dpiScale); }

        public UserManualForm()
        {
            using (Graphics g = CreateGraphics()) dpiScale = Math.Max(1.0f, g.DpiX / 96.0f);
            Text = "System Controls v" + Program.AppVersion + " — User Manual & System Requirements";
            FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false; StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(20, 23, 28); ForeColor = Color.White; ClientSize = new Size(S(590), S(455));

            Font fH = new Font("Segoe UI", 11f, FontStyle.Bold), fB = new Font("Segoe UI", 9.0f), fBtn = new Font("Segoe UI", 8.6f, FontStyle.Bold);
            ownedFonts.Add(fH); ownedFonts.Add(fB); ownedFonts.Add(fBtn);

            Controls.Add(new Label { Text = "System Controls v" + Program.AppVersion + " — User Manual & Compatibility", Font = fH, ForeColor = Color.FromArgb(0, 230, 145), Location = new Point(S(16), S(14)), Size = new Size(S(558), S(24)) });

            Controls.Add(new RichTextBox
            {
                ReadOnly = true, BorderStyle = BorderStyle.None, BackColor = Color.FromArgb(26, 30, 36), ForeColor = Color.FromArgb(222, 228, 236),
                Font = fB, Location = new Point(S(16), S(46)), Size = new Size(S(558), S(350)),
                Text =
                    "1. SYSTEM REQUIREMENTS & HARDWARE COMPATIBILITY:\n" +
                    "   • Operating System: Windows 10 (1903+) or Windows 11 (64-bit, x64) with Administrator rights.\n" +
                    "   • Optimal Hardware (100% Features): AMD Ryzen Mobile Processor (3000–9000 Series) + AMD Radeon RX Discrete GPU (e.g., RX 5500M, 5600M, 6600M, 6700M, 6800M, 7600S, 7700S) with AMD Adrenalin drivers.\n" +
                    "   • AMD APU-Only Laptops (No Discrete GPU): dGPU D3cold sleep & poller cleanup are automatically greyed out; Ryzen CPU Boost, Refresh Rate, Brightness, Battery Charging Limit, and MinMem RAM Optimizer work normally.\n" +
                    "   • Non-AMD Systems (Intel / NVIDIA): Unsupported AMD-specific controls are greyed out safely; MinMem RAM Optimizer, Display Controls, Battery Health, and Charging Limit remain active.\n\n" +
                    "2. SAFE D3COLD POWER SAVER:\n" +
                    "   • Left-click the tray shield icon to toggle Eco Mode ON (colourful shield) or OFF (grey shield).\n" +
                    "   • Uses kernel IsProcessCritical() protection so OS processes are never terminated.\n\n" +
                    "3. MINMEM SMART RAM OPTIMIZER (F5):\n" +
                    "   • Trims unused application working sets and reclaims Windows Standby/Modified file caches safely without closing any running programs.\n\n" +
                    "4. FULL-SCREEN CONTROL CENTER (F11 / Esc):\n" +
                    "   • Expands edge-to-edge across your screen with 4 live GDI+ speedometers and all system controls.\n\n" +
                    "Made with ♥ by " + Program.CreatorHandle + " (" + Program.GitHubProfileUrl + ")"
            });

            Button btnSupport = new Button { Text = "Support / Donate", FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(145, 75, 185), ForeColor = Color.White, Font = fBtn, Location = new Point(S(16), S(408)), Size = new Size(S(155), S(32)) };
            btnSupport.FlatAppearance.BorderSize = 0; btnSupport.Click += delegate { using (SupportCreatorForm sf = new SupportCreatorForm()) sf.ShowDialog(); }; Controls.Add(btnSupport);

            Button btnC = new Button { Text = "Close", FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(50, 56, 66), ForeColor = Color.White, Font = fBtn, Location = new Point(S(430), S(408)), Size = new Size(S(144), S(32)) };
            btnC.FlatAppearance.BorderSize = 0; btnC.Click += delegate { Close(); }; Controls.Add(btnC);
        }

        protected override void Dispose(bool disposing) { base.Dispose(disposing); if (disposing) { foreach (Font f in ownedFonts) f.Dispose(); ownedFonts.Clear(); } }
    }

    // =========================================================================
    // 8. CHARGING LIMIT, AI GUIDE, BUG REPORT & BATTERY HEALTH FORMS
    // =========================================================================
    public class CustomChargeLimitForm : Form
    {
        private readonly List<Font> ownedFonts = new List<Font>();
        private NumericUpDown numLimit;
        private CheckBox chkEnable, chkSound;
        private float dpiScale = 1.0f;
        public int SelectedLimitPercent { get; private set; }
        public bool SelectedAlarmSound { get; private set; }
        private int S(int px) { return (int)Math.Round(px * dpiScale); }

        public CustomChargeLimitForm(int curLim, bool curSound)
        {
            using (Graphics g = CreateGraphics()) dpiScale = Math.Max(1.0f, g.DpiX / 96.0f);
            Text = "Battery Charging Limit & Alarm"; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(22, 25, 30); ForeColor = Color.White; ClientSize = new Size(S(380), S(235));
            Font fT = new Font("Segoe UI", 10.5f, FontStyle.Bold), fB = new Font("Segoe UI", 8.8f), fBold = new Font("Segoe UI", 9.0f, FontStyle.Bold);
            ownedFonts.Add(fT); ownedFonts.Add(fB); ownedFonts.Add(fBold);

            Controls.Add(new Label { Text = "Configure Upper Charging Limit", Font = fT, ForeColor = Color.FromArgb(0, 230, 145), Location = new Point(S(16), S(14)), Size = new Size(S(348), S(22)) });
            chkEnable = new CheckBox { Text = "Enable Upper Charging Limit & Unplug Alarm", Font = fBold, ForeColor = Color.White, Checked = (curLim > 0), Location = new Point(S(16), S(46)), Size = new Size(S(348), S(22)) }; Controls.Add(chkEnable);
            Controls.Add(new Label { Text = "Target Upper Limit (50% - 99%):", Font = fB, ForeColor = Color.FromArgb(200, 210, 220), Location = new Point(S(16), S(80)), Size = new Size(S(215), S(22)) });
            numLimit = new NumericUpDown { Minimum = 50, Maximum = 99, Value = (curLim >= 50 && curLim <= 99) ? curLim : 80, Font = fBold, BackColor = Color.FromArgb(36, 42, 50), ForeColor = Color.White, Enabled = chkEnable.Checked, Location = new Point(S(240), S(77)), Size = new Size(S(75), S(26)) }; Controls.Add(numLimit);
            chkSound = new CheckBox { Text = "Play audible alarm chime when limit is reached", Font = fB, ForeColor = Color.FromArgb(200, 210, 220), Checked = curSound, Enabled = chkEnable.Checked, Location = new Point(S(16), S(114)), Size = new Size(S(348), S(22)) }; Controls.Add(chkSound);
            chkEnable.CheckedChanged += delegate { numLimit.Enabled = chkEnable.Checked; chkSound.Enabled = chkEnable.Checked; };

            Button btnSave = new Button { Text = "Save Limit", FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(0, 145, 110), ForeColor = Color.White, Font = fBold, Location = new Point(S(16), S(182)), Size = new Size(S(168), S(34)) };
            btnSave.FlatAppearance.BorderSize = 0; btnSave.Click += delegate { SelectedLimitPercent = chkEnable.Checked ? (int)numLimit.Value : 0; SelectedAlarmSound = chkSound.Checked; DialogResult = DialogResult.OK; Close(); }; Controls.Add(btnSave);
            Button btnCancel = new Button { Text = "Cancel", FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(50, 56, 66), ForeColor = Color.White, Font = fB, Location = new Point(S(196), S(182)), Size = new Size(S(168), S(34)) };
            btnCancel.FlatAppearance.BorderSize = 0; btnCancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); }; Controls.Add(btnCancel);
        }
        protected override void Dispose(bool disposing) { base.Dispose(disposing); if (disposing) { foreach (Font f in ownedFonts) f.Dispose(); ownedFonts.Clear(); } }
    }

    public class ChargeAlertForm : Form
    {
        private readonly List<Font> ownedFonts = new List<Font>();
        private float dpiScale = 1.0f;
        private int S(int px) { return (int)Math.Round(px * dpiScale); }
        protected override bool ShowWithoutActivation { get { return true; } }

        public ChargeAlertForm(int curPct, int limPct, Action onSnooze, Action onDismiss, Action onDisable)
        {
            using (Graphics g = CreateGraphics()) dpiScale = Math.Max(1.0f, g.DpiX / 96.0f);
            FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.Manual; TopMost = true; ShowInTaskbar = false;
            BackColor = Color.FromArgb(22, 27, 34); Size = new Size(S(375), S(162));
            Rectangle wa = Screen.PrimaryScreen.WorkingArea; Location = new Point(wa.Right - Width - S(14), wa.Bottom - Height - S(14));
            Paint += delegate (object s, PaintEventArgs e) { using (Pen b = new Pen(Color.FromArgb(0, 210, 145), 1.6f)) e.Graphics.DrawRectangle(b, 0, 0, Width - 1, Height - 1); };

            Font fT = new Font("Segoe UI", 10f, FontStyle.Bold), fB = new Font("Segoe UI", 8.6f), fBtn = new Font("Segoe UI", 8.2f, FontStyle.Bold);
            ownedFonts.Add(fT); ownedFonts.Add(fB); ownedFonts.Add(fBtn);

            Controls.Add(new Label { Text = string.Format("Battery Charge Limit Reached ({0}% / {1}%)", curPct, limPct), Font = fT, ForeColor = Color.FromArgb(0, 235, 155), Location = new Point(S(14), S(12)), Size = new Size(S(348), S(22)) });
            Controls.Add(new Label { Text = "Unplugging your charger now helps preserve long-term lithium battery health.", Font = fB, ForeColor = Color.FromArgb(215, 222, 230), Location = new Point(S(14), S(40)), Size = new Size(S(348), S(56)) });

            Button b1 = new Button { Text = "Dismiss (Until Unplug)", FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(0, 145, 110), ForeColor = Color.White, Font = fBtn, Location = new Point(S(14), S(112)), Size = new Size(S(148), S(32)) };
            b1.FlatAppearance.BorderSize = 0; b1.Click += delegate { if (onDismiss != null) onDismiss(); Close(); }; Controls.Add(b1);
            Button b2 = new Button { Text = "Snooze 15m", FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(52, 58, 68), ForeColor = Color.White, Font = fBtn, Location = new Point(S(170), S(112)), Size = new Size(S(92), S(32)) };
            b2.FlatAppearance.BorderSize = 0; b2.Click += delegate { if (onSnooze != null) onSnooze(); Close(); }; Controls.Add(b2);
            Button b3 = new Button { Text = "Turn Off", FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(75, 42, 46), ForeColor = Color.White, Font = fBtn, Location = new Point(S(270), S(112)), Size = new Size(S(91), S(32)) };
            b3.FlatAppearance.BorderSize = 0; b3.Click += delegate { if (onDisable != null) onDisable(); Close(); }; Controls.Add(b3);
        }
        protected override void Dispose(bool disposing) { base.Dispose(disposing); if (disposing) { foreach (Font f in ownedFonts) f.Dispose(); ownedFonts.Clear(); } }
    }

    public class AiAssistantForm : Form
    {
        private readonly List<Font> ownedFonts = new List<Font>();
        private TextBox txtQ; private RichTextBox rtb; private Button btnAct; private string actId = "NONE";
        private float dpiScale = 1.0f; private Action<string> exec;
        private int S(int px) { return (int)Math.Round(px * dpiScale); }

        public AiAssistantForm(Action<string> executor)
        {
            exec = executor;
            using (Graphics g = CreateGraphics()) dpiScale = Math.Max(1.0f, g.DpiX / 96.0f);
            Text = "System Controls — AI Feature Guide"; FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false; StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(20, 23, 28); ForeColor = Color.White; ClientSize = new Size(S(480), S(340));
            Font fT = new Font("Segoe UI", 10.5f, FontStyle.Bold), fB = new Font("Segoe UI", 9.2f), fBtn = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            ownedFonts.Add(fT); ownedFonts.Add(fB); ownedFonts.Add(fBtn);

            Controls.Add(new Label { Text = "Ask Where to Find or Toggle Any Feature", Font = fT, ForeColor = Color.FromArgb(0, 230, 145), Location = new Point(S(16), S(12)), Size = new Size(S(448), S(24)) });
            txtQ = new TextBox { Font = fB, BackColor = Color.FromArgb(34, 39, 46), ForeColor = Color.White, BorderStyle = BorderStyle.FixedSingle, Location = new Point(S(16), S(44)), Size = new Size(S(358), S(28)) };
            txtQ.KeyDown += delegate (object s, KeyEventArgs e) { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Answer(txtQ.Text); } }; Controls.Add(txtQ);

            Button btnAsk = new Button { Text = "Find", FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(0, 145, 110), ForeColor = Color.White, Font = fBtn, Location = new Point(S(382), S(43)), Size = new Size(S(82), S(28)) };
            btnAsk.FlatAppearance.BorderSize = 0; btnAsk.Click += delegate { Answer(txtQ.Text); }; Controls.Add(btnAsk);

            rtb = new RichTextBox { ReadOnly = true, BorderStyle = BorderStyle.None, BackColor = Color.FromArgb(26, 30, 36), ForeColor = Color.FromArgb(225, 232, 240), Font = fB, Location = new Point(S(16), S(82)), Size = new Size(S(448), S(195)), Text = "Ask about: 'minmem ram optimizer', 'compatibility', 'full screen speedometers', 'charging limit', or 'eco power saver'." };
            Controls.Add(rtb);

            btnAct = new Button { Text = "Open Now", FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(0, 145, 110), ForeColor = Color.White, Font = fBtn, Location = new Point(S(16), S(290)), Size = new Size(S(290), S(34)), Visible = false };
            btnAct.FlatAppearance.BorderSize = 0; btnAct.Click += delegate { if (exec != null && actId != "NONE") exec(actId); }; Controls.Add(btnAct);

            Button btnC = new Button { Text = "Close", FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(50, 56, 66), ForeColor = Color.White, Font = fBtn, Location = new Point(S(318), S(290)), Size = new Size(S(146), S(34)) };
            btnC.FlatAppearance.BorderSize = 0; btnC.Click += delegate { Close(); }; Controls.Add(btnC);
        }

        private void Answer(string q)
        {
            string l = (q ?? "").ToLowerInvariant();
            if (l.Contains("ram") || l.Contains("mem") || l.Contains("cache") || l.Contains("standby")) { rtb.Text = "Open Right-Click Tray -> 'MinMem — Smart RAM Optimizer...' or click 'MinMem RAM' inside System Controls (or press F5) to reclaim active working sets and standby cache."; actId = "OPEN_MINMEM"; btnAct.Text = "Open MinMem RAM Optimizer"; }
            else if (l.Contains("compat") || l.Contains("grey") || l.Contains("intel") || l.Contains("nvidia") || l.Contains("support")) { rtb.Text = NativeHardware.CompatDetailedNotice; actId = "OPEN_MANUAL"; btnAct.Text = "Open System Requirements"; }
            else if (l.Contains("full") || l.Contains("speedometer")) { rtb.Text = "Click 'Full Screen Controls' inside System Controls (or press F11) to open the edge-to-edge 4-speedometer dashboard."; actId = "OPEN_FULL_CONTROLS"; btnAct.Text = "Open Full-Screen Controls"; }
            else if (l.Contains("charge") || l.Contains("limit") || l.Contains("alarm") || l.Contains("80")) { rtb.Text = "Open Right-Click Tray -> Power & Battery Care -> Battery Charging Limit & Alarm (or inside Full-Screen Controls) to set 70%, 80%, 90%, or Custom."; actId = "OPEN_CHARGE_LIMIT"; btnAct.Text = "Configure Charging Limit"; }
            else if (l.Contains("donate") || l.Contains("patreon") || l.Contains("upi") || l.Contains("coffee")) { rtb.Text = "Click 'Support / Donate' in the bottom-left footer or tray menu to view UPI, Patreon, Buy Me a Coffee, and GitHub links."; actId = "OPEN_SUPPORT"; btnAct.Text = "Open Support & Donate"; }
            else { rtb.Text = "Single left-click the System Controls tray shield icon to toggle Eco Power Saver ON (colourful shield) or OFF (grey shield)."; actId = "ENABLE_ECO"; btnAct.Text = "Turn Power Saver ON"; }
            btnAct.Visible = true;
        }
        protected override void Dispose(bool disposing) { base.Dispose(disposing); if (disposing) { foreach (Font f in ownedFonts) f.Dispose(); ownedFonts.Clear(); } }
    }

    public class BugReportForm : Form
    {
        private readonly List<Font> ownedFonts = new List<Font>();
        private TextBox txtSum, txtDiag;
        private float dpiScale = 1.0f;
        private int S(int px) { return (int)Math.Round(px * dpiScale); }

        public BugReportForm(SystemProfile p)
        {
            using (Graphics g = CreateGraphics()) dpiScale = Math.Max(1.0f, g.DpiX / 96.0f);
            Text = "System Controls — Report a Bug"; FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false; StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(20, 23, 28); ForeColor = Color.White; ClientSize = new Size(S(480), S(380));
            Font fT = new Font("Segoe UI", 10.5f, FontStyle.Bold), fS = new Font("Segoe UI", 8.5f), fM = new Font("Consolas", 8.0f), fB = new Font("Segoe UI", 8.6f, FontStyle.Bold);
            ownedFonts.Add(fT); ownedFonts.Add(fS); ownedFonts.Add(fM); ownedFonts.Add(fB);

            Controls.Add(new Label { Text = "Diagnostic Bug Report", Font = fT, ForeColor = Color.FromArgb(0, 230, 145), Location = new Point(S(16), S(12)), Size = new Size(S(448), S(24)) });
            txtSum = new TextBox { Multiline = true, Font = fS, BackColor = Color.FromArgb(34, 39, 46), ForeColor = Color.White, BorderStyle = BorderStyle.FixedSingle, Location = new Point(S(16), S(42)), Size = new Size(S(448), S(64)) }; Controls.Add(txtSum);
            txtDiag = new TextBox
            {
                Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Font = fM, BackColor = Color.FromArgb(16, 18, 22), ForeColor = Color.FromArgb(185, 195, 205), BorderStyle = BorderStyle.FixedSingle, Location = new Point(S(16), S(116)), Size = new Size(S(448), S(206)),
                Text = "App: System Controls v" + Program.AppVersion + "\r\nOS: " + Environment.OSVersion.VersionString + "\r\nCPU: " + NativeHardware.CpuName + " (AMD=" + NativeHardware.IsAmdCpu + ")\r\nGPUs: " + NativeHardware.AllGpusDisplaySummary + " (AMD dGPU=" + NativeHardware.HasAmdDiscreteGpu + ", State=" + NativeHardware.GetDiscreteGpuPowerState() + ")\r\n\r\n" + DiagLog.Dump()
            };
            Controls.Add(txtDiag);

            Button btnCopy = new Button { Text = "Copy Diagnostics & Open GitHub Issues", FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(0, 145, 110), ForeColor = Color.White, Font = fB, Location = new Point(S(16), S(334)), Size = new Size(S(290), S(34)) };
            btnCopy.FlatAppearance.BorderSize = 0;
            btnCopy.Click += delegate
            {
                try { Clipboard.SetText(txtSum.Text + "\r\n\r\n" + txtDiag.Text); } catch { }
                Program.OpenUrlSafe(Program.GitHubRepoUrl.TrimEnd('/') + "/issues/new");
                MessageBox.Show("Diagnostics copied to clipboard! Paste (Ctrl+V) into the GitHub issue.", "Copied", MessageBoxButtons.OK, MessageBoxIcon.Information);
                Close();
            };
            Controls.Add(btnCopy);

            Button btnC = new Button { Text = "Close", FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(50, 56, 66), ForeColor = Color.White, Font = fB, Location = new Point(S(318), S(334)), Size = new Size(S(146), S(34)) };
            btnC.FlatAppearance.BorderSize = 0; btnC.Click += delegate { Close(); }; Controls.Add(btnC);
        }
        protected override void Dispose(bool disposing) { base.Dispose(disposing); if (disposing) { foreach (Font f in ownedFonts) f.Dispose(); ownedFonts.Clear(); } }
    }

    public class BatteryHealthForm : Form
    {
        private readonly List<Font> ownedFonts = new List<Font>();
        private float dpiScale = 1.0f;
        private int S(int px) { return (int)Math.Round(px * dpiScale); }
        public BatteryHealthForm(Func<int> getLim, Action openCustom)
        {
            using (Graphics g = CreateGraphics()) dpiScale = Math.Max(1.0f, g.DpiX / 96.0f);
            Text = "System Controls — Battery Health"; FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false; StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(22, 25, 30); ForeColor = Color.White; ClientSize = new Size(S(410), S(310));
            Font fBig = new Font("Segoe UI", 13.5f, FontStyle.Bold), fM = new Font("Consolas", 9.0f), fB = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            ownedFonts.Add(fBig); ownedFonts.Add(fM); ownedFonts.Add(fB);

            BatterySnapshot b = NativeHardware.GetBatterySnapshot();
            string head = (b.DesignCapacityWh > 0 && b.FullChargedCapacityWh > 0) ? string.Format("Battery Health: {0:0.0}% (Wear: {1:0.0}%)", b.HealthPercent, b.WearPercent) : string.Format("Battery Charge: {0:0.0}%", b.ChargePercent);
            Controls.Add(new Label { Text = head, Font = fBig, ForeColor = Color.FromArgb(0, 230, 145), Location = new Point(S(16), S(14)), Size = new Size(S(378), S(28)) });
            Controls.Add(new Label
            {
                Font = fM, ForeColor = Color.FromArgb(215, 222, 230), Location = new Point(S(16), S(52)), Size = new Size(S(378), S(145)),
                Text = string.Format("Design Capacity     : {0}\r\nFull Charge Cap.    : {1}\r\nRemaining Capacity  : {2:0.00} Wh ({3:0.0}%)\r\nBattery Voltage     : {4:0.00} V\r\nCharge Cycle Count  : {5}\r\nActive Charge Limit : {6}",
                    b.DesignCapacityWh > 0 ? (b.DesignCapacityWh.ToString("0.00") + " Wh") : "Not reported", b.FullChargedCapacityWh > 0 ? (b.FullChargedCapacityWh.ToString("0.00") + " Wh") : "Not reported",
                    b.RemainingCapacityWh, b.ChargePercent, b.VoltageV, b.CycleCount >= 0 ? b.CycleCount.ToString() : "Not reported", getLim() > 0 ? (getLim() + "% Alarm") : "OFF")
            });

            Button b1 = new Button { Text = "Configure Charging Limit...", FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(0, 145, 110), ForeColor = Color.White, Font = fB, Location = new Point(S(16), S(210)), Size = new Size(S(378), S(34)) };
            b1.FlatAppearance.BorderSize = 0; b1.Click += delegate { if (openCustom != null) openCustom(); Close(); }; Controls.Add(b1);

            Button b2 = new Button { Text = "Generate Official Windows Battery Report", FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(0, 130, 185), ForeColor = Color.White, Font = fB, Location = new Point(S(16), S(254)), Size = new Size(S(378), S(34)) };
            b2.FlatAppearance.BorderSize = 0; b2.Click += delegate { try { string h = Path.Combine(Path.GetTempPath(), "SystemControls_BatteryReport.html"); using (Process p = Process.Start(new ProcessStartInfo("powercfg", "/batteryreport /output \"" + h + "\"") { CreateNoWindow = true, UseShellExecute = false })) p.WaitForExit(5000); if (File.Exists(h)) using (Process op = Process.Start(new ProcessStartInfo(h) { UseShellExecute = true })) { } } catch { } };
            Controls.Add(b2);
        }
        protected override void Dispose(bool disposing) { base.Dispose(disposing); if (disposing) { foreach (Font f in ownedFonts) f.Dispose(); ownedFonts.Clear(); } }
    }

    // =========================================================================
    // 9. MAIN APPLICATION CONTROLLER
    // =========================================================================
    public class EcoGuardContext : ApplicationContext
    {
        private Control uiInvoker;
        private EventWaitHandle showEv, manEv, exitEv;
        private RegisteredWaitHandle showReg, manReg, exitReg;
        private SessionEndingEventHandler sessHandler;

        private NotifyIcon trayIcon;
        private ContextMenuStrip menu;
        private Font boldFont;
        private ToolStripMenuItem headerItem, statusItem, toggleItem, refreshRateMenu, brightnessMenu, powerCareMenu;
        private ToolStripMenuItem chargeLimitMenu, chargeOffItem, charge70Item, charge80Item, charge90Item, chargeCustomItem, chargeSoundItem;
        private ToolStripMenuItem resleepItem, scanItem, learnedItem, autoEco20Item, boostMenu, liveViewModeItem;

        private SystemProfile profile;
        private System.Windows.Forms.Timer pollTimer;
        private SystemControlsForm controlsForm;
        private MinMemForm minMemForm;
        private SupportCreatorForm supportForm;
        private BatteryHealthForm healthForm;
        private UserManualForm manualForm;
        private AiAssistantForm aiForm;
        private BugReportForm bugForm;
        private WakeAlertForm activeAlert;
        private ChargeAlertForm activeChargeAlert;

        private DateTime graceUntil = DateTime.MinValue, dgpuAwakeSinceUtc = DateTime.MaxValue, lastAlertTime = DateTime.MinValue, lastChargeAlarm = DateTime.MinValue, chargeSnoozeUntil = DateTime.MinValue, lastTickUtc = DateTime.UtcNow, lastMinMemAutoUtc = DateTime.UtcNow;
        private bool chargeDismissed = false, lastAcState, lastIconSaver = false, lastIconBadge = false;
        private int tickCounter = 0;
        private volatile bool isTransitioning = false, isScanning = false, hasShutDown = false;
        private const string BalancedSchemeGuid = "381b4222-f694-41f0-9685-ff5bb260df2e";

        public EcoGuardContext(EventWaitHandle sEv, EventWaitHandle mEv, EventWaitHandle eEv, bool openMan, bool openDash)
        {
            showEv = sEv; manEv = mEv; exitEv = eEv;
            uiInvoker = new Control(); uiInvoker.CreateControl();
            NativeHardware.DetectHardware();
            profile = SystemProfile.Load();

            if (!profile.FirstRunSeeded)
            {
                profile.FirstRunSeeded = true;
                profile.AddSuppress("AMDRSServ"); profile.AddSuppress("amdows"); profile.AddSuppress("RadeonSoftware"); profile.AddSuppress("AWCC");
                profile.Save();
            }

            BuildTrayMenu();
            lastAcState = (SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Online);
            if (profile.PowerSaverActive) ApplyPowerSaverAsync(true);
            else UpdateTrayIconAndTip(false, false, NativeHardware.GetDiscreteGpuPowerState());

            showReg = ThreadPool.RegisterWaitForSingleObject(showEv, delegate { InvokeOnUi(delegate { ShowControls(profile.LiveStatsWindowedDefault); }); }, null, -1, false);
            manReg = ThreadPool.RegisterWaitForSingleObject(manEv, delegate { InvokeOnUi(delegate { ShowManual(); }); }, null, -1, false);
            exitReg = ThreadPool.RegisterWaitForSingleObject(exitEv, delegate { InvokeOnUi(delegate { GracefulShutdown(false); }); }, null, -1, true);
            sessHandler = delegate { if (!hasShutDown) { hasShutDown = true; if (trayIcon != null) trayIcon.Visible = false; } };
            SystemEvents.SessionEnding += sessHandler;

            pollTimer = new System.Windows.Forms.Timer { Interval = 3000 };
            pollTimer.Tick += OnPollTick; pollTimer.Start();

            if (openMan) ShowManual();
            else if (openDash) ShowControls(profile.LiveStatsWindowedDefault);

            // Show compatibility notice once if non-AMD CPU/GPU or APU-only system is detected
            if (!NativeHardware.IsFullAmdReady && !profile.CompatNoticeShown)
            {
                profile.CompatNoticeShown = true;
                profile.Save();
                InvokeOnUi(delegate { ShowCompatibilityNoticeDialog(); });
            }
        }

        private void InvokeOnUi(Action a) { try { if (uiInvoker != null && !uiInvoker.IsDisposed && uiInvoker.IsHandleCreated) uiInvoker.BeginInvoke(a); } catch { } }

        private void ShowCompatibilityNoticeDialog()
        {
            MessageBox.Show(
                NativeHardware.CompatDetailedNotice,
                "System Controls v" + Program.AppVersion + " — Hardware Compatibility Notice",
                MessageBoxButtons.OK,
                NativeHardware.IsFullAmdReady ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        }

        public void ExecuteActionById(string id)
        {
            switch ((id ?? "").ToUpperInvariant())
            {
                case "ENABLE_ECO": if (!profile.PowerSaverActive) ApplyPowerSaverAsync(false); break;
                case "DISABLE_ECO": if (profile.PowerSaverActive) RestoreNormalAsync(); break;
                case "FORCE_D3COLD": if (NativeHardware.HasAmdDiscreteGpu) CleanPollersAndEnforceEcoAsync(); break;
                case "REAPPLY_CLAMPS": ThreadPool.QueueUserWorkItem(delegate { ApplyPowerCfgClamps(true); }); break;
                case "OPEN_LIVE_INFO": ShowControls(profile.LiveStatsWindowedDefault); break;
                case "OPEN_FULL_CONTROLS": ShowControls(true); break;
                case "OPEN_MINMEM": ShowMinMem(); break;
                case "OPTIMIZE_RAM_NOW": OptimizeRamAsync(true); break;
                case "FLUSH_DNS": ThreadPool.QueueUserWorkItem(delegate { RunCmd("ipconfig", "/flushdns"); InvokeOnUi(delegate { trayIcon.ShowBalloonTip(2500, "System Controls", "DNS resolver cache flushed.", ToolTipIcon.Info); }); }); break;
                case "OPEN_SUPPORT": ShowSupport(); break;
                case "SHOW_COMPAT_INFO": ShowCompatibilityNoticeDialog(); break;
                case "OPEN_BATTERY_HEALTH": ShowHealth(); break;
                case "OPEN_CHARGE_LIMIT": OpenCustomChargeDialog(); break;
                case "OPEN_AI": ShowAi(); break;
                case "OPEN_BUG": ShowBug(); break;
                case "RUN_3DAY_SCAN": if (NativeHardware.HasAmdDiscreteGpu) RunThreeDayScan(true); break;
                case "RESET_LEARNED": profile.ClearLearnedLists(); trayIcon.ShowBalloonTip(3000, "System Controls", "Learned list cleared.", ToolTipIcon.Info); break;
                case "SET_HZ_MIN": NativeHardware.SetRefreshRate(NativeHardware.GetMinRefreshRate()); break;
                case "SET_HZ_MAX": NativeHardware.SetRefreshRate(NativeHardware.GetMaxRefreshRate()); break;
                case "OPEN_MANUAL": ShowManual(); break;
            }
        }

        private void OptimizeRamAsync(bool showToast)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                double freed = MinMemEngine.OptimizeNow(profile);
                if (showToast)
                    InvokeOnUi(delegate { trayIcon.ShowBalloonTip(3000, "MinMem RAM Optimizer", string.Format("Reclaimed {0:0.0} MB of physical memory.", freed), ToolTipIcon.Info); });
            });
        }

        private void GracefulShutdown(bool userExit)
        {
            if (hasShutDown) return; hasShutDown = true;
            if (sessHandler != null) { try { SystemEvents.SessionEnding -= sessHandler; } catch { } }
            if (pollTimer != null) { pollTimer.Stop(); pollTimer.Dispose(); }
            if (controlsForm != null && !controlsForm.IsDisposed) controlsForm.Close();
            if (minMemForm != null && !minMemForm.IsDisposed) minMemForm.Close();
            if (supportForm != null && !supportForm.IsDisposed) supportForm.Close();
            if (healthForm != null && !healthForm.IsDisposed) healthForm.Close();
            if (manualForm != null && !manualForm.IsDisposed) manualForm.Close();
            if (aiForm != null && !aiForm.IsDisposed) aiForm.Close();
            if (bugForm != null && !bugForm.IsDisposed) bugForm.Close();
            if (activeAlert != null && !activeAlert.IsDisposed) activeAlert.Close();
            if (activeChargeAlert != null && !activeChargeAlert.IsDisposed) activeChargeAlert.Close();
            if (userExit && profile.PowerSaverActive) RestoreNormalSync();
            if (trayIcon != null) { trayIcon.Visible = false; if (trayIcon.Icon != null) trayIcon.Icon.Dispose(); trayIcon.Dispose(); }
            if (boldFont != null) boldFont.Dispose();
            if (showReg != null) showReg.Unregister(null); if (manReg != null) manReg.Unregister(null); if (exitReg != null) exitReg.Unregister(null);
            if (showEv != null) showEv.Dispose(); if (manEv != null) manEv.Dispose(); if (exitEv != null) exitEv.Dispose(); if (uiInvoker != null) uiInvoker.Dispose();
            Application.Exit();
        }

        private void BuildTrayMenu()
        {
            menu = new ContextMenuStrip(); menu.Opening += OnMenuOpening;
            headerItem = new ToolStripMenuItem("System Controls v" + Program.AppVersion + " (" + NativeHardware.CpuName + ")") { Enabled = false }; menu.Items.Add(headerItem);
            statusItem = new ToolStripMenuItem("Status: Loading...") { Enabled = false }; menu.Items.Add(statusItem);
            menu.Items.Add(new ToolStripSeparator());

            toggleItem = new ToolStripMenuItem("Turn Power Saver ON"); boldFont = new Font(toggleItem.Font, FontStyle.Bold); toggleItem.Font = boldFont;
            toggleItem.Click += delegate { if (profile.PowerSaverActive) RestoreNormalAsync(); else ApplyPowerSaverAsync(false); }; menu.Items.Add(toggleItem);

            ToolStripMenuItem liveItem = new ToolStripMenuItem("Live System Info (Popup / Full Controls)"); liveItem.Click += delegate { ShowControls(profile.LiveStatsWindowedDefault); }; menu.Items.Add(liveItem);
            ToolStripMenuItem fullItem = new ToolStripMenuItem("Open Full-Screen Control Center"); fullItem.Click += delegate { ShowControls(true); }; menu.Items.Add(fullItem);
            liveViewModeItem = new ToolStripMenuItem("Always Open Live Stats in Full-Screen") { CheckOnClick = true, Checked = profile.LiveStatsWindowedDefault };
            liveViewModeItem.Click += delegate { profile.LiveStatsWindowedDefault = liveViewModeItem.Checked; profile.Save(); }; menu.Items.Add(liveViewModeItem);

            menu.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem minMemOpenItem = new ToolStripMenuItem("MinMem — Smart RAM Optimizer..."); minMemOpenItem.Click += delegate { ShowMinMem(); }; menu.Items.Add(minMemOpenItem);
            ToolStripMenuItem minMemNowItem = new ToolStripMenuItem("MinMem — Optimize RAM Now"); minMemNowItem.Click += delegate { OptimizeRamAsync(true); }; menu.Items.Add(minMemNowItem);
            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem healthItem = new ToolStripMenuItem("Battery Health & Diagnostics"); healthItem.Click += delegate { ShowHealth(); }; menu.Items.Add(healthItem);
            ToolStripMenuItem aiItem = new ToolStripMenuItem("Ask AI / Find a Feature..."); aiItem.Click += delegate { ShowAi(); }; menu.Items.Add(aiItem);
            menu.Items.Add(new ToolStripSeparator());

            refreshRateMenu = new ToolStripMenuItem("Screen Refresh Rate"); menu.Items.Add(refreshRateMenu);
            brightnessMenu = new ToolStripMenuItem("Screen Brightness & Display");
            foreach (int lvl in new int[] { 20, 30, 50, 75, 100 }) { int c = lvl; ToolStripMenuItem bi = new ToolStripMenuItem(c + "%"); bi.Click += delegate { NativeHardware.SetBrightness(c); }; brightnessMenu.DropDownItems.Add(bi); }
            brightnessMenu.DropDownItems.Add(new ToolStripSeparator());
            ToolStripMenuItem offItem = new ToolStripMenuItem("Turn Screen Off Now"); offItem.Click += delegate { NativeHardware.TurnOffDisplayNow(); }; brightnessMenu.DropDownItems.Add(offItem);
            menu.Items.Add(brightnessMenu);

            powerCareMenu = new ToolStripMenuItem("Power & Battery Care");
            chargeLimitMenu = new ToolStripMenuItem("Battery Charging Limit & Alarm");
            chargeOffItem = new ToolStripMenuItem("Off (No Limit / No Alarm)"); chargeOffItem.Click += delegate { SetChargeLimit(0, profile.ChargeAlarmSound); }; chargeLimitMenu.DropDownItems.Add(chargeOffItem);
            chargeLimitMenu.DropDownItems.Add(new ToolStripSeparator());
            charge70Item = new ToolStripMenuItem("70% Upper Limit"); charge70Item.Click += delegate { SetChargeLimit(70, profile.ChargeAlarmSound); }; chargeLimitMenu.DropDownItems.Add(charge70Item);
            charge80Item = new ToolStripMenuItem("80% Upper Limit"); charge80Item.Click += delegate { SetChargeLimit(80, profile.ChargeAlarmSound); }; chargeLimitMenu.DropDownItems.Add(charge80Item);
            charge90Item = new ToolStripMenuItem("90% Upper Limit"); charge90Item.Click += delegate { SetChargeLimit(90, profile.ChargeAlarmSound); }; chargeLimitMenu.DropDownItems.Add(charge90Item);
            chargeCustomItem = new ToolStripMenuItem("Custom Limit..."); chargeCustomItem.Click += delegate { OpenCustomChargeDialog(); }; chargeLimitMenu.DropDownItems.Add(chargeCustomItem);
            chargeLimitMenu.DropDownItems.Add(new ToolStripSeparator());
            chargeSoundItem = new ToolStripMenuItem("Play Audible Alarm Chime") { CheckOnClick = true, Checked = profile.ChargeAlarmSound };
            chargeSoundItem.Click += delegate { profile.ChargeAlarmSound = chargeSoundItem.Checked; profile.Save(); }; chargeLimitMenu.DropDownItems.Add(chargeSoundItem);
            powerCareMenu.DropDownItems.Add(chargeLimitMenu);

            boostMenu = new ToolStripMenuItem(NativeHardware.IsAmdCpu ? "Eco CPU Boost Mode" : "Eco CPU Boost Mode (AMD Ryzen Only)") { Enabled = NativeHardware.IsAmdCpu };
            AddBoostOpt("Disabled (Coolest)", 0); AddBoostOpt("Efficient Enabled", 4); AddBoostOpt("Aggressive (Full)", 2);
            powerCareMenu.DropDownItems.Add(boostMenu);

            autoEco20Item = new ToolStripMenuItem("Auto Eco Mode at 20% Battery") { CheckOnClick = true, Checked = profile.AutoEcoAt20Percent };
            autoEco20Item.Click += delegate { profile.AutoEcoAt20Percent = autoEco20Item.Checked; profile.Save(); }; powerCareMenu.DropDownItems.Add(autoEco20Item);
            powerCareMenu.DropDownItems.Add(new ToolStripSeparator());

            resleepItem = new ToolStripMenuItem(NativeHardware.HasAmdDiscreteGpu ? "Clean dGPU Pollers & Enforce Eco" : "Clean dGPU Pollers (AMD dGPU Only)") { Enabled = NativeHardware.HasAmdDiscreteGpu };
            resleepItem.Click += delegate { CleanPollersAndEnforceEcoAsync(); }; powerCareMenu.DropDownItems.Add(resleepItem);

            scanItem = new ToolStripMenuItem("Run 3-Day Safe Profile Scan") { Enabled = NativeHardware.HasAmdDiscreteGpu };
            scanItem.Click += delegate { RunThreeDayScan(true); }; powerCareMenu.DropDownItems.Add(scanItem);

            learnedItem = new ToolStripMenuItem("Reset Learned List") { Enabled = NativeHardware.HasAmdDiscreteGpu };
            learnedItem.Click += delegate { profile.ClearLearnedLists(); trayIcon.ShowBalloonTip(3000, "System Controls", "Learned list cleared.", ToolTipIcon.Info); }; powerCareMenu.DropDownItems.Add(learnedItem);
            menu.Items.Add(powerCareMenu);
            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem compatItem = new ToolStripMenuItem("Hardware Compatibility Status..."); compatItem.Click += delegate { ShowCompatibilityNoticeDialog(); }; menu.Items.Add(compatItem);
            ToolStripMenuItem manItem = new ToolStripMenuItem("User Manual & System Requirements (F1)"); manItem.Click += delegate { ShowManual(); }; menu.Items.Add(manItem);
            ToolStripMenuItem supportItem = new ToolStripMenuItem("Support / Donate & GitHub (@" + Program.CreatorHandle + ")..."); supportItem.Click += delegate { ShowSupport(); }; menu.Items.Add(supportItem);
            ToolStripMenuItem bugItem = new ToolStripMenuItem("Report a Bug..."); bugItem.Click += delegate { ShowBug(); }; menu.Items.Add(bugItem);
            menu.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem exitItem = new ToolStripMenuItem("Exit System Controls"); exitItem.Click += delegate { GracefulShutdown(true); }; menu.Items.Add(exitItem);

            trayIcon = new NotifyIcon { ContextMenuStrip = menu, Icon = TrayIconRenderer.CreateStatusIcon(profile.PowerSaverActive, false), Text = "System Controls v" + Program.AppVersion, Visible = true };
            lastIconSaver = profile.PowerSaverActive;
            trayIcon.MouseClick += delegate (object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) { if (profile.PowerSaverActive) RestoreNormalAsync(); else ApplyPowerSaverAsync(false); }
                else if (e.Button == MouseButtons.Middle) ShowQuickToast();
            };
        }

        private void AddBoostOpt(string t, int v) { ToolStripMenuItem i = new ToolStripMenuItem(t) { Tag = v }; i.Click += delegate { profile.EcoCpuBoostMode = v; profile.Save(); if (profile.PowerSaverActive) ThreadPool.QueueUserWorkItem(delegate { ApplyPowerCfgClamps(true); }); }; boostMenu.DropDownItems.Add(i); }

        private void SetChargeLimit(int pct, bool snd)
        {
            profile.ChargeLimitPercent = pct; profile.ChargeAlarmSound = snd; profile.Save();
            chargeDismissed = false; chargeSnoozeUntil = DateTime.MinValue; lastChargeAlarm = DateTime.MinValue;
            if (activeChargeAlert != null && !activeChargeAlert.IsDisposed) activeChargeAlert.Close();
            ThreadPool.QueueUserWorkItem(delegate
            {
                bool hw = NativeHardware.TrySetHardwareChargeLimit(pct);
                InvokeOnUi(delegate { trayIcon.ShowBalloonTip(3000, pct <= 0 ? "Charging Limit Off" : ("Charging Limit: " + pct + "%"), pct <= 0 ? "Alarm disabled." : (hw ? "BIOS cutoff + alarm active." : "Alarm active at " + pct + "%."), ToolTipIcon.Info); });
            });
        }

        private void OpenCustomChargeDialog() { using (CustomChargeLimitForm d = new CustomChargeLimitForm(profile.ChargeLimitPercent, profile.ChargeAlarmSound)) if (d.ShowDialog() == DialogResult.OK) SetChargeLimit(d.SelectedLimitPercent, d.SelectedAlarmSound); }

        private void ShowQuickToast()
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                BatterySnapshot b = NativeHardware.GetBatterySnapshot(); int st = NativeHardware.GetDiscreteGpuPowerState(), hz = NativeHardware.GetRefreshRate();
                MinMemSnapshot mem = MinMemEngine.GetSnapshot();
                string g = !NativeHardware.HasAmdDiscreteGpu ? "iGPU" : ((st == 4) ? "D3cold (0W)" : (st == 1 ? "D0 Awake (~8W)" : "Idle"));
                string w = b.Discharging ? ("Draw: " + b.DischargeWatts.ToString("0.00") + " W") : (b.Charging ? ("+" + b.ChargeWatts.ToString("0.0") + " W") : "AC");
                InvokeOnUi(delegate { trayIcon.ShowBalloonTip(3500, "System Controls Status", string.Format("Eco: {0} | {1}Hz | GPU: {2} | {3} | RAM: {4}%", profile.PowerSaverActive ? "ON" : "OFF", hz, g, w, mem.LoadPercent), ToolTipIcon.Info); });
            });
        }

        private void OnMenuOpening(object sender, CancelEventArgs e)
        {
            int curHz = NativeHardware.GetRefreshRate(), st = NativeHardware.GetDiscreteGpuPowerState();
            string gpuLabel = !NativeHardware.HasAmdDiscreteGpu ? "iGPU" : (st == 4 ? "D3cold" : (st == 1 ? "D0 Awake" : "Idle"));
            statusItem.Text = string.Format("Mode: {0} | {1}Hz | GPU: {2}", profile.PowerSaverActive ? "ON" : "OFF", curHz, gpuLabel);
            toggleItem.Text = profile.PowerSaverActive ? ("Turn Power Saver OFF (" + NativeHardware.GetMaxRefreshRate() + "Hz)") : "Turn Power Saver ON";
            liveViewModeItem.Checked = profile.LiveStatsWindowedDefault;
            int lim = profile.ChargeLimitPercent;
            chargeLimitMenu.Text = lim > 0 ? ("Battery Charging Limit (" + lim + "% Active)") : "Battery Charging Limit & Alarm (Off)";
            chargeOffItem.Checked = (lim == 0); charge70Item.Checked = (lim == 70); charge80Item.Checked = (lim == 80); charge90Item.Checked = (lim == 90);
            chargeCustomItem.Checked = (lim > 0 && lim != 70 && lim != 80 && lim != 90); chargeSoundItem.Checked = profile.ChargeAlarmSound;
            learnedItem.Text = "Reset Learned List (" + profile.GetSuppressCount() + ")"; autoEco20Item.Checked = profile.AutoEcoAt20Percent;
            foreach (ToolStripMenuItem i in boostMenu.DropDownItems) i.Checked = (i.Tag is int && (int)i.Tag == profile.EcoCpuBoostMode);

            refreshRateMenu.DropDownItems.Clear();
            foreach (int r in NativeHardware.RefreshSupportedRates()) { int cr = r; ToolStripMenuItem ri = new ToolStripMenuItem(cr + " Hz") { Checked = (cr == curHz) }; ri.Click += delegate { NativeHardware.SetRefreshRate(cr); }; refreshRateMenu.DropDownItems.Add(ri); }
            refreshRateMenu.DropDownItems.Add(new ToolStripSeparator());
            ToolStripMenuItem ah = new ToolStripMenuItem("Auto-Switch Hz on AC / Battery") { Checked = profile.AutoSwitchHz }; ah.Click += delegate { profile.AutoSwitchHz = !profile.AutoSwitchHz; profile.Save(); }; refreshRateMenu.DropDownItems.Add(ah);
        }

        private void ShowControls(bool full) { if (controlsForm != null && !controlsForm.IsDisposed) { controlsForm.SwitchViewMode(full); controlsForm.BringToFront(); controlsForm.Activate(); return; } controlsForm = new SystemControlsForm(profile, ExecuteActionById, delegate (int p) { SetChargeLimit(p, profile.ChargeAlarmSound); }); controlsForm.SwitchViewMode(full); controlsForm.Show(); }
        private void ShowMinMem() { if (minMemForm != null && !minMemForm.IsDisposed) { minMemForm.BringToFront(); minMemForm.Activate(); return; } minMemForm = new MinMemForm(profile); minMemForm.Show(); }
        private void ShowSupport() { if (supportForm != null && !supportForm.IsDisposed) { supportForm.BringToFront(); supportForm.Activate(); return; } supportForm = new SupportCreatorForm(); supportForm.Show(); }
        private void ShowHealth() { if (healthForm != null && !healthForm.IsDisposed) { healthForm.BringToFront(); healthForm.Activate(); return; } healthForm = new BatteryHealthForm(delegate { return profile.ChargeLimitPercent; }, OpenCustomChargeDialog); healthForm.Show(); }
        private void ShowManual() { if (manualForm != null && !manualForm.IsDisposed) { manualForm.BringToFront(); manualForm.Activate(); return; } manualForm = new UserManualForm(); manualForm.Show(); }
        private void ShowAi() { if (aiForm != null && !aiForm.IsDisposed) { aiForm.BringToFront(); aiForm.Activate(); return; } aiForm = new AiAssistantForm(ExecuteActionById); aiForm.Show(); }
        private void ShowBug() { if (bugForm != null && !bugForm.IsDisposed) { bugForm.BringToFront(); bugForm.Activate(); return; } bugForm = new BugReportForm(profile); bugForm.Show(); }

        private void CleanPollersAndEnforceEcoAsync()
        {
            if (isTransitioning || !NativeHardware.HasAmdDiscreteGpu) return;
            isTransitioning = true;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { EnforceUlpsRegistry(); SuppressLearnedProcesses(); ApplyPowerCfgClamps(true); graceUntil = DateTime.Now.AddSeconds(15); dgpuAwakeSinceUtc = DateTime.MaxValue; }
                finally { isTransitioning = false; InvokeOnUi(delegate { UpdateTrayIconAndTip(profile.PowerSaverActive, false, NativeHardware.GetDiscreteGpuPowerState()); }); }
            });
        }

        private void ApplyPowerSaverAsync(bool silentStartup)
        {
            if (isTransitioning) return; isTransitioning = true;
            profile.PowerSaverActive = true;
            if (!silentStartup) { int b = NativeHardware.GetBrightness(); if (b >= 0) profile.PrevBrightness = b; }
            profile.Save();
            UpdateTrayIconAndTip(true, false, NativeHardware.GetDiscreteGpuPowerState());

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    if (!silentStartup)
                    {
                        string outStr = RunCmdCapture("powercfg", "/getactivescheme");
                        Match m = Regex.Match(outStr, @"([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})");
                        if (m.Success) { profile.PrevSchemeGuid = m.Groups[1].Value; profile.Save(); }
                    }
                    if (NativeHardware.HasAmdDiscreteGpu)
                    {
                        BindStudyAppsToIgpu();
                        EnforceUlpsRegistry();
                        SuppressLearnedProcesses();
                    }
                    ApplyPowerCfgClamps(true);

                    bool onAc = (SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Online);
                    if (profile.AutoSwitchHz && NativeHardware.GetRefreshRate() > 0)
                        NativeHardware.SetRefreshRate(onAc ? NativeHardware.GetMaxRefreshRate() : NativeHardware.GetMinRefreshRate());
                    if (!onAc && NativeHardware.GetBrightness() > 30) NativeHardware.SetBrightness(30);

                    graceUntil = DateTime.Now.AddSeconds(15);
                    dgpuAwakeSinceUtc = DateTime.MaxValue;
                }
                finally { isTransitioning = false; InvokeOnUi(delegate { int st = NativeHardware.GetDiscreteGpuPowerState(); UpdateTrayIconAndTip(true, st == 1, st); }); }
            });
        }

        private void RestoreNormalAsync()
        {
            if (isTransitioning) return; isTransitioning = true;
            profile.PowerSaverActive = false; profile.Save();
            UpdateTrayIconAndTip(false, false, 0);
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { RestoreNormalSync(); }
                finally { isTransitioning = false; InvokeOnUi(delegate { UpdateTrayIconAndTip(false, false, NativeHardware.GetDiscreteGpuPowerState()); }); }
            });
        }

        private void RestoreNormalSync()
        {
            profile.PowerSaverActive = false; profile.Save();
            ApplyPowerCfgClamps(false);
            NativeHardware.SetBrightness(profile.PrevBrightness > 0 ? profile.PrevBrightness : 70);
            if (profile.AutoSwitchHz && NativeHardware.GetRefreshRate() > 0) NativeHardware.SetRefreshRate(NativeHardware.GetMaxRefreshRate());
        }

        private static bool IsWorkstationLocked() { Process[] p = Process.GetProcessesByName("LogonUI"); bool l = p.Length > 0; foreach (Process x in p) x.Dispose(); return l; }

        private void OnPollTick(object sender, EventArgs e)
        {
            if (isTransitioning) return;
            tickCounter++;
            DateTime nowUtc = DateTime.UtcNow;
            double gap = (nowUtc - lastTickUtc).TotalSeconds;
            lastTickUtc = nowUtc;

            if (gap > 15 && profile.PowerSaverActive && NativeHardware.HasAmdDiscreteGpu) CleanPollersAndEnforceEcoAsync();

            if (tickCounter % 10 == 0 && (nowUtc - lastMinMemAutoUtc).TotalMinutes >= 2)
            {
                bool runInterval = (profile.MinMemIntervalMinutes > 0 && (nowUtc - lastMinMemAutoUtc).TotalMinutes >= profile.MinMemIntervalMinutes);
                bool runThreshold = false;
                if (profile.MinMemAutoThresholdOn && (nowUtc - lastMinMemAutoUtc).TotalMinutes >= 5)
                {
                    MinMemSnapshot ms = MinMemEngine.GetSnapshot();
                    if (ms.LoadPercent >= profile.MinMemThresholdPercent) runThreshold = true;
                }
                if (runInterval || runThreshold)
                {
                    lastMinMemAutoUtc = nowUtc;
                    OptimizeRamAsync(false);
                }
            }

            PowerStatus ps = SystemInformation.PowerStatus;
            bool isAc = (ps.PowerLineStatus == PowerLineStatus.Online);
            int pct = (ps.BatteryLifePercent <= 1.0f && ps.BatteryLifePercent >= 0f) ? (int)Math.Round(ps.BatteryLifePercent * 100.0) : -1;

            if (!isAc || (profile.ChargeLimitPercent > 0 && pct > 0 && pct <= profile.ChargeLimitPercent - 3)) chargeDismissed = false;
            if (profile.ChargeLimitPercent > 0 && isAc && pct >= profile.ChargeLimitPercent && (ps.BatteryChargeStatus & BatteryChargeStatus.Charging) != 0)
            {
                if (!chargeDismissed && DateTime.Now > chargeSnoozeUntil && (DateTime.Now - lastChargeAlarm).TotalSeconds >= 60)
                {
                    lastChargeAlarm = DateTime.Now;
                    if (profile.ChargeAlarmSound) { try { SystemSounds.Exclamation.Play(); } catch { } }
                    if (activeChargeAlert == null || activeChargeAlert.IsDisposed)
                    {
                        activeChargeAlert = new ChargeAlertForm(pct, profile.ChargeLimitPercent, delegate { chargeSnoozeUntil = DateTime.Now.AddMinutes(15); }, delegate { chargeDismissed = true; }, delegate { SetChargeLimit(0, profile.ChargeAlarmSound); });
                        activeChargeAlert.Show();
                    }
                }
            }

            if (profile.AutoEcoAt20Percent && !isAc && pct > 0 && pct <= 20 && !profile.PowerSaverActive) { ApplyPowerSaverAsync(false); return; }
            if (tickCounter % 100 == 0 && NativeHardware.HasAmdDiscreteGpu) RunThreeDayScan(false);

            if (profile.PowerSaverActive)
            {
                if (isAc != lastAcState)
                {
                    lastAcState = isAc;
                    if (profile.AutoSwitchHz && NativeHardware.GetRefreshRate() > 0) NativeHardware.SetRefreshRate(isAc ? NativeHardware.GetMaxRefreshRate() : NativeHardware.GetMinRefreshRate());
                    if (isAc) NativeHardware.SetBrightness(profile.PrevBrightness > 0 ? profile.PrevBrightness : 70);
                    else { int b = NativeHardware.GetBrightness(); if (b > 30) { profile.PrevBrightness = b; profile.Save(); NativeHardware.SetBrightness(30); } }
                    ThreadPool.QueueUserWorkItem(delegate { ApplyPowerCfgClamps(true); });
                }

                if (!NativeHardware.HasAmdDiscreteGpu)
                {
                    UpdateTrayIconAndTip(true, false, 0);
                    return;
                }

                int st = NativeHardware.GetDiscreteGpuPowerState();
                bool awake = (st == 1);
                if (!awake) { dgpuAwakeSinceUtc = DateTime.MaxValue; UpdateTrayIconAndTip(true, false, st); }
                else
                {
                    if (dgpuAwakeSinceUtc == DateTime.MaxValue) dgpuAwakeSinceUtc = nowUtc;
                    double sec = (nowUtc - dgpuAwakeSinceUtc).TotalSeconds;
                    UpdateTrayIconAndTip(true, sec >= 8, st);

                    if (sec >= 15 && DateTime.Now > graceUntil && !isScanning && !IsWorkstationLocked())
                    {
                        isScanning = true;
                        ThreadPool.QueueUserWorkItem(delegate
                        {
                            try
                            {
                                string culprit = DetectWakingProcess();
                                ProcessVerdict v = CriticalityAdvisor.EvaluateAndHandle(culprit);
                                if (profile.ContainsSuppress(culprit) && v.CanAutoKill) { SuppressLearnedProcesses(); graceUntil = DateTime.Now.AddSeconds(20); dgpuAwakeSinceUtc = DateTime.MaxValue; return; }
                                if (!profile.ContainsMuted(culprit) && (DateTime.Now - lastAlertTime).TotalSeconds >= 60)
                                {
                                    lastAlertTime = DateTime.Now;
                                    InvokeOnUi(delegate
                                    {
                                        if (activeAlert != null && !activeAlert.IsDisposed) return;
                                        activeAlert = new WakeAlertForm(v, delegate (ProcessVerdict vd, bool prim, bool dsa)
                                        {
                                            if (dsa) { if (vd.CanAutoKill) profile.AddSuppress(vd.ProcessName); else profile.AddMuted(vd.ProcessName); profile.Save(); }
                                            if (prim) { if (vd.CanAutoKill) CriticalityAdvisor.SafeTerminatePoller(vd.ProcessName); CleanPollersAndEnforceEcoAsync(); }
                                        });
                                        activeAlert.Show();
                                    });
                                }
                            }
                            finally { isScanning = false; }
                        });
                    }
                }
            }
            else
            {
                dgpuAwakeSinceUtc = DateTime.MaxValue;
                if (isAc != lastAcState) { lastAcState = isAc; if (profile.AutoSwitchHz && NativeHardware.GetRefreshRate() > 0) NativeHardware.SetRefreshRate(isAc ? NativeHardware.GetMaxRefreshRate() : NativeHardware.GetMinRefreshRate()); }
                UpdateTrayIconAndTip(false, false, NativeHardware.GetDiscreteGpuPowerState());
            }
        }

        private void RunThreeDayScan(bool manual)
        {
            if (!manual && (DateTime.UtcNow - profile.LastThreeDayScanUtc).TotalDays < 3.0) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                profile.LastThreeDayScanUtc = DateTime.UtcNow;
                Process[] all = null;
                try { all = Process.GetProcesses(); foreach (Process p in all) { try { if (CriticalityAdvisor.IsAllowlistedPoller(p.ProcessName)) profile.AddSuppress(p.ProcessName); } catch { } } }
                catch { }
                finally { if (all != null) foreach (Process p in all) p.Dispose(); }
                profile.Save();
                if (profile.PowerSaverActive) SuppressLearnedProcesses();
                if (manual) InvokeOnUi(delegate { trayIcon.ShowBalloonTip(3000, "3-Day Safe Scan Complete", "Background poller profile updated safely.", ToolTipIcon.Info); });
            });
        }

        private string DetectWakingProcess()
        {
            if (NativeHardware.HasPhysicalExternalMonitor()) return "External_HDMI_DP_Display";
            foreach (string proc in profile.GetSuppressSnapshot()) { Process[] ps = Process.GetProcessesByName(proc); bool r = ps.Length > 0; foreach (Process p in ps) p.Dispose(); if (r) return proc; }
            try
            {
                PerformanceCounterCategory cat = new PerformanceCounterCategory("GPU Engine");
                InstanceDataCollectionCollection s1 = cat.ReadCategory(); Thread.Sleep(150); InstanceDataCollectionCollection s2 = cat.ReadCategory();
                if (s1.Contains("Running Time") && s2.Contains("Running Time"))
                {
                    InstanceDataCollection c1 = s1["Running Time"], c2 = s2["Running Time"];
                    int dwmPid = -1; Process[] dwms = Process.GetProcessesByName("dwm"); if (dwms.Length > 0) dwmPid = dwms[0].Id; foreach (Process d in dwms) d.Dispose();
                    string igpuLuid = ""; long maxDwm = -1;
                    if (dwmPid > 0) foreach (string k in c2.Keys) { Match m = Regex.Match(k, "pid_" + dwmPid + "_(luid_0x[0-9a-fA-F]+_0x[0-9a-fA-F]+)"); if (m.Success && c2[k].RawValue > maxDwm) { maxDwm = c2[k].RawValue; igpuLuid = m.Groups[1].Value; } }
                    if (!string.IsNullOrEmpty(igpuLuid))
                        foreach (string k in c2.Keys)
                        {
                            if (!c1.Contains(k) || c2[k].RawValue <= c1[k].RawValue) continue;
                            Match pm = Regex.Match(k, @"pid_(\d+)_(luid_0x[0-9a-fA-F]+_0x[0-9a-fA-F]+)");
                            if (pm.Success) { int pid = int.Parse(pm.Groups[1].Value); if (pid > 4 && !pm.Groups[2].Value.Equals(igpuLuid, StringComparison.OrdinalIgnoreCase)) { try { using (Process p = Process.GetProcessById(pid)) if (p != null && !p.ProcessName.Equals("dwm", StringComparison.OrdinalIgnoreCase) && !p.ProcessName.Equals("SystemControls", StringComparison.OrdinalIgnoreCase)) return p.ProcessName; } catch { } } }
                        }
                }
            }
            catch { }
            return "AMDRSServ";
        }

        private void BindStudyAppsToIgpu()
        {
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), pfx = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), la = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            foreach (string e in new string[] { Path.Combine(pf, @"Mozilla Firefox\firefox.exe"), Path.Combine(pfx, @"Mozilla Firefox\firefox.exe"), Path.Combine(pf, @"Zen Browser\zen.exe"), Path.Combine(la, @"Programs\Zen Browser\zen.exe"), Path.Combine(pf, @"Xournal++\bin\xournalpp.exe"), Path.Combine(la, @"Programs\Xournal++\bin\xournalpp.exe") })
                NativeHardware.BindExecutableToIgpu(e);
        }

        private void SuppressLearnedProcesses()
        {
            foreach (string name in profile.GetSuppressSnapshot())
                CriticalityAdvisor.SafeTerminatePoller(name);
        }

        private void EnforceUlpsRegistry()
        {
            try
            {
                using (RegistryKey bk = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}", true))
                    if (bk != null) foreach (string sub in bk.GetSubKeyNames())
                        using (RegistryKey sk = bk.OpenSubKey(sub, true))
                            if (sk != null && sk.GetValue("DriverDesc") != null && sk.GetValue("DriverDesc").ToString().IndexOf("Radeon", StringComparison.OrdinalIgnoreCase) >= 0)
                            { sk.SetValue("EnableUlps", 1, RegistryValueKind.DWord); sk.SetValue("EnableUlps_NA", 0, RegistryValueKind.DWord); }
            }
            catch { }
        }

        private void ApplyPowerCfgClamps(bool enable)
        {
            if (enable)
            {
                RunCmd("powercfg", "/setactive " + BalancedSchemeGuid);
                RunCmd("powercfg", "/setdcvalueindex " + BalancedSchemeGuid + " SUB_ENERGYSAVER ESBATTTHRESHOLD 100");
                RunCmd("powercfg", "/setoverlayscheme 961cc777-2547-4f9d-8174-7d86181b8a7a");
                if (NativeHardware.HasAmdDiscreteGpu)
                {
                    RunCmd("powercfg", "/setacvalueindex " + BalancedSchemeGuid + " 501a4d13-42af-4429-9fd1-a8218c268e20 ee12f906-d277-404b-b6da-e5fa1a576df5 1");
                    RunCmd("powercfg", "/setdcvalueindex " + BalancedSchemeGuid + " 501a4d13-42af-4429-9fd1-a8218c268e20 ee12f906-d277-404b-b6da-e5fa1a576df5 1");
                }
                if (NativeHardware.IsAmdCpu)
                {
                    RunCmd("powercfg", "/setdcvalueindex " + BalancedSchemeGuid + " 54533251-82be-4824-96c1-47b60b740d00 be337238-0d82-4146-a960-4f3749d470c7 " + profile.EcoCpuBoostMode);
                    RunCmd("powercfg", "/setdcvalueindex " + BalancedSchemeGuid + " 54533251-82be-4824-96c1-47b60b740d00 893dee8e-2bef-41e0-89c6-b55d0929964c 5");
                    RunCmd("powercfg", "/setdcvalueindex " + BalancedSchemeGuid + " 54533251-82be-4824-96c1-47b60b740d00 bc5038f7-23e0-4960-96da-33abaf5935ec 75");
                }
                RunCmd("powercfg", "/setdcvalueindex " + BalancedSchemeGuid + " 19cbb8fa-5279-450e-9fac-8a3d5fedd0c1 12bbebe6-58d6-4636-95bb-3217ef867c1a 2");
                RunCmd("powercfg", "/setactive " + BalancedSchemeGuid);
            }
            else
            {
                RunCmd("powercfg", "/setdcvalueindex " + BalancedSchemeGuid + " SUB_ENERGYSAVER ESBATTTHRESHOLD 20");
                RunCmd("powercfg", "/setoverlayscheme 00000000-0000-0000-0000-000000000000");
                if (NativeHardware.HasAmdDiscreteGpu)
                    RunCmd("powercfg", "/setacvalueindex " + BalancedSchemeGuid + " 501a4d13-42af-4429-9fd1-a8218c268e20 ee12f906-d277-404b-b6da-e5fa1a576df5 0");
                if (NativeHardware.IsAmdCpu)
                {
                    RunCmd("powercfg", "/setdcvalueindex " + BalancedSchemeGuid + " 54533251-82be-4824-96c1-47b60b740d00 be337238-0d82-4146-a960-4f3749d470c7 2");
                    RunCmd("powercfg", "/setdcvalueindex " + BalancedSchemeGuid + " 54533251-82be-4824-96c1-47b60b740d00 bc5038f7-23e0-4960-96da-33abaf5935ec 100");
                }
                RunCmd("powercfg", "/setdcvalueindex " + BalancedSchemeGuid + " 19cbb8fa-5279-450e-9fac-8a3d5fedd0c1 12bbebe6-58d6-4636-95bb-3217ef867c1a 0");
                RunCmd("powercfg", "/setactive " + (string.IsNullOrEmpty(profile.PrevSchemeGuid) ? BalancedSchemeGuid : profile.PrevSchemeGuid));
            }
        }

        private void UpdateTrayIconAndTip(bool saverOn, bool badge, int st)
        {
            bool nb = (saverOn && badge && NativeHardware.HasAmdDiscreteGpu);
            if (trayIcon.Icon == null || lastIconSaver != saverOn || lastIconBadge != nb)
            {
                Icon old = trayIcon.Icon; trayIcon.Icon = TrayIconRenderer.CreateStatusIcon(saverOn, nb); if (old != null) old.Dispose();
                lastIconSaver = saverOn; lastIconBadge = nb;
            }
            string gpuTxt = !NativeHardware.HasAmdDiscreteGpu ? "iGPU" : (st == 4 ? "D3cold" : (st == 1 ? "D0 Awake" : "Idle"));
            string tip = string.Format("System Controls: {0} | {1}Hz | {2}", saverOn ? "ON" : "OFF", NativeHardware.GetRefreshRate(), gpuTxt);
            if (tip.Length > 63) tip = tip.Substring(0, 63);
            if (trayIcon.Text != tip) trayIcon.Text = tip;
        }

        private static void RunCmd(string exe, string args) { try { using (Process p = Process.Start(new ProcessStartInfo(exe, args) { CreateNoWindow = true, UseShellExecute = false })) p.WaitForExit(3000); } catch { } }
        private static string RunCmdCapture(string exe, string args) { try { using (Process p = Process.Start(new ProcessStartInfo(exe, args) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })) { string o = p.StandardOutput.ReadToEnd(); p.WaitForExit(3000); return o; } } catch { return ""; } }
    }
}

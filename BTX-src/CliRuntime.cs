using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace BTX
{
    // -------------------------------------------------------------------------
    // Windows Job Object: guarantees child processes (and their children) die when
    // we stop or close the job. No orphaned node / cmd / claude processes.
    // -------------------------------------------------------------------------
    public sealed class ProcessJobObject : IDisposable
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateJobObject(IntPtr lpJobAttributes, string lpName);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetInformationJobObject(IntPtr hJob, int jobObjectInfoClass, IntPtr lpJobObjectInfo, uint cbJobObjectInfoLength);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AssignProcessToJobObject(IntPtr hJob, IntPtr hProcess);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        [StructLayout(LayoutKind.Sequential)]
        private struct JOBOBJECT_BASIC_LIMIT_INFORMATION
        {
            public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass, SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct IO_COUNTERS
        {
            public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount;
            public ulong ReadTransferCount, WriteTransferCount, OtherTransferCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
            public IO_COUNTERS IoInfo;
            public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
        }

        private IntPtr handle = IntPtr.Zero;
        public ProcessJobObject()
        {
            try
            {
                handle = CreateJobObject(IntPtr.Zero, null);
                if (handle != IntPtr.Zero)
                {
                    JOBOBJECT_EXTENDED_LIMIT_INFORMATION info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
                    info.BasicLimitInformation.LimitFlags = 0x2000; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
                    int size = Marshal.SizeOf(typeof(JOBOBJECT_EXTENDED_LIMIT_INFORMATION));
                    IntPtr ptr = Marshal.AllocHGlobal(size);
                    Marshal.StructureToPtr(info, ptr, false);
                    SetInformationJobObject(handle, 9, ptr, (uint)size); // JobObjectExtendedLimitInformation = 9
                    Marshal.FreeHGlobal(ptr);
                }
            }
            catch { }
        }

        public bool Assign(Process p)
        {
            try { return handle != IntPtr.Zero && p != null && AssignProcessToJobObject(handle, p.Handle); }
            catch { return false; }
        }

        public void Dispose()
        {
            try { if (handle != IntPtr.Zero) { CloseHandle(handle); handle = IntPtr.Zero; } } catch { }
        }
    }

    // -------------------------------------------------------------------------
    // Tool discovery: resolve real native binaries (avoid .ps1 wrappers entirely)
    // -------------------------------------------------------------------------
    public class CliToolInfo
    {
        public string Id = "";
        public string Name = "";
        public bool Found;
        public string ExePath = "";       // executable to start directly
        public List<string> PrefixArgs = new List<string>(); // e.g. ["script.js"] if node is required
        public string Version = "";
        public string ResolutionNote = "";
        public string AuthStatus = "";
    }

    public static class CliDiscovery
    {
        private static Dictionary<string, CliToolInfo> cache = new Dictionary<string, CliToolInfo>();
        private static readonly object cacheLock = new object();

        public static string WindowsQuoteArg(string arg)
        {
            if (arg == null) return "\"\"";
            if (arg.Length == 0) return "\"\"";
            bool needQuotes = arg.IndexOfAny(new char[] { ' ', '\t', '\n', '\"' }) >= 0 || arg.EndsWith("\\");
            if (!needQuotes) return arg;
            StringBuilder sb = new StringBuilder();
            sb.Append('"');
            int slashes = 0;
            foreach (char c in arg)
            {
                if (c == '\\') { slashes++; continue; }
                if (c == '"')
                {
                    sb.Append('\\', slashes * 2 + 1);
                    sb.Append('"');
                }
                else
                {
                    if (slashes > 0) sb.Append('\\', slashes);
                    sb.Append(c);
                }
                slashes = 0;
            }
            if (slashes > 0) sb.Append('\\', slashes * 2);
            sb.Append('"');
            return sb.ToString();
        }

        public static string BuildArgumentString(IEnumerable<string> args)
        {
            return string.Join(" ", args.Select(WindowsQuoteArg));
        }

        public static CliToolInfo GetClaude(bool refresh = false) => FindCli("claude", "Claude Code", refresh);
        public static CliToolInfo GetCodex(bool refresh = false) => FindCli("codex", "Codex", refresh);

        public static string ResolveOnPath(string nameNoExt)
        {
            try
            {
                string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
                string[] dirs = pathEnv.Split(new char[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
                // 1. Prefer real .exe directly on PATH
                foreach (string d in dirs)
                {
                    try { string p = Path.Combine(d.Trim(), nameNoExt + ".exe"); if (File.Exists(p)) return p; } catch { }
                }
                // 2. Otherwise accept .cmd shim (we parse its body to find native exe)
                foreach (string d in dirs)
                {
                    try { string p = Path.Combine(d.Trim(), nameNoExt + ".cmd"); if (File.Exists(p)) return p; } catch { }
                }
            }
            catch { }
            return "";
        }

        private static void TryNativeCandidate(string exeCandidate, string note, ref CliToolInfo best)
        {
            if (best.Found) return;
            if (File.Exists(exeCandidate))
            {
                best.Found = true;
                best.ExePath = exeCandidate;
                best.PrefixArgs = new List<string>();
                best.ResolutionNote = note;
            }
        }

        public static CliToolInfo FindCli(string id, string displayName, bool refresh = false)
        {
            lock (cacheLock)
            {
                CliToolInfo cached;
                if (!refresh && cache.TryGetValue(id, out cached) && cached.Found) return cached;
            }

            CliToolInfo info = new CliToolInfo { Id = id, Name = displayName };
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string npmDir = Path.Combine(appData, "npm");

            if (id == "claude")
            {
                TryNativeCandidate(Path.Combine(npmDir, @"node_modules\@anthropic-ai\claude-code\bin\claude.exe"), "npm 原生 claude.exe", ref info);
                if (!info.Found)
                {
                    try
                    {
                        string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                        TryNativeCandidate(Path.Combine(localApp, @"Programs\claude\claude.exe"), "本机安装 claude.exe", ref info);
                    }
                    catch { }
                }
            }
            else if (id == "codex")
            {
                TryNativeCandidate(Path.Combine(npmDir, @"node_modules\@openai\codex\node_modules\@openai\codex-win32-x64\vendor\x86_64-pc-windows-msvc\bin\codex.exe"), "npm 原生 codex.exe", ref info);
                if (!info.Found)
                {
                    try
                    {
                        string pkgRoot = Path.Combine(npmDir, @"node_modules\@openai\codex");
                        if (Directory.Exists(pkgRoot))
                        {
                            string found = Directory.EnumerateFiles(pkgRoot, "codex.exe", SearchOption.AllDirectories).FirstOrDefault();
                            if (found != null) TryNativeCandidate(found, "codex-win32 原生可执行文件", ref info);
                        }
                    }
                    catch { }
                }
            }

            // Fallback via PATH: look for exe, or parse .cmd shim contents to locate native exe / node script
            if (!info.Found)
            {
                string onPath = ResolveOnPath(id);
                if (onPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    info.Found = true; info.ExePath = onPath; info.ResolutionNote = "PATH 原生 exe";
                }
                else if (onPath.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) && File.Exists(onPath))
                {
                    try
                    {
                        string body = File.ReadAllText(onPath);
                        string dp0 = Path.GetDirectoryName(onPath) + "\\";
                        string expanded = body.Replace("%~dp0", dp0).Replace("%dp0%", dp0).Replace("%~dp0\\", dp0).Replace("\\\\", "\\");
                        Match mExe = Regex.Match(expanded, @"[""]([^""\r\n]+\.exe)[""]");
                        if (mExe.Success && File.Exists(mExe.Groups[1].Value))
                        {
                            info.Found = true; info.ExePath = mExe.Groups[1].Value; info.ResolutionNote = "从 " + Path.GetFileName(onPath) + " 解析的原生 exe";
                        }
                        else
                        {
                            Match mJs = Regex.Match(expanded, @"[""]([^""\r\n]+\.(?:js|cjs|mjs))[""]");
                            if (mJs.Success && File.Exists(mJs.Groups[1].Value))
                            {
                                string nodePath = ResolveOnPath("node");
                                if (!string.IsNullOrEmpty(nodePath))
                                {
                                    info.Found = true; info.ExePath = nodePath;
                                    info.PrefixArgs = new List<string> { mJs.Groups[1].Value };
                                    info.ResolutionNote = "node 运行 CLI 入口脚本（无 cmd 壳）";
                                }
                            }
                            if (!info.Found)
                            {
                                // last resort: .cmd directly (CreateProcess can execute .cmd)
                                info.Found = true; info.ExePath = onPath; info.ResolutionNote = "PATH .cmd 包装（Job Object 托管进程树）";
                            }
                        }
                    }
                    catch { }
                }
            }

            if (info.Found)
            {
                info.Version = QueryVersion(info, 4000);
            }

            lock (cacheLock) { cache[id] = info; }
            return info;
        }

        private static string QueryVersion(CliToolInfo info, int timeoutMs)
        {
            try
            {
                List<string> args = new List<string>(info.PrefixArgs) { "--version" };
                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = info.ExePath,
                    Arguments = BuildArgumentString(args),
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };
                using (Process p = Process.Start(psi))
                {
                    ProcessJobObject job = new ProcessJobObject();
                    job.Assign(p);
                    System.Threading.Tasks.Task<string> tout = System.Threading.Tasks.Task.Run(() => p.StandardOutput.ReadToEnd());
                    System.Threading.Tasks.Task<string> terr = System.Threading.Tasks.Task.Run(() => p.StandardError.ReadToEnd());
                    if (p.WaitForExit(timeoutMs))
                    {
                        string v = tout.Result.Trim();
                        if (string.IsNullOrEmpty(v)) v = terr.Result.Trim();
                        job.Dispose();
                        string first = v.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
                        return first.Trim();
                    }
                    try { p.Kill(); } catch { }
                    job.Dispose();
                    return "已安装（版本查询超时）";
                }
            }
            catch (Exception ex) { return "版本查询失败: " + ex.Message; }
        }

        private static List<CliToolInfo> cachedPathTools = null;
        private static DateTime lastPathProbeUtc = DateTime.MinValue;
        private static readonly object pathProbeLock = new object();

        public static List<CliToolInfo> ProbeAllPathTools(bool force = false)
        {
            lock (pathProbeLock)
            {
                if (!force && cachedPathTools != null && (DateTime.UtcNow - lastPathProbeUtc).TotalSeconds < 30)
                    return cachedPathTools;
                List<CliToolInfo> list = new List<CliToolInfo>();
                list.Add(GetClaude(force));
                list.Add(GetCodex(force));
                foreach (string tool in new[] { "git", "gh", "docker", "node" })
                {
                    string p = ResolveOnPath(tool);
                    CliToolInfo t = new CliToolInfo { Id = tool, Name = tool, Found = !string.IsNullOrEmpty(p), ExePath = p, ResolutionNote = p.Length > 0 ? "PATH 可执行文件" : "未在 PATH 中找到" };
                    if (t.Found && !p.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase))
                    {
                        t.Version = QueryVersion(t, 2000);
                        if (tool == "gh")
                        {
                            try
                            {
                                ProcessStartInfo psi = new ProcessStartInfo { FileName = t.ExePath, Arguments = "auth status", UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
                                using (Process gp = Process.Start(psi))
                                {
                                    ProcessJobObject gjob = new ProcessJobObject();
                                    gjob.Assign(gp);
                                    System.Threading.Tasks.Task<string> gtOut = System.Threading.Tasks.Task.Run(() => gp.StandardOutput.ReadToEnd());
                                    System.Threading.Tasks.Task<string> gtErr = System.Threading.Tasks.Task.Run(() => gp.StandardError.ReadToEnd());
                                    if (gp.WaitForExit(1500))
                                    {
                                        string all = (gtOut.IsCompleted ? gtOut.Result : "") + (gtErr.IsCompleted ? gtErr.Result : "");
                                        t.AuthStatus = all.IndexOf("Logged in", StringComparison.OrdinalIgnoreCase) >= 0 ? "已登录 GitHub" : "未登录（gh auth login 可登录）";
                                    }
                                    else
                                    {
                                        try { gp.Kill(); } catch { }
                                        t.AuthStatus = "状态查询超时（不影响本地 git）";
                                    }
                                    gjob.Dispose();
                                }
                            }
                            catch { t.AuthStatus = "登录状态未知"; }
                        }
                        else t.AuthStatus = "命令可用";
                    }
                    list.Add(t);
                }
                cachedPathTools = list;
                lastPathProbeUtc = DateTime.UtcNow;
                return list;
            }
        }

        // StartInfo builder for a resolved CliToolInfo (direct native exe, or node script with no cmd wrapper)
        public static ProcessStartInfo CreateStartInfo(CliToolInfo tool, IEnumerable<string> cliArgs, string workDir)
        {
            List<string> all = new List<string>(tool.PrefixArgs);
            all.AddRange(cliArgs);
            string wd = (!string.IsNullOrEmpty(workDir) && Directory.Exists(workDir)) ? workDir : SeedData.DefaultWorkspacePath();
            ProcessStartInfo psi = new ProcessStartInfo
            {
                FileName = tool.ExePath,
                Arguments = BuildArgumentString(all),
                WorkingDirectory = wd,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                CreateNoWindow = true
            };
            return psi;
        }

        public static void KillTreeSafe(Process p, ProcessJobObject job = null)
        {
            try
            {
                if (p == null) { job?.Dispose(); return; }
                if (!p.HasExited)
                {
                    try
                    {
                        using (Process tk = Process.Start(new ProcessStartInfo
                        {
                            FileName = "taskkill.exe",
                            Arguments = "/PID " + p.Id + " /T /F",
                            UseShellExecute = false,
                            CreateNoWindow = true,
                            RedirectStandardOutput = true,
                            RedirectStandardError = true
                        }))
                        {
                            tk.WaitForExit(2500);
                        }
                    }
                    catch { }
                }
            }
            catch { }
            finally
            {
                job?.Dispose();
                try { if (p != null && !p.HasExited) p.Kill(); } catch { }
            }
        }
    }

    // -------------------------------------------------------------------------
    // Process handles (only queue raw events; NEVER touch Session/Turns here)
    // -------------------------------------------------------------------------
    public sealed class ClaudeProcessHandle
    {
        public Process Proc;
        public ProcessJobObject Job;
        public readonly object StdinLock = new object();
        public string ModelAtStart = "";
        public string EffortAtStart = "";
        public string PermissionModeAtStart = "default";
        public bool Initialized;
        public volatile bool KillIntentional;
        private ConcurrentQueue<CliEvent> inbox;
        private string sessionId;

        public ClaudeProcessHandle(ConcurrentQueue<CliEvent> inbox, string sessionId) { this.inbox = inbox; this.sessionId = sessionId; }

        public bool Alive
        {
            get { try { return Proc != null && !Proc.HasExited; } catch { return false; } }
        }

        public void WriteJson(object obj)
        {
            string line = new JavaScriptSerializer { MaxJsonLength = 20 * 1024 * 1024 }.Serialize(obj);
            WriteLine(line);
        }

        public void WriteLine(string line)
        {
            lock (StdinLock)
            {
                try
                {
                    if (!Alive) return;
                    Stream raw = Proc.StandardInput.BaseStream;
                    byte[] buf = new UTF8Encoding(false).GetBytes(line + "\n");
                    raw.Write(buf, 0, buf.Length);
                    raw.Flush();
                }
                catch { }
            }
        }

        public void SendInitialize(string reqId)
        {
            WriteJson(new { type = "control_request", request_id = reqId, request = new { subtype = "initialize", hooks = new object() } });
        }

        public void SendUserText(string text)
        {
            WriteJson(new { type = "user", message = new { role = "user", content = text } });
        }

        public void SendPermissionAllow(string requestId, string inputJson, string updatedPermissionsJson = null)
        {
            JavaScriptSerializer ser = new JavaScriptSerializer { MaxJsonLength = 20 * 1024 * 1024 };
            object inputObj = string.IsNullOrWhiteSpace(inputJson) ? new object() : ser.DeserializeObject(inputJson);
            if (string.IsNullOrEmpty(updatedPermissionsJson))
            {
                WriteJson(new { type = "control_response", response = new { subtype = "success", request_id = requestId, response = new { behavior = "allow", updatedInput = inputObj } } });
            }
            else
            {
                object permsObj = ser.DeserializeObject(updatedPermissionsJson);
                WriteJson(new { type = "control_response", response = new { subtype = "success", request_id = requestId, response = new { behavior = "allow", updatedInput = inputObj, updatedPermissions = permsObj } } });
            }
        }

        public void SendPermissionDeny(string requestId, string message)
        {
            string msg = string.IsNullOrWhiteSpace(message) ? "用户拒绝了此工具调用。" : message;
            WriteJson(new { type = "control_response", response = new { subtype = "success", request_id = requestId, response = new { behavior = "deny", message = msg } } });
        }

        public void SendInterrupt(string requestId)
        {
            WriteJson(new { type = "control_request", request_id = requestId, request = new { subtype = "interrupt" } });
        }

        public void KillTree()
        {
            KillIntentional = true;
            try { lock (StdinLock) { if (Proc != null && !Proc.HasExited) { try { Proc.StandardInput.BaseStream.Close(); } catch { } } } } catch { }
            CliDiscovery.KillTreeSafe(Proc, Job);
        }
    }

    public sealed class CodexProcessHandle
    {
        public Process Proc;
        public ProcessJobObject Job;
        public string Mode = "new";
        public volatile bool KillIntentional;
        public bool Alive { get { try { return Proc != null && !Proc.HasExited; } catch { return false; } } }
        public void KillTree()
        {
            KillIntentional = true;
            CliDiscovery.KillTreeSafe(Proc, Job);
        }
    }

    public sealed class CliEvent
    {
        public string SessionId = "";
        public string Kind = "stdout"; // stdout, stderr, exit, codex_exit
        public string Text = "";
        public int ExitCode = 0;
        public bool Intentional = false;
    }

    // -------------------------------------------------------------------------
    // Argument builders (pure functions -> unit-tested directly)
    // -------------------------------------------------------------------------
    public static class CliArgsBuilder
    {
        public static List<string> BuildClaudeStreamArgs(string model, string effort, string permissionMode, string resumeSessionId, bool forkSession, double maxBudgetUsd)
        {
            List<string> args = new List<string>
            {
                "-p", "--output-format", "stream-json", "--input-format", "stream-json", "--include-partial-messages", "--verbose",
                "--permission-prompt-tool", "stdio"
            };
            string pm = string.IsNullOrEmpty(permissionMode) ? "default" : permissionMode;
            if (pm == "manual") pm = "default";
            args.Add("--permission-mode"); args.Add(pm);

            if (!string.IsNullOrWhiteSpace(model) && model != "默认模型") { args.Add("--model"); args.Add(model); }
            if (!string.IsNullOrWhiteSpace(effort)) { args.Add("--effort"); args.Add(effort); }
            if (!string.IsNullOrWhiteSpace(resumeSessionId))
            {
                args.Add("--resume"); args.Add(resumeSessionId);
                if (forkSession) args.Add("--fork-session");
            }
            if (maxBudgetUsd > 0)
            {
                args.Add("--max-budget-usd");
                args.Add(maxBudgetUsd.ToString("0.00", CultureInfo.InvariantCulture));
            }
            return args;
        }

        // mode: new, resume, fork
        public static List<string> BuildCodexArgs(string mode, string threadId, string model, string effort, string sandboxPolicy, string workDir, bool includePromptDash = true)
        {
            List<string> args = new List<string> { "exec" };
            if (mode == "resume" && !string.IsNullOrWhiteSpace(threadId)) { args.Add("resume"); args.Add(threadId); }
            else if (mode == "fork" && !string.IsNullOrWhiteSpace(threadId)) { args.Add("fork"); args.Add(threadId); }

            args.Add("--json");
            args.Add("--skip-git-repo-check");

            if (!string.IsNullOrWhiteSpace(model) && model != "默认模型")
            {
                args.Add("-m"); args.Add(model);
            }
            if (!string.IsNullOrWhiteSpace(effort))
            {
                args.Add("-c"); args.Add("model_reasoning_effort=\"" + effort + "\"");
            }

            string sb = string.IsNullOrEmpty(sandboxPolicy) ? "workspace-write" : sandboxPolicy;
            if (sb != "read-only" && sb != "workspace-write" && sb != "danger-full-access") sb = "workspace-write";

            if (mode == "new")
            {
                args.Add("-s"); args.Add(sb);
                if (!string.IsNullOrEmpty(workDir)) { args.Add("-C"); args.Add(workDir); }
            }
            else
            {
                // codex exec resume/fork do NOT have -s / -C flags; pass via -c config overrides
                args.Add("-c"); args.Add("sandbox_mode=\"" + sb + "\"");
            }
            // Non-interactive exec immediately rejects human prompts anyway; disable noisy approval policy prompt loop
            args.Add("-c"); args.Add("approval_policy=\"never\"");
            if (includePromptDash) args.Add("-"); // read prompt from stdin, then close stdin EOF
            return args;
        }

        public static string BuildClaudeUserLine(string text)
        {
            return new JavaScriptSerializer().Serialize(new { type = "user", message = new { role = "user", content = text } });
        }
    }

    // -------------------------------------------------------------------------
    // CliRuntime: owns live processes and thread-safe inbox queue for UI-thread drain
    // -------------------------------------------------------------------------
    public sealed class CliRuntime : IDisposable
    {
        private readonly ConcurrentQueue<CliEvent> inbox = new ConcurrentQueue<CliEvent>();
        private readonly Dictionary<string, ClaudeProcessHandle> claudeProcs = new Dictionary<string, ClaudeProcessHandle>();
        private readonly Dictionary<string, CodexProcessHandle> codexProcs = new Dictionary<string, CodexProcessHandle>();
        private readonly object mapLock = new object();
        public List<string> RecentStderrLog = new List<string>();
        private readonly object errLock = new object();

        public bool HasLiveProcess(string sessionId)
        {
            lock (mapLock)
            {
                ClaudeProcessHandle ch;
                if (claudeProcs.TryGetValue(sessionId, out ch) && ch.Alive) return true;
                CodexProcessHandle cx;
                if (codexProcs.TryGetValue(sessionId, out cx) && cx.Alive) return true;
            }
            return false;
        }

        public List<CliEvent> DrainInbox()
        {
            List<CliEvent> list = new List<CliEvent>();
            CliEvent ev;
            while (inbox.TryDequeue(out ev)) list.Add(ev);
            return list;
        }

        private void LogStderr(string sid, string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            lock (errLock)
            {
                RecentStderrLog.Add("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + (sid.Length > 10 ? sid.Substring(0, 6) : sid) + ": " + line.Trim());
                if (RecentStderrLog.Count > 60) RecentStderrLog.RemoveAt(0);
            }
        }

        public List<string> GetRecentStderr(int n = 12)
        {
            lock (errLock) return RecentStderrLog.Skip(Math.Max(0, RecentStderrLog.Count - n)).ToList();
        }

        public void ForgetProcess(string sessionId)
        {
            lock (mapLock) { claudeProcs.Remove(sessionId); codexProcs.Remove(sessionId); }
        }

        // Ensure a persistent Claude stream-json process exists and is initialized
        public bool EnsureClaudeProcess(Session s, string workDir, double maxBudgetUsd)
        {
            CliToolInfo tool = CliDiscovery.GetClaude();
            if (!tool.Found) return false;

            lock (mapLock)
            {
                ClaudeProcessHandle existing;
                if (claudeProcs.TryGetValue(s.Id, out existing) && existing.Alive)
                {
                    // If model / effort / permission-mode changed and process is idle, restart with --resume to apply snapshot cleanly
                    bool modelDiff = existing.ModelAtStart != (s.ActiveTurnModel ?? "");
                    bool effortDiff = existing.EffortAtStart != (s.ActiveTurnEffort ?? "");
                    bool pmDiff = existing.PermissionModeAtStart != (s.PermissionMode ?? "default");
                    if ((modelDiff || effortDiff || pmDiff) && !s.LocalTurnActive)
                    {
                        existing.KillTree();
                        claudeProcs.Remove(s.Id);
                    }
                    else return true;
                }
            }

            string resumeId = "";
            bool fork = false;
            if (!string.IsNullOrEmpty(s.ForkFromCliSessionId)) { resumeId = s.ForkFromCliSessionId; fork = true; }
            else if (!string.IsNullOrEmpty(s.CliSessionId)) { resumeId = s.CliSessionId; fork = false; }

            List<string> args = CliArgsBuilder.BuildClaudeStreamArgs(s.ActiveTurnModel, s.ActiveTurnEffort, s.PermissionMode, resumeId, fork, maxBudgetUsd);
            ProcessStartInfo psi = CliDiscovery.CreateStartInfo(tool, args, workDir);
            Process p = new Process { StartInfo = psi, EnableRaisingEvents = true };
            ClaudeProcessHandle h = new ClaudeProcessHandle(inbox, s.Id)
            {
                Proc = p,
                Job = new ProcessJobObject(),
                ModelAtStart = s.ActiveTurnModel ?? "",
                EffortAtStart = s.ActiveTurnEffort ?? "",
                PermissionModeAtStart = s.PermissionMode ?? "default"
            };

            try
            {
                p.Start();
                h.Job.Assign(p);
            }
            catch (Exception ex)
            {
                inbox.Enqueue(new CliEvent { SessionId = s.Id, Kind = "launch_error", Text = "无法启动 Claude Code CLI：" + ex.Message });
                return false;
            }

            string capturedId = s.Id;
            Thread outThread = new Thread(() =>
            {
                try
                {
                    string line;
                    while ((line = p.StandardOutput.ReadLine()) != null)
                    {
                        if (!string.IsNullOrWhiteSpace(line)) inbox.Enqueue(new CliEvent { SessionId = capturedId, Kind = "stdout", Text = line });
                    }
                }
                catch { }
                inbox.Enqueue(new CliEvent { SessionId = capturedId, Kind = "exit", Intentional = h.KillIntentional });
            }) { IsBackground = true, Name = "BTX-Claude-Out-" + s.Id };
            outThread.Start();

            Thread errThread = new Thread(() =>
            {
                try
                {
                    string line;
                    while ((line = p.StandardError.ReadLine()) != null) LogStderr(capturedId, line);
                }
                catch { }
            }) { IsBackground = true, Name = "BTX-Claude-Err-" + s.Id };
            errThread.Start();

            lock (mapLock) { claudeProcs[s.Id] = h; }
            h.SendInitialize("init-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            return true;
        }

        public bool SendClaudeUser(Session s, string prompt, string workDir, double maxBudgetUsd)
        {
            if (!EnsureClaudeProcess(s, workDir, maxBudgetUsd)) return false;
            lock (mapLock)
            {
                ClaudeProcessHandle h;
                if (claudeProcs.TryGetValue(s.Id, out h) && h.Alive)
                {
                    h.SendUserText(prompt);
                    return true;
                }
            }
            return false;
        }

        public bool AnswerClaudePermission(Session s, string requestId, string action, string customMessage)
        {
            lock (mapLock)
            {
                ClaudeProcessHandle h;
                if (!claudeProcs.TryGetValue(s.Id, out h) || !h.Alive) return false;
                if (action == "allow") h.SendPermissionAllow(requestId, s.PendingPermInputJson);
                else if (action == "always")
                {
                    // Prefer official permission_suggestions when present so CLI persists rules for this session
                    h.SendPermissionAllow(requestId, s.PendingPermInputJson, s.PendingPermSuggestionsJson);
                }
                else h.SendPermissionDeny(requestId, customMessage);
                return true;
            }
        }

        public bool AnswerClaudePermission(Session s, string action, string customMessage)
        {
            return AnswerClaudePermissionWithJson(s.Id, s.PendingPermRequestId, action, s.PendingPermInputJson, s.PendingPermSuggestionsJson, customMessage);
        }

        public bool AnswerClaudePermissionWithJson(string sessionId, string requestId, string action, string inputJson, string permsJson, string customMessage)
        {
            if (string.IsNullOrEmpty(requestId)) return false;
            lock (mapLock)
            {
                ClaudeProcessHandle h;
                if (!claudeProcs.TryGetValue(sessionId, out h) || !h.Alive) return false;
                if (action == "allow") h.SendPermissionAllow(requestId, inputJson);
                else if (action == "always") h.SendPermissionAllow(requestId, inputJson, permsJson);
                else h.SendPermissionDeny(requestId, customMessage);
                return true;
            }
        }

        public bool AnswerClaudePermissionText(string sessionId, string requestId, string msg)
        {
            return AnswerClaudePermissionWithJson(sessionId, requestId, "deny", null, null, msg);
        }

        public bool InterruptClaude(string sessionId)
        {
            lock (mapLock)
            {
                ClaudeProcessHandle h;
                if (!claudeProcs.TryGetValue(sessionId, out h) || !h.Alive) return false;
                h.SendInterrupt("int-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                return true;
            }
        }

        public void KillClaude(string sessionId, bool gracefulOnly = false)
        {
            lock (mapLock)
            {
                ClaudeProcessHandle h;
                if (claudeProcs.TryGetValue(sessionId, out h))
                {
                    h.KillTree();
                    claudeProcs.Remove(sessionId);
                }
            }
        }

        public bool StartCodexTurn(Session s, string prompt, string workDir)
        {
            CliToolInfo tool = CliDiscovery.GetCodex();
            if (!tool.Found) return false;

            // Kill any previous codex turn process still tracked for this session
            KillCodex(s.Id);

            string mode = "new";
            string threadId = "";
            if (!string.IsNullOrEmpty(s.ForkFromCliSessionId)) { mode = "fork"; threadId = s.ForkFromCliSessionId; }
            else if (!string.IsNullOrEmpty(s.CliSessionId)) { mode = "resume"; threadId = s.CliSessionId; }

            List<string> args = CliArgsBuilder.BuildCodexArgs(mode, threadId, s.ActiveTurnModel, s.ActiveTurnEffort, s.SandboxPolicy, workDir, true);
            ProcessStartInfo psi = CliDiscovery.CreateStartInfo(tool, args, workDir);
            Process p = new Process { StartInfo = psi, EnableRaisingEvents = true };
            CodexProcessHandle h = new CodexProcessHandle { Proc = p, Job = new ProcessJobObject(), Mode = mode };

            try
            {
                p.Start();
                h.Job.Assign(p);
            }
            catch (Exception ex)
            {
                inbox.Enqueue(new CliEvent { SessionId = s.Id, Kind = "launch_error", Text = "无法启动 Codex CLI：" + ex.Message });
                return false;
            }

            // Write prompt into stdin and close stdin immediately so codex never blocks on <stdin>
            Thread writer = new Thread(() =>
            {
                try
                {
                    byte[] buf = new UTF8Encoding(false).GetBytes(prompt ?? "");
                    Stream raw = p.StandardInput.BaseStream;
                    raw.Write(buf, 0, buf.Length);
                    raw.Flush();
                    raw.Close();
                }
                catch { }
            }) { IsBackground = true };
            writer.Start();

            string capturedId = s.Id;
            Thread outThread = new Thread(() =>
            {
                try
                {
                    string line;
                    while ((line = p.StandardOutput.ReadLine()) != null)
                    {
                        if (!string.IsNullOrWhiteSpace(line)) inbox.Enqueue(new CliEvent { SessionId = capturedId, Kind = "stdout", Text = line });
                    }
                }
                catch { }
                inbox.Enqueue(new CliEvent { SessionId = capturedId, Kind = "codex_exit", Intentional = h.KillIntentional });
            }) { IsBackground = true, Name = "BTX-Codex-Out-" + s.Id };
            outThread.Start();

            Thread errThread = new Thread(() =>
            {
                try
                {
                    string line;
                    while ((line = p.StandardError.ReadLine()) != null) LogStderr(capturedId, line);
                }
                catch { }
            }) { IsBackground = true, Name = "BTX-Codex-Err-" + s.Id };
            errThread.Start();

            lock (mapLock) { codexProcs[s.Id] = h; }
            return true;
        }

        public void KillCodex(string sessionId)
        {
            lock (mapLock)
            {
                CodexProcessHandle h;
                if (codexProcs.TryGetValue(sessionId, out h))
                {
                    h.KillTree();
                    codexProcs.Remove(sessionId);
                }
            }
        }

        public void StopSessionProcess(string sessionId, string agent, bool hardKill)
        {
            if (agent.Contains("Codex")) { KillCodex(sessionId); return; }
            if (hardKill) { KillClaude(sessionId); return; }
            bool sent = InterruptClaude(sessionId);
            if (!sent) KillClaude(sessionId);
        }

        public void Dispose()
        {
            List<string> keys;
            lock (mapLock)
            {
                keys = claudeProcs.Keys.Concat(codexProcs.Keys).ToList();
            }
            foreach (string k in keys)
            {
                KillClaude(k);
                KillCodex(k);
            }
        }
    }

    // -------------------------------------------------------------------------
    // Real local CLI history scanner (reads ~/.claude/projects and ~/.codex/sessions)
    // -------------------------------------------------------------------------
    public sealed class ImportedCliSession
    {
        public string CliSessionId = "";
        public string Agent = "Claude Code";
        public string WorkspacePath = "";
        public string Title = "";
        public string SourceFile = "";
        public string LastModel = "";
        public DateTime ModifiedUtc;
        public List<TurnItem> Turns = new List<TurnItem>();
    }

    public static class CliHistoryScanner
    {
        private static readonly JavaScriptSerializer Ser = new JavaScriptSerializer { MaxJsonLength = 50 * 1024 * 1024 };

        private static List<string> ReadHeadAndTail(string path, int headCount, int tailBytes)
        {
            List<string> head = new List<string>();
            List<string> tail = new List<string>();
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    using (StreamReader sr = new StreamReader(fs, Encoding.UTF8, true))
                    {
                        string line;
                        int n = 0;
                        while (n < headCount && (line = sr.ReadLine()) != null) { head.Add(line); n++; }
                        if (fs.Length > tailBytes)
                        {
                            fs.Seek(-tailBytes, SeekOrigin.End);
                            string tailText = Encoding.UTF8.GetString(ReadBytes(fs, tailBytes));
                            string[] lines = tailText.Split(new char[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
                            for (int i = 1; i < lines.Length; i++) tail.Add(lines[i].TrimEnd('\r'));
                        }
                    }
                }
            }
            catch { }
            head.AddRange(tail);
            return head;
        }

        private static byte[] ReadBytes(Stream s, int count)
        {
            byte[] buf = new byte[count];
            int off = 0, r;
            while (off < count && (r = s.Read(buf, off, count - off)) > 0) off += r;
            return off == count ? buf : buf.Take(off).ToArray();
        }

        private static string CleanPrompt(string t)
        {
            if (string.IsNullOrWhiteSpace(t)) return "";
            string x = t.Trim();
            if (x.StartsWith("<local-command-stdout>") || x.StartsWith("<command-name>") || x.StartsWith("Caveat:")) return "";
            if (x.StartsWith("<environment_context>")) return "";
            x = x.Replace("\r", " ").Replace("\n", " ").Trim();
            while (x.Contains("  ")) x = x.Replace("  ", " ");
            return x.Length > 1200 ? x.Substring(0, 1200) + "…" : x;
        }

        public static bool IsTempWorkspace(string cwd)
        {
            if (string.IsNullOrWhiteSpace(cwd)) return true;
            try
            {
                string tmp = System.IO.Path.GetFullPath(System.IO.Path.GetTempPath()).TrimEnd('\\').ToLowerInvariant();
                string full = System.IO.Path.GetFullPath(cwd).TrimEnd('\\').ToLowerInvariant();
                return full.StartsWith(tmp, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

                public static List<ImportedCliSession> ScanClaude(int maxCount)
        {
            return ScanClaudeRaw(maxCount * 3).Where(x => !IsTempWorkspace(x.WorkspacePath)).Take(maxCount).ToList();
        }

        public static List<ImportedCliSession> ScanCodex(int maxCount)
        {
            return ScanCodexRaw(maxCount * 3).Where(x => !IsTempWorkspace(x.WorkspacePath)).Take(maxCount).ToList();
        }

public static List<ImportedCliSession> ScanClaudeRaw(int maxCount)
        {
            List<ImportedCliSession> results = new List<ImportedCliSession>();
            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "projects");
            if (!Directory.Exists(root)) return results;
            List<FileInfo> files = new List<FileInfo>();
            try
            {
                foreach (string dir in Directory.GetDirectories(root))
                {
                    foreach (string f in Directory.GetFiles(dir, "*.jsonl", SearchOption.TopDirectoryOnly))
                        files.Add(new FileInfo(f));
                }
            }
            catch { }
            foreach (FileInfo fi in files.OrderByDescending(f => f.LastWriteTimeUtc).Take(Math.Max(maxCount, 30)))
            {
                if (maxCount > 0 && results.Count >= maxCount) break;
                try
                {
                    List<string> lines = ReadHeadAndTail(fi.FullName, 120, 96 * 1024);
                    ImportedCliSession item = new ImportedCliSession { Agent = "Claude Code", SourceFile = fi.FullName, ModifiedUtc = fi.LastWriteTimeUtc };
                    List<TurnItem> rawTurns = new List<TurnItem>();
                    foreach (string l in lines)
                    {
                        if (string.IsNullOrWhiteSpace(l) || l[0] != '{') continue;
                        object parsed;
                        try { parsed = Ser.DeserializeObject(l); } catch { continue; }
                        Dictionary<string, object> o = parsed as Dictionary<string, object>;
                        if (o == null) continue;
                        if (GetStr(o, "sessionId").Length > 0 && item.CliSessionId == "") item.CliSessionId = GetStr(o, "sessionId");
                        if (GetStr(o, "cwd").Length > 0) item.WorkspacePath = GetStr(o, "cwd");
                        if (GetBool(o, "isSidechain") || GetBool(o, "isMeta")) continue;
                        string type = GetStr(o, "type");
                        if (type != "user" && type != "assistant") continue;
                        Dictionary<string, object> msg = o.ContainsKey("message") ? o["message"] as Dictionary<string, object> : null;
                        if (msg == null) continue;
                        if (type == "assistant")
                        {
                            string md = GetStr(msg, "model");
                            if (md.Length > 0) item.LastModel = md;
                            string txt = ExtractTextBlocks(msg["content"] as object);
                            if (txt.Length > 0) rawTurns.Add(TurnItem.Of("assistant", "Claude Code（历史）", txt));
                        }
                        else
                        {
                            object contentObj = msg.ContainsKey("content") ? msg["content"] : null;
                            string txt = contentObj is string ? (string)contentObj : ExtractTextBlocks(contentObj);
                            if (contentObj is object[] arr)
                            {
                                foreach (object el in arr)
                                {
                                    Dictionary<string, object> blk = el as Dictionary<string, object>;
                                    if (blk != null && GetStr(blk, "type") == "tool_result") { txt = ""; break; }
                                }
                            }
                            txt = CleanPrompt(txt);
                            if (txt.Length > 0)
                            {
                                rawTurns.Add(TurnItem.Of("user", "用户（历史）", txt));
                                if (item.Title == "") item.Title = txt.Length > 34 ? txt.Substring(0, 34) + "…" : txt;
                            }
                        }
                    }
                    if (item.CliSessionId == "")
                    {
                        string stem = Path.GetFileNameWithoutExtension(fi.Name);
                        Guid g;
                        if (Guid.TryParse(stem, out g)) item.CliSessionId = stem;
                    }
                    if (item.CliSessionId == "" || item.WorkspacePath == "") continue;
                    // keep last 8 turns for display
                    item.Turns = rawTurns.Skip(Math.Max(0, rawTurns.Count - 8)).ToList();
                    if (string.IsNullOrEmpty(item.Title)) item.Title = "Claude 会话 " + item.CliSessionId.Substring(0, 8);
                    results.Add(item);
                    if (maxCount > 0 && results.Count >= maxCount) break;
                }
                catch { }
            }
            return results;
        }

        public static List<ImportedCliSession> ScanCodexRaw(int maxCount)
        {
            List<ImportedCliSession> results = new List<ImportedCliSession>();
            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex", "sessions");
            if (!Directory.Exists(root)) return results;
            List<FileInfo> files = new List<FileInfo>();
            try { files = Directory.GetFiles(root, "*.jsonl", SearchOption.AllDirectories).Select(f => new FileInfo(f)).OrderByDescending(f => f.LastWriteTimeUtc).ToList(); }
            catch { }
            foreach (FileInfo fi in files.Take(Math.Max(maxCount, 60)))
            {
                if (maxCount > 0 && results.Count >= maxCount) break;
                try
                {
                    List<string> lines = ReadHeadAndTail(fi.FullName, 160, 128 * 1024);
                    ImportedCliSession item = new ImportedCliSession { Agent = "Codex", SourceFile = fi.FullName, ModifiedUtc = fi.LastWriteTimeUtc };
                    List<TurnItem> rawTurns = new List<TurnItem>();
                    foreach (string l in lines)
                    {
                        if (string.IsNullOrWhiteSpace(l) || l[0] != '{') continue;
                        object parsed;
                        try { parsed = Ser.DeserializeObject(l); } catch { continue; }
                        Dictionary<string, object> o = parsed as Dictionary<string, object>;
                        if (o == null) continue;
                        string type = GetStr(o, "type");
                        Dictionary<string, object> pl = o.ContainsKey("payload") ? o["payload"] as Dictionary<string, object> : null;
                        if (pl == null) continue;
                        if (type == "session_meta")
                        {
                            string sid = GetStr(pl, "session_id");
                            if (sid.Length == 0) sid = GetStr(pl, "id");
                            if (sid.Length > 0) item.CliSessionId = sid;
                            string cwd = GetStr(pl, "cwd");
                            if (cwd.Length > 0) item.WorkspacePath = cwd;
                            continue;
                        }
                        if (type == "response_item" && GetStr(pl, "type") == "message")
                        {
                            string role = GetStr(pl, "role");
                            if (role != "user" && role != "assistant") continue;
                            object[] content = pl.ContainsKey("content") ? JsonSafe.AsObjArray(pl["content"]) : null;
                            if (content == null) continue;
                            string txt = "";
                            foreach (object c in content)
                            {
                                Dictionary<string, object> b = c as Dictionary<string, object>;
                                if (b == null) continue;
                                string bt = GetStr(b, "type");
                                if ((role == "user" && bt == "input_text") || (role == "assistant" && bt == "output_text"))
                                    txt += GetStr(b, "text");
                            }
                            txt = CleanPrompt(txt);
                            if (txt.Length == 0) continue;
                            if (role == "user")
                            {
                                rawTurns.Add(TurnItem.Of("user", "用户（历史）", txt));
                                if (item.Title == "") item.Title = txt.Length > 34 ? txt.Substring(0, 34) + "…" : txt;
                            }
                            else rawTurns.Add(TurnItem.Of("assistant", "Codex（历史）", txt));
                        }
                    }
                    if (item.CliSessionId == "")
                    {
                        Match m = Regex.Match(fi.Name, @"([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})");
                        if (m.Success) item.CliSessionId = m.Groups[1].Value;
                    }
                    if (item.CliSessionId == "" || item.WorkspacePath == "") continue;
                    item.Turns = rawTurns.Skip(Math.Max(0, rawTurns.Count - 8)).ToList();
                    if (string.IsNullOrEmpty(item.Title)) item.Title = "Codex 会话 " + item.CliSessionId.Substring(0, Math.Min(8, item.CliSessionId.Length));
                    results.Add(item);
                    if (maxCount > 0 && results.Count >= maxCount) break;
                }
                catch { }
            }
            return results;
        }

        private static string GetStr(Dictionary<string, object> d, string k)
        {
            if (d == null || !d.ContainsKey(k) || d[k] == null) return "";
            return Convert.ToString(d[k]);
        }

        private static bool GetBool(Dictionary<string, object> d, string k)
        {
            if (d == null || !d.ContainsKey(k) || d[k] == null) return false;
            bool b;
            return bool.TryParse(d[k].ToString(), out b) && b;
        }

        private static string ExtractTextBlocks(object contentObj)
        {
            if (contentObj is string) return (string)contentObj;
            StringBuilder sb = new StringBuilder();
            object[] arr = JsonSafe.AsObjArray(contentObj);
            if (arr != null)
            {
                foreach (object el in arr)
                {
                    Dictionary<string, object> blk = el as Dictionary<string, object>;
                    if (blk != null && GetStr(blk, "type") == "text")
                    {
                        string t = GetStr(blk, "text");
                        if (t.Length > 0) { if (sb.Length > 0) sb.AppendLine(); sb.Append(t); }
                    }
                }
            }
            string r = sb.ToString().Trim();
            return r.Length > 2000 ? r.Substring(0, 2000) + "…" : r;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace BTX
{
    public class NoticeItem
    {
        public string Text { get; set; }
        public string TimeText { get; set; }
        public string SessionId { get; set; }
        public bool Read { get; set; }
        public string Kind { get; set; }
    }

    public class FileEntry
    {
        public string Name { get; set; }
        public string FullPath { get; set; }
        public bool IsDir { get; set; }
        public string SizeText { get; set; }
        public string Modified { get; set; }
    }

    public partial class Engine
    {
        public AppState State;
        public string DataDir;
        public List<NoticeItem> Notices = new List<NoticeItem>();
        public string ActiveFolder;
        public List<FileEntry> FolderFiles = new List<FileEntry>();
        public bool ActiveFolderIsGit;
        public string WorkspaceSourceNote = "本机实时目录 · 只读浏览";
        public event Action Changed;

        private readonly Random rng = new Random(20261223);
        private Dictionary<string, Process> terminals = new Dictionary<string, Process>();
        private readonly object termLock = new object();

        public Engine()
        {
            string envDir = Environment.GetEnvironmentVariable("BTX_DATA_DIR"); DataDir = !string.IsNullOrEmpty(envDir) ? envDir : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".btx");
            try { Directory.CreateDirectory(DataDir); } catch { }
            string jsonPath = Path.Combine(DataDir, "state.json");
            bool loaded = true;
            State = LoadStateFileWithMigration(jsonPath);
            if (!loaded)
            {
                State = SeedData.Create();
                Save();
            }
            ActiveFolder = @"C:\Users\defen\Desktop\safafaf";
            if (!Directory.Exists(ActiveFolder)) ActiveFolder = AppDomain.CurrentDomain.BaseDirectory;
            LoadFolder(ActiveFolder);
            if (!State.TurnIslandVisible) State.TurnIslandVisible = true;

            Notices.Add(new NoticeItem { Text = "全栈·Codex 在「边界条件修复与 PR 审查」中请求权限确认", TimeText = "13:22", SessionId = "s2", Kind = "NeedsYou" });
            Notices.Add(new NoticeItem { Text = "Mira 核心逻辑拆解报告已交付到资料库", TimeText = "11:40", SessionId = "s4", Kind = "Done" });
            RefreshAssistantLoad();
        }

        public void NotifyChanged() { try { Changed?.Invoke(); } catch { } }

        public SpaceInfo CurrentSpace
        {
            get { return State.Spaces.FirstOrDefault(x => x.Id == State.CurrentSpaceId) ?? State.Spaces[0]; }
        }

        public Session GetSession(string id)
        {
            return string.IsNullOrEmpty(id) ? null : State.Sessions.FirstOrDefault(s => s.Id == id);
        }

        public WorkItem GetWorkItem(string id)
        {
            return string.IsNullOrEmpty(id) ? null : State.WorkItems.FirstOrDefault(w => w.Id == id);
        }

        public LibraryItem GetLibraryItem(string id)
        {
            return string.IsNullOrEmpty(id) ? null : State.Library.FirstOrDefault(l => l.Id == id);
        }

        public Assistant GetAssistant(string id)
        {
            return State.Assistants.FirstOrDefault(a => a.Id == id);
        }

        public int RunningCount => State.Sessions.Count(s => s.Kind == "session" && s.State == "Running");
        public int NeedsYouCount => State.Sessions.Count(s => s.Kind == "session" && s.State == "NeedsYou" && !s.Archived);
        public int ActiveWorkItemCount => State.WorkItems.Count(w => !w.Archived && w.State != "Done");

        private void AddNotice(string text, string sessionId, string kind)
        {
            Notices.Insert(0, new NoticeItem { Text = text, TimeText = DateTime.Now.ToString("HH:mm"), SessionId = sessionId, Kind = kind, Read = false });
            if (Notices.Count > 40) Notices.RemoveAt(Notices.Count - 1);
        }

        // ---------------- BTX Bot coordinator ----------------
        public Session CreateTerminalSession(string preferredTitle = "")
        {
            Session s = new Session
            {
                Id = "t-" + Guid.NewGuid().ToString("N").Substring(0, 6),
                SpaceId = State.CurrentSpaceId,
                Title = string.IsNullOrEmpty(preferredTitle) ? "本机命令提示符" : preferredTitle,
                Kind = "terminal",
                Agent = "CMD",
                Model = "本机 Shell",
                State = "Done",
                WorkspaceName = ActiveFolder,
                WorkspacePath = ActiveFolder,
                CurrentActivity = "cmd.exe 已就绪"
            };
            State.Sessions.Insert(0, s);
            EnsureTerminal(s);
            return s;
        }

        public void EnsureTerminal(Session s)
        {
            if (s == null || s.Kind != "terminal") return;
            lock (termLock)
            {
                if (terminals.ContainsKey(s.Id) && !terminals[s.Id].HasExited) return;
                try
                {
                    string workDir = Directory.Exists(s.WorkspacePath) ? s.WorkspacePath : ActiveFolder;
                    ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", "/Q /D")
                    {
                        WorkingDirectory = workDir,
                        UseShellExecute = false,
                        RedirectStandardInput = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true,
                        StandardOutputEncoding = Encoding.Default,
                        StandardErrorEncoding = Encoding.Default
                    };
                    Process p = new Process { StartInfo = psi, EnableRaisingEvents = true };
                    string sid = s.Id;
                    p.OutputDataReceived += (sender, e) => { if (e.Data != null) AppendTermLine(sid, e.Data, false); };
                    p.ErrorDataReceived += (sender, e) => { if (e.Data != null) AppendTermLine(sid, e.Data, false); };
                    p.Start();
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    terminals[sid] = p;
                    p.StandardInput.WriteLine("prompt $P$G");
                    p.StandardInput.WriteLine("echo.");
                    p.StandardInput.Flush();
                    AppendTermLine(sid, "Microsoft Windows [本机 CMD 会话 · 工作目录 " + workDir + "]", false);
                    AppendTermLine(sid, "提示：此终端由 BTX.exe 直接启动，输入命令后回车执行；输入 exit 结束。", false);
                }
                catch (Exception ex)
                {
                    AppendTermLine(s.Id, "启动终端失败：" + ex.Message, false);
                }
            }
        }

        private void AppendTermLine(string sid, string line, bool isInput)
        {
            Session s = GetSession(sid);
            if (s == null) return;
            lock (s.Turns)
            {
                s.Turns.Add(new TurnItem { Kind = isInput ? "termIn" : "term", Content = line, TimeText = DateTime.Now.ToString("HH:mm") });
                while (s.Turns.Count(t => t.Kind == "term" || t.Kind == "termIn") > 350)
                {
                    int idx = s.Turns.FindIndex(t => t.Kind == "term" || t.Kind == "termIn");
                    if (idx < 0) break;
                    s.Turns.RemoveAt(idx);
                }
            }
            NotifyChanged();
        }

        public void SendTerminalCommand(Session s, string cmd)
        {
            if (s == null || s.Kind != "terminal" || string.IsNullOrEmpty(cmd)) return;
            lock (termLock)
            {
                if (!terminals.ContainsKey(s.Id) || terminals[s.Id].HasExited)
                {
                    EnsureTerminal(s);
                    if (!terminals.ContainsKey(s.Id) || terminals[s.Id].HasExited) return;
                }
                try
                {
                    AppendTermLine(s.Id, workDirPrompt(s) + cmd, true);
                    Process p = terminals[s.Id];
                    p.StandardInput.Write(cmd + "\n" + "echo.\n");
                    p.StandardInput.Flush();
                }
                catch (Exception ex) { AppendTermLine(s.Id, "写入终端失败：" + ex.Message, false); }
            }
        }

        private string workDirPrompt(Session s) => (Directory.Exists(s.WorkspacePath) ? s.WorkspacePath : ActiveFolder) + ">";

        public void CloseSessionTerminal(Session s)
        {
            if (s == null) return;
            lock (termLock)
            {
                if (terminals.ContainsKey(s.Id))
                {
                    try { if (!terminals[s.Id].HasExited) { terminals[s.Id].StandardInput.WriteLine("exit"); terminals[s.Id].Kill(); } } catch { }
                    try { terminals[s.Id].Dispose(); } catch { }
                    terminals.Remove(s.Id);
                }
            }
        }

        public void KillAllTerminals()
        {
            try { Cli.Dispose(); } catch { }
            foreach (string key in terminals.Keys.ToList())
            {
                try { if (!terminals[key].HasExited) terminals[key].Kill(); terminals[key].Dispose(); } catch { }
            }
            terminals.Clear();
        }

        // Optional real CLI bridge — ONLY runs when user explicitly selects 本机 CLI mode for the session
        private static string ShellQuote(string s)
        {
            if (string.IsNullOrEmpty(s)) return "\"\"";
            StringBuilder sb = new StringBuilder("\"");
            foreach (char c in s)
            {
                if (c == '\"') sb.Append("\\\"");
                else if (c == '&' || c == '|' || c == '^' || c == '<' || c == '>') sb.Append("^").Append(c);
                else if (c == '\r' || c == '\n') sb.Append(' ');
                else sb.Append(c);
            }
            sb.Append("\"");
            return sb.ToString();
        }

        // ---------------- Workspace / Git / Export ----------------
        public void LoadFolder(string path)
        {
            if (string.IsNullOrEmpty(path) || !Directory.Exists(path)) return;
            ActiveFolder = path;
            FolderFiles.Clear();
            try
            {
                foreach (string d in Directory.GetDirectories(path).OrderBy(x => x))
                {
                    string nm = Path.GetFileName(d);
                    FolderFiles.Add(new FileEntry { Name = nm, FullPath = d, IsDir = true, SizeText = "—", Modified = Directory.GetLastWriteTime(d).ToString("MM-dd HH:mm") });
                }
                foreach (string f in Directory.GetFiles(path).OrderBy(x => x))
                {
                    FileInfo fi = new FileInfo(f);
                    FolderFiles.Add(new FileEntry { Name = fi.Name, FullPath = f, IsDir = false, SizeText = fi.Length > 1048576 ? (fi.Length / 1048576.0).ToString("0.0") + " MB" : Math.Max(1, fi.Length / 1024) + " KB", Modified = fi.LastWriteTime.ToString("MM-dd HH:mm") });
                }
                WorkspaceSourceNote = "本机实时目录 · 只读浏览（双击文件可预览）";
            }
            catch (Exception ex) { WorkspaceSourceNote = "读取失败：" + ex.Message; }
            RunGitStatusReadOnly();
        }

        public void RunGitStatusReadOnly()
        {
            ActiveFolderIsGit = false;
            try
            {
                if (string.IsNullOrEmpty(ActiveFolder) || !Directory.Exists(ActiveFolder))
                {
                    State.GitChanges.Clear();
                    WorkspaceSourceNote = "目录不存在";
                    return;
                }
                ProcessStartInfo psi = new ProcessStartInfo("git", "-C \"" + ActiveFolder + "\" rev-parse --is-inside-work-tree")
                { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
                using (Process p = Process.Start(psi))
                {
                    string outp = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(2500);
                    ActiveFolderIsGit = p.ExitCode == 0 && outp.Trim().Contains("true");
                }
                if (ActiveFolderIsGit)
                {
                    psi.Arguments = "-C \"" + ActiveFolder + "\" rev-parse --abbrev-ref HEAD";
                    using (Process bp = Process.Start(psi))
                    {
                        string br = bp.StandardOutput.ReadToEnd().Trim();
                        bp.WaitForExit(2500);
                        if (!string.IsNullOrEmpty(br)) State.CurrentBranch = br;
                    }
                    psi.Arguments = "-C \"" + ActiveFolder + "\" status --short";
                    using (Process p = Process.Start(psi))
                    {
                        string outp = p.StandardOutput.ReadToEnd();
                        p.WaitForExit(4000);
                        List<GitChange> real = new List<GitChange>();
                        foreach (string line in outp.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                        {
                            if (line.Length < 4) continue;
                            string relPath = line.Substring(3).Trim('"');
                            string fullP = Path.Combine(ActiveFolder, relPath);
                            string stCode = line.Substring(0, 2);
                            string diffText = "";
                            int added = 0, removed = 0;
                            if (stCode.Trim() == "??" || stCode.Trim() == "A")
                            {
                                // Untracked / newly added file: read text as additions (+ lines), clearly labeled as new file diff
                                if (File.Exists(fullP) && new FileInfo(fullP).Length < 256 * 1024)
                                {
                                    try
                                    {
                                        string raw = File.ReadAllText(fullP, Encoding.UTF8);
                                        string[] rls = raw.Replace("\r\n", "\n").Split('\n');
                                        StringBuilder sb = new StringBuilder();
                                        sb.Append("--- /dev/null\n+++ b/").Append(relPath).Append("\n@@ -0,0 +1,").Append(rls.Length).Append(" @@\n");
                                        foreach (string rl in rls) { sb.Append('+').Append(rl).Append('\n'); added++; }
                                        diffText = sb.ToString();
                                    }
                                    catch { }
                                }
                            }
                            else
                            {
                                // Tracked modification / deletion: real unified diff against HEAD (or index if no HEAD yet)
                                string safeP = relPath.Replace("\"", "\\\"");
                                string dOut;
                                bool dok = RunGitCommand(ActiveFolder, "-c core.quotepath=false diff --no-color --unified=3 HEAD -- \"" + safeP + "\"", out dOut);
                                if (!dok || string.IsNullOrWhiteSpace(dOut))
                                    RunGitCommand(ActiveFolder, "-c core.quotepath=false diff --no-color --unified=3 -- \"" + safeP + "\"", out dOut);
                                diffText = dOut ?? "";
                            }
                            foreach (string dl in diffText.Split(new[] { '\r', '\n' }, StringSplitOptions.None))
                            {
                                if (dl.StartsWith("+++") || dl.StartsWith("---")) continue;
                                if (dl.StartsWith("+")) added++;
                                else if (dl.StartsWith("-")) removed++;
                            }
                            if (string.IsNullOrWhiteSpace(diffText)) diffText = "（Git 无文本 Diff 输出：可能是二进制文件或仅文件模式变更）";
                            real.Add(new GitChange { Path = relPath, Status = line.Substring(0, 2).Trim(), Added = added, Removed = removed, Diff = diffText });
                        }
                        State.GitChanges = real;
                        WorkspaceSourceNote = real.Count > 0 ? ("已连接真实 Git 仓库 · 分支 " + State.CurrentBranch + " · " + real.Count + " 处改动（只读 git status）")
                                                             : ("真实 Git 仓库 · 分支 " + State.CurrentBranch + " · 工作树干净（无未提交更改）");
                    }
                }
                else
                {
                    State.GitChanges.Clear();
                    State.CurrentBranch = "";
                    WorkspaceSourceNote = "非 Git 仓库目录（可在「Git 与分支」点击「初始化 Git 仓库」执行真实 git init）";
                }
            }
            catch { ActiveFolderIsGit = false; State.CurrentBranch = ""; State.GitChanges.Clear(); WorkspaceSourceNote = "Git 命令不可用（请确认 git.exe 已安装并加入 PATH）"; }
        }

        public string ReadLocalFileText(string fullPath)
        {
            try
            {
                FileInfo fi = new FileInfo(fullPath);
                if (fi.Length > 2 * 1024 * 1024) return "文件超过 2MB，为保护性能仅支持文本预览。";
                byte[] bytes = File.ReadAllBytes(fullPath);
                int nul = bytes.Take(Math.Min(bytes.Length, 4096)).Count(b => b == 0);
                if (nul > 4) return "二进制文件（" + fi.Length + " 字节），不支持文本预览。";
                string txt = Encoding.UTF8.GetString(bytes);
                if (txt.Length > 120000) txt = txt.Substring(0, 120000) + "\n\n…（内容过长，已截断预览）";
                return txt;
            }
            catch (Exception ex) { return "无法读取文件：" + ex.Message; }
        }

        public LibraryItem OpenLocalFileAsDocument(string fullPath)
        {
            string txt = ReadLocalFileText(fullPath);
            LibraryItem item = new LibraryItem
            {
                Id = "local-" + Guid.NewGuid().ToString("N").Substring(0, 8),
                Title = Path.GetFileName(fullPath),
                Kind = Path.GetExtension(fullPath).TrimStart('.').ToUpperInvariant(),
                Content = txt,
                Author = "本机磁盘",
                UpdatedAt = DateTime.Now.ToString("HH:mm"),
                SizeText = new FileInfo(fullPath).Length / 1024 + " KB",
                ColorArgb = Theme.MetroTeal.ToArgb()
            };
            return item;
        }

        public string ExportSessionMarkdown(Session s)
        {
            if (s == null) return "";
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# " + s.Title);
            sb.AppendLine($"- 导出时间：{DateTime.Now:yyyy-MM-dd HH:mm}");
            sb.AppendLine($"- Agent / 模型：{s.Agent} · {s.Model} ({s.Effort})");
            sb.AppendLine($"- 工作区 / 分支：{s.WorkspaceName} · {s.Branch}");
            sb.AppendLine($"- 状态：{Theme.StateLabel(s.State)} · 上下文 {s.ContextPercent}%");
            sb.AppendLine();
            sb.AppendLine("## 计划进度");
            foreach (PlanStep p in s.Plan) sb.AppendLine($"- [{(p.Done ? "x" : " ")}] {p.Text}");
            sb.AppendLine();
            sb.AppendLine("## 对话与执行记录");
            foreach (TurnItem t in s.Turns)
            {
                if (t.Kind == "term" || t.Kind == "termIn") sb.AppendLine("    " + t.Content);
                else sb.AppendLine($"### [{t.Kind.ToUpper()}] {t.Title}\r\n{t.Content}\r\n");
            }
            return sb.ToString();
        }

        public string SaveMarkdownToDisk(string fileName, string content)
        {
            string dir = Path.Combine(DataDir, "exports");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, fileName);
            File.WriteAllText(path, content, Encoding.UTF8);
            return path;
        }
    }
}

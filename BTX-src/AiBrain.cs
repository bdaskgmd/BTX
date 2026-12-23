using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace BTX
{
    // =========================================================================
    // AI Brain: the REAL LLM layer behind BTX Bot.
    //  - OpenAI-compatible Chat Completions API (also Anthropic native /v1/messages)
    //  - Local CLI one-shot structured output: Claude Code (--json-schema) / Codex (exec --output-schema)
    // All network / process calls are stateless and thread-safe; Engine invokes this off the UI thread.
    // =========================================================================
    public class AiConfig
    {
        public string Mode { get; set; } = "auto";              // auto | api | cli | off
        public string ApiBaseUrl { get; set; } = "https://api.openai.com/v1";
        public string ApiKey { get; set; } = "";
        public string ApiModel { get; set; } = "";
        public string CliEngine { get; set; } = "Claude Code";  // Claude Code | Codex
        public string CliModel { get; set; } = "haiku";         // Claude: haiku/sonnet/opus；Codex: 空 = 默认模型
        public string LastStatus { get; set; } = "";
        public string LastModel { get; set; } = "";
        public string LastError { get; set; } = "";
        public int LastLatencyMs { get; set; }
        public int Calls { get; set; }
        public int Failures { get; set; }
    }

    public class BotTaskSpec
    {
        public string Title = "";
        public string Assistant = "";
        public string Prompt = "";
        public bool Parallel;
    }

    public class AiBrainResult
    {
        public bool Ok;
        public string Error = "";
        public string Engine = "";
        public string Intent = "chat";
        public string Reply = "";
        public List<BotTaskSpec> Tasks = new List<BotTaskSpec>();
        public string ScheduleName = "";
        public string SchedulePrompt = "";
        public int ScheduleIntervalMinutes;
        public int LatencyMs;
        public decimal CostUsd;
    }

    public static class AiBrain
    {
        public const int CliTimeoutMs = 100000;
        public const int ApiTimeoutMs = 60000;
        public const int BrainWatchdogSec = 150;

        // Selftest hook: when set, AskBot() returns deterministic results without spending money.
        public static Func<AiConfig, string, string, AiBrainResult> TestOverride;

        // Strict JSON Schema (every property required => accepted by Claude --json-schema AND Codex --output-schema strict mode).
        public const string BotSchema =
            "{\"type\":\"object\",\"properties\":{" +
            "\"intent\":{\"type\":\"string\",\"enum\":[\"chat\",\"dispatch\",\"schedule\"]}," +
            "\"reply\":{\"type\":\"string\"}," +
            "\"tasks\":{\"type\":\"array\",\"items\":{\"type\":\"object\",\"properties\":{" +
            "\"title\":{\"type\":\"string\"},\"assistant\":{\"type\":\"string\"},\"prompt\":{\"type\":\"string\"},\"parallel\":{\"type\":\"boolean\"}" +
            "},\"required\":[\"title\",\"assistant\",\"prompt\",\"parallel\"],\"additionalProperties\":false}}," +
            "\"schedule\":{\"type\":\"object\",\"properties\":{" +
            "\"name\":{\"type\":\"string\"},\"prompt\":{\"type\":\"string\"},\"interval_minutes\":{\"type\":\"integer\"}" +
            "},\"required\":[\"name\",\"prompt\",\"interval_minutes\"],\"additionalProperties\":false}" +
            "},\"required\":[\"intent\",\"reply\",\"tasks\",\"schedule\"],\"additionalProperties\":false}";

        // ------------------------------------------------------------------ config helpers
        public static AiConfig Clone(AiConfig c)
        {
            AiConfig n = new AiConfig();
            if (c == null) return n;
            n.Mode = c.Mode; n.ApiBaseUrl = c.ApiBaseUrl; n.ApiKey = c.ApiKey; n.ApiModel = c.ApiModel;
            n.CliEngine = c.CliEngine; n.CliModel = c.CliModel;
            n.LastStatus = c.LastStatus; n.LastModel = c.LastModel; n.LastError = c.LastError;
            n.LastLatencyMs = c.LastLatencyMs; n.Calls = c.Calls; n.Failures = c.Failures;
            return n;
        }

        public static bool ApiConfigured(AiConfig c)
        {
            return c != null && !string.IsNullOrWhiteSpace(c.ApiBaseUrl) && !string.IsNullOrWhiteSpace(c.ApiKey) && !string.IsNullOrWhiteSpace(c.ApiModel);
        }

        public static string NormalizeMode(string mode)
        {
            string m = (mode ?? "auto").Trim().ToLowerInvariant();
            if (m != "auto" && m != "api" && m != "cli" && m != "off") m = "auto";
            return m;
        }

        // Human-readable "which brain will actually answer" label (used in UI + thinking bubble + message tag).
        public static string StatusLabel(AiConfig c)
        {
            if (c == null) return "未配置";
            string mode = NormalizeMode(c.Mode);
            if (mode == "off") return "已关闭（本地规则路由）";
            if (mode == "api" || (mode == "auto" && ApiConfigured(c)))
            {
                if (!ApiConfigured(c)) return "OpenAI 兼容 API（配置不完整）";
                return "API · " + (c.ApiModel ?? "").Trim();
            }
            string cli = (c.CliEngine ?? "Claude Code").Trim();
            if (cli.IndexOf("Codex", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Codex CLI · " + (string.IsNullOrWhiteSpace(c.CliModel) || string.Equals(c.CliModel.Trim(), "haiku", StringComparison.OrdinalIgnoreCase) ? "默认模型" : c.CliModel.Trim());
            return "Claude Code · " + (string.IsNullOrWhiteSpace(c.CliModel) ? "haiku" : c.CliModel.Trim());
        }

        public static AiBrainResult Fail(string error, string engine = "")
        {
            AiBrainResult r = new AiBrainResult();
            r.Ok = false;
            r.Error = string.IsNullOrEmpty(error) ? "未知错误" : error;
            r.Engine = engine ?? "";
            return r;
        }

        // ------------------------------------------------------------------ entry: AskBot
        public static AiBrainResult AskBot(AiConfig cfg, string systemPrompt, string userPrompt)
        {
            Func<AiConfig, string, string, AiBrainResult> hook = TestOverride;
            if (hook != null)
            {
                try { return hook(cfg, systemPrompt, userPrompt) ?? Fail("测试钩子返回空结果"); }
                catch (Exception ex) { return Fail("测试钩子异常：" + ex.Message); }
            }
            if (cfg == null) cfg = new AiConfig();
            string mode = NormalizeMode(cfg.Mode);
            if (mode == "off") return Fail("AI 调度大脑已关闭（Agents Hub → AI 大脑 可重新开启）", "已关闭");
            if (mode == "api")
            {
                if (!ApiConfigured(cfg)) return Fail("OpenAI 兼容 API 配置不完整：需要 Base URL、API Key 与模型名", "API");
                return AskBotByApi(cfg, systemPrompt, userPrompt);
            }
            if (mode == "auto" && ApiConfigured(cfg)) return AskBotByApi(cfg, systemPrompt, userPrompt);
            return AskBotByCli(cfg, systemPrompt, userPrompt);
        }

        // ------------------------------------------------------------------ API brain
        private static bool IsAnthropicBase(string baseUrl)
        {
            return !string.IsNullOrEmpty(baseUrl) && baseUrl.IndexOf("anthropic.com", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static AiBrainResult AskBotByApi(AiConfig cfg, string sys, string usr)
        {
            Stopwatch sw = Stopwatch.StartNew();
            string label = "API · " + (cfg.ApiModel ?? "").Trim();
            try
            {
                string content = IsAnthropicBase(cfg.ApiBaseUrl)
                    ? CallAnthropic(cfg, sys, usr, ApiTimeoutMs)
                    : CallOpenAiCompat(cfg, sys, usr, ApiTimeoutMs);
                sw.Stop();
                AiBrainResult r = ParseBotJson(content, label, (int)sw.ElapsedMilliseconds, 0m);
                if (!r.Ok) r.Error = "模型输出无法解析为调度 JSON：" + r.Error;
                return r;
            }
            catch (Exception ex)
            {
                sw.Stop();
                AiBrainResult r = Fail(FriendlyError(ex), label);
                r.LatencyMs = (int)sw.ElapsedMilliseconds;
                return r;
            }
        }

        private static string CallOpenAiCompat(AiConfig cfg, string sys, string usr, int timeoutMs)
        {
            string baseUrl = (cfg.ApiBaseUrl ?? "").Trim().TrimEnd('/');
            if (baseUrl.Length == 0) throw new InvalidOperationException("API Base URL 为空");
            string url = baseUrl.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase) ? baseUrl : baseUrl + "/chat/completions";
            JavaScriptSerializer ser = new JavaScriptSerializer();
            ser.MaxJsonLength = 16 * 1024 * 1024;
            Dictionary<string, object> body = new Dictionary<string, object>();
            body["model"] = (cfg.ApiModel ?? "").Trim();
            body["messages"] = new object[]
            {
                new Dictionary<string, object> { { "role", "system" }, { "content", sys } },
                new Dictionary<string, object> { { "role", "user" }, { "content", usr } }
            };
            body["temperature"] = 0.2;
            body["stream"] = false;
            string respText = HttpPostJson(url, "Bearer " + (cfg.ApiKey ?? "").Trim(), false, ser.Serialize(body), timeoutMs);
            Dictionary<string, object> root = null;
            try { root = ser.Deserialize<Dictionary<string, object>>(respText); } catch { }
            if (root == null) throw new InvalidOperationException("API 返回不是合法 JSON：" + Head(respText, 160));
            object choicesObj;
            if (!root.TryGetValue("choices", out choicesObj) || choicesObj == null)
                throw new InvalidOperationException("API 返回缺少 choices 字段：" + Head(respText, 160));
            IEnumerable choices = choicesObj as IEnumerable;
            if (choices != null && !(choicesObj is string))
            {
                foreach (object c in choices)
                {
                    Dictionary<string, object> cd = c as Dictionary<string, object>;
                    if (cd == null) continue;
                    object msgObj;
                    if (!cd.TryGetValue("message", out msgObj)) continue;
                    Dictionary<string, object> md = msgObj as Dictionary<string, object>;
                    if (md == null) continue;
                    object contentObj;
                    if (!md.TryGetValue("content", out contentObj) || contentObj == null) continue;
                    string plain = contentObj as string;
                    if (plain != null) return plain;
                    IEnumerable parts = contentObj as IEnumerable;
                    if (parts != null)
                    {
                        StringBuilder sb = new StringBuilder();
                        foreach (object p in parts)
                        {
                            Dictionary<string, object> pd = p as Dictionary<string, object>;
                            if (pd != null && pd.ContainsKey("text") && pd["text"] != null) sb.Append(Convert.ToString(pd["text"]));
                        }
                        if (sb.Length > 0) return sb.ToString();
                    }
                }
            }
            throw new InvalidOperationException("API 返回中没有可用的回答内容：" + Head(respText, 160));
        }

        private static string CallAnthropic(AiConfig cfg, string sys, string usr, int timeoutMs)
        {
            string baseUrl = (cfg.ApiBaseUrl ?? "").Trim().TrimEnd('/');
            string url = baseUrl;
            if (!url.EndsWith("/messages", StringComparison.OrdinalIgnoreCase))
                url = url.EndsWith("/v1", StringComparison.OrdinalIgnoreCase) ? url + "/messages" : url + "/v1/messages";
            JavaScriptSerializer ser = new JavaScriptSerializer();
            ser.MaxJsonLength = 16 * 1024 * 1024;
            Dictionary<string, object> body = new Dictionary<string, object>();
            body["model"] = (cfg.ApiModel ?? "").Trim();
            body["max_tokens"] = 2048;
            body["system"] = sys;
            body["messages"] = new object[]
            {
                new Dictionary<string, object> { { "role", "user" }, { "content", usr } }
            };
            string respText = HttpPostJson(url, "", true, ser.Serialize(body), timeoutMs, (cfg.ApiKey ?? "").Trim());
            Dictionary<string, object> root = null;
            try { root = ser.Deserialize<Dictionary<string, object>>(respText); } catch { }
            if (root == null) throw new InvalidOperationException("Anthropic API 返回不是合法 JSON：" + Head(respText, 160));
            object contentObj;
            if (!root.TryGetValue("content", out contentObj) || contentObj == null)
                throw new InvalidOperationException("Anthropic API 返回缺少 content：" + Head(respText, 160));
            IEnumerable parts = contentObj as IEnumerable;
            if (parts != null && !(contentObj is string))
            {
                StringBuilder sb = new StringBuilder();
                foreach (object p in parts)
                {
                    Dictionary<string, object> pd = p as Dictionary<string, object>;
                    if (pd != null && pd.ContainsKey("text") && pd["text"] != null) sb.Append(Convert.ToString(pd["text"]));
                }
                if (sb.Length > 0) return sb.ToString();
            }
            throw new InvalidOperationException("Anthropic API 返回中没有文本内容：" + Head(respText, 160));
        }

        private static string HttpPostJson(string url, string authorization, bool anthropic, string body, int timeoutMs, string apiKey = "")
        {
            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "POST";
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.ContentType = "application/json; charset=utf-8";
            req.Accept = "application/json";
            req.UserAgent = "BTX/1.0 AiBrain";
            req.KeepAlive = false;
            try { req.ServicePoint.Expect100Continue = false; } catch { }
            string low = url.ToLowerInvariant();
            if (low.IndexOf("://127.0.0.1") > 0 || low.IndexOf("://localhost") > 0 || low.IndexOf("://[::1]") > 0)
                req.Proxy = null; // loopback (local mock / self-hosted) never goes through a system proxy
            if (anthropic)
            {
                req.Headers["x-api-key"] = apiKey ?? "";
                req.Headers["anthropic-version"] = "2023-06-01";
            }
            else
            {
                req.Headers["Authorization"] = authorization ?? "";
            }
            byte[] bytes = Encoding.UTF8.GetBytes(body ?? "");
            req.ContentLength = bytes.Length;
            using (Stream rs = req.GetRequestStream()) rs.Write(bytes, 0, bytes.Length);
            try
            {
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    return sr.ReadToEnd();
            }
            catch (WebException wex)
            {
                string detail = wex.Message;
                try
                {
                    if (wex.Response != null)
                    {
                        using (HttpWebResponse er = (HttpWebResponse)wex.Response)
                        using (StreamReader sr = new StreamReader(er.GetResponseStream(), Encoding.UTF8))
                            detail = "HTTP " + (int)er.StatusCode + " " + Head(sr.ReadToEnd(), 260);
                    }
                }
                catch { }
                throw new InvalidOperationException("API 请求失败：" + detail);
            }
        }

        // ------------------------------------------------------------------ CLI brain (Claude Code)
        private static AiBrainResult AskBotByCli(AiConfig cfg, string sys, string usr)
        {
            string engine = (cfg.CliEngine ?? "Claude Code").Trim();
            if (engine.IndexOf("Codex", StringComparison.OrdinalIgnoreCase) >= 0) return AskBotCodex(cfg, sys, usr);
            return AskBotClaude(cfg, sys, usr);
        }

        private static AiBrainResult AskBotClaude(AiConfig cfg, string sys, string usr)
        {
            Stopwatch sw = Stopwatch.StartNew();
            string model = string.IsNullOrWhiteSpace(cfg.CliModel) ? "haiku" : cfg.CliModel.Trim();
            string fallbackLabel = "Claude Code · " + model;
            CliToolInfo info = null;
            try { info = CliDiscovery.GetClaude(false); } catch { }
            if (info == null || !info.Found || string.IsNullOrEmpty(info.ExePath))
                return Fail("未检测到本机 Claude Code CLI：请安装并登录 claude，或改用 OpenAI 兼容 API 模式", fallbackLabel);

            List<string> args = new List<string>();
            if (info.PrefixArgs != null && info.PrefixArgs.Count > 0) args.AddRange(info.PrefixArgs);
            args.Add("-p");
            args.Add("--output-format"); args.Add("json");
            args.Add("--model"); args.Add(model);
            args.Add("--tools"); args.Add("");
            args.Add("--no-session-persistence");
            args.Add("--effort"); args.Add("low");
            args.Add("--json-schema"); args.Add(BotSchema);
            string stdinText = "【系统指令】\n" + sys + "\n\n【本轮输入】\n" + usr + "\n";

            string stderr; int exitCode; bool timedOut;
            string stdout = RunProcess(info.ExePath, CliDiscovery.BuildArgumentString(args), stdinText, CliTimeoutMs, out stderr, out exitCode, out timedOut);
            sw.Stop();
            if (timedOut)
            {
                AiBrainResult to = Fail("Claude CLI 超时（" + (CliTimeoutMs / 1000) + " 秒未返回）", fallbackLabel);
                to.LatencyMs = (int)sw.ElapsedMilliseconds; return to;
            }

            JavaScriptSerializer ser = new JavaScriptSerializer();
            ser.MaxJsonLength = 16 * 1024 * 1024;
            Dictionary<string, object> outer = null;
            string trimmed = (stdout ?? "").Trim();
            try { outer = ser.Deserialize<Dictionary<string, object>>(trimmed); } catch { }
            if (outer == null)
            {
                int a = trimmed.IndexOf('{'); int b = trimmed.LastIndexOf('}');
                if (a >= 0 && b > a) { try { outer = ser.Deserialize<Dictionary<string, object>>(trimmed.Substring(a, b - a + 1)); } catch { } }
            }
            if (outer == null)
            {
                AiBrainResult bad = Fail("Claude CLI 输出不是合法 JSON（exit=" + exitCode + "）：" + Head(string.IsNullOrEmpty(stderr) ? trimmed : stderr, 200), fallbackLabel);
                bad.LatencyMs = (int)sw.ElapsedMilliseconds; return bad;
            }
            bool isErr = false;
            try { if (outer.ContainsKey("is_error") && outer["is_error"] != null) isErr = Convert.ToBoolean(outer["is_error"]); } catch { }
            string resultText = outer.ContainsKey("result") && outer["result"] != null ? Convert.ToString(outer["result"]) : "";
            if (isErr || exitCode != 0)
            {
                AiBrainResult bad = Fail("Claude CLI 报错：" + Head(string.IsNullOrEmpty(resultText) ? (stderr + " " + trimmed) : resultText, 240), fallbackLabel);
                bad.LatencyMs = (int)sw.ElapsedMilliseconds; return bad;
            }
            decimal cost = 0m;
            try
            {
                object c;
                if (outer.TryGetValue("total_cost_usd", out c) && c != null) cost = Convert.ToDecimal(c, CultureInfo.InvariantCulture);
            }
            catch { }
            string modelUsed = "";
            try
            {
                object mu;
                Dictionary<string, object> mud = outer.TryGetValue("modelUsage", out mu) ? mu as Dictionary<string, object> : null;
                if (mud != null && mud.Keys.Count > 0) modelUsed = mud.Keys.First();
            }
            catch { }
            string label = "Claude Code · " + (string.IsNullOrEmpty(modelUsed) ? model : modelUsed);
            AiBrainResult r = ParseBotJson(resultText, label, (int)sw.ElapsedMilliseconds, cost);
            if (!r.Ok) r.Error = "Claude CLI 输出无法解析为调度 JSON：" + r.Error;
            return r;
        }

        // ------------------------------------------------------------------ CLI brain (Codex)
        private static AiBrainResult AskBotCodex(AiConfig cfg, string sys, string usr)
        {
            Stopwatch sw = Stopwatch.StartNew();
            string fallbackLabel = "Codex CLI";
            CliToolInfo info = null;
            try { info = CliDiscovery.GetCodex(false); } catch { }
            if (info == null || !info.Found || string.IsNullOrEmpty(info.ExePath))
                return Fail("未检测到本机 Codex CLI：请安装并登录 codex，或把 CLI 引擎切换为 Claude Code / 改用 API 模式", fallbackLabel);

            string tmpDir = Path.Combine(Path.GetTempPath(), "btx-brain-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                Directory.CreateDirectory(tmpDir);
                string schemaPath = Path.Combine(tmpDir, "schema.json");
                string outPath = Path.Combine(tmpDir, "last.json");
                File.WriteAllText(schemaPath, BotSchema, new UTF8Encoding(false));
                List<string> args = new List<string>();
                if (info.PrefixArgs != null && info.PrefixArgs.Count > 0) args.AddRange(info.PrefixArgs);
                args.Add("exec");
                args.Add("--ephemeral");
                args.Add("--skip-git-repo-check");
                args.Add("-s"); args.Add("read-only");
                args.Add("-c"); args.Add("model_reasoning_effort=\"low\"");
                args.Add("-c"); args.Add("approval_policy=\"never\""); // 非交互 exec 不能弹审批：显式关闭审批（沙箱仍为 read-only）
                if (!string.IsNullOrWhiteSpace(cfg.CliModel) && !string.Equals(cfg.CliModel.Trim(), "haiku", StringComparison.OrdinalIgnoreCase)) { args.Add("-m"); args.Add(cfg.CliModel.Trim()); }
                args.Add("--output-schema"); args.Add(schemaPath);
                args.Add("-o"); args.Add(outPath);
                args.Add("-");
                string stdinText = "【系统指令】\n" + sys + "\n\n【本轮输入】\n" + usr + "\n";
                string stderr; int exitCode; bool timedOut;
                string stdout = RunProcess(info.ExePath, CliDiscovery.BuildArgumentString(args), stdinText, CliTimeoutMs, out stderr, out exitCode, out timedOut);
                sw.Stop();
                if (timedOut)
                {
                    AiBrainResult to = Fail("Codex CLI 超时（" + (CliTimeoutMs / 1000) + " 秒未返回）", fallbackLabel);
                    to.LatencyMs = (int)sw.ElapsedMilliseconds; return to;
                }
                string resultText = "";
                try { if (File.Exists(outPath)) resultText = File.ReadAllText(outPath, Encoding.UTF8); } catch { }
                if (exitCode != 0 || string.IsNullOrWhiteSpace(resultText))
                {
                    AiBrainResult bad = Fail("Codex CLI 执行失败（exit=" + exitCode + "）：" + Head(string.IsNullOrEmpty(stderr) ? stdout : stderr, 240), fallbackLabel);
                    bad.LatencyMs = (int)sw.ElapsedMilliseconds; return bad;
                }
                AiBrainResult r = ParseBotJson(resultText, fallbackLabel, (int)sw.ElapsedMilliseconds, 0m);
                if (!r.Ok) r.Error = "Codex CLI 输出无法解析为调度 JSON：" + r.Error;
                return r;
            }
            catch (Exception ex)
            {
                sw.Stop();
                AiBrainResult bad = Fail(FriendlyError(ex), fallbackLabel);
                bad.LatencyMs = (int)sw.ElapsedMilliseconds;
                return bad;
            }
            finally
            {
                try { if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true); } catch { }
            }
        }

        private static string RunProcess(string exe, string args, string stdinText, int timeoutMs, out string stderr, out int exitCode, out bool timedOut)
        {
            stderr = ""; exitCode = -1; timedOut = false;
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = exe;
            psi.Arguments = args;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardInput = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;
            try { psi.WorkingDirectory = Path.GetTempPath(); } catch { }
            StringBuilder errBuf = new StringBuilder();
            using (Process p = new Process())
            {
                p.StartInfo = psi;
                p.ErrorDataReceived += (s, e) =>
                {
                    if (e.Data == null) return;
                    lock (errBuf) { if (errBuf.Length < 6000) errBuf.AppendLine(e.Data); }
                };
                p.Start();
                p.BeginErrorReadLine();
                Task<string> outTask = p.StandardOutput.ReadToEndAsync();
                try
                {
                    if (stdinText != null)
                    {
                        // .NET Framework 4.6.1 的 StandardInput 按控制台代码页（GBK）写管道，Codex 会以「input is not valid UTF-8」拒收；
                        // 这里直接向底层管道写 UTF-8 无 BOM 字节（StreamWriter 缓冲区此时为空，不会与字节写入冲突）。
                        byte[] inBytes = new UTF8Encoding(false).GetBytes(stdinText);
                        Stream inStream = p.StandardInput.BaseStream;
                        inStream.Write(inBytes, 0, inBytes.Length);
                        inStream.Flush();
                    }
                    p.StandardInput.Close(); // 关闭句柄后子进程才会读到 EOF 并开始执行
                }
                catch { }
                if (!p.WaitForExit(timeoutMs))
                {
                    timedOut = true;
                    try { p.Kill(); } catch { }
                    try { p.WaitForExit(3000); } catch { }
                }
                else
                {
                    exitCode = p.ExitCode;
                }
                string stdout = "";
                try { if (outTask.Wait(4000)) stdout = outTask.Result ?? ""; } catch { }
                lock (errBuf) { stderr = errBuf.ToString().Trim(); }
                return stdout;
            }
        }

        // ------------------------------------------------------------------ structured JSON parsing
        public static string ExtractJsonObject(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            string s = text.Trim();
            if (s.StartsWith("```", StringComparison.Ordinal))
            {
                int nl = s.IndexOf('\n');
                if (nl > 0) s = s.Substring(nl + 1);
                int fence = s.LastIndexOf("```", StringComparison.Ordinal);
                if (fence >= 0) s = s.Substring(0, fence);
                s = s.Trim();
            }
            int start = s.IndexOf('{');
            if (start < 0) return null;
            bool inStr = false, esc = false;
            int depth = 0;
            for (int i = start; i < s.Length; i++)
            {
                char c = s[i];
                if (inStr)
                {
                    if (esc) esc = false;
                    else if (c == '\\') esc = true;
                    else if (c == '"') inStr = false;
                    continue;
                }
                if (c == '"') { inStr = true; continue; }
                if (c == '{') depth++;
                else if (c == '}')
                {
                    depth--;
                    if (depth == 0) return s.Substring(start, i - start + 1);
                }
            }
            return s.Substring(start);
        }

        public static AiBrainResult ParseBotJson(string text, string engineLabel, int latencyMs, decimal costUsd)
        {
            AiBrainResult r = new AiBrainResult();
            r.Ok = false;
            r.Engine = engineLabel ?? "";
            r.LatencyMs = latencyMs;
            r.CostUsd = costUsd;
            string json = ExtractJsonObject(text);
            if (json == null) { r.Error = "模型输出未包含 JSON 对象"; return r; }
            Dictionary<string, object> root = null;
            try
            {
                JavaScriptSerializer ser = new JavaScriptSerializer();
                ser.MaxJsonLength = 16 * 1024 * 1024;
                root = ser.Deserialize<Dictionary<string, object>>(json);
            }
            catch (Exception ex) { r.Error = "JSON 解析失败：" + ex.Message; return r; }
            if (root == null) { r.Error = "JSON 解析结果为空"; return r; }

            string intent = root.ContainsKey("intent") && root["intent"] != null ? Convert.ToString(root["intent"]).Trim().ToLowerInvariant() : "";
            if (intent != "chat" && intent != "dispatch" && intent != "schedule") intent = "chat";
            r.Reply = root.ContainsKey("reply") && root["reply"] != null ? Convert.ToString(root["reply"]).Trim() : "";

            r.Tasks = new List<BotTaskSpec>();
            object tasksObj;
            if (root.TryGetValue("tasks", out tasksObj) && tasksObj != null && !(tasksObj is string))
            {
                IEnumerable en = tasksObj as IEnumerable;
                if (en != null)
                {
                    foreach (object o in en)
                    {
                        Dictionary<string, object> td = o as Dictionary<string, object>;
                        if (td == null) continue;
                        BotTaskSpec t = new BotTaskSpec();
                        t.Title = td.ContainsKey("title") && td["title"] != null ? Convert.ToString(td["title"]).Trim() : "";
                        t.Assistant = td.ContainsKey("assistant") && td["assistant"] != null ? Convert.ToString(td["assistant"]).Trim() : "";
                        t.Prompt = td.ContainsKey("prompt") && td["prompt"] != null ? Convert.ToString(td["prompt"]).Trim() : "";
                        object par;
                        if (td.TryGetValue("parallel", out par) && par != null) { try { t.Parallel = Convert.ToBoolean(par); } catch { } }
                        if (t.Title.Length == 0 && t.Prompt.Length == 0) continue;
                        r.Tasks.Add(t);
                    }
                }
            }
            if (r.Tasks.Count > 3) r.Tasks.RemoveRange(3, r.Tasks.Count - 3);

            object schedObj;
            if (root.TryGetValue("schedule", out schedObj) && schedObj != null)
            {
                Dictionary<string, object> sd = schedObj as Dictionary<string, object>;
                if (sd != null)
                {
                    r.ScheduleName = sd.ContainsKey("name") && sd["name"] != null ? Convert.ToString(sd["name"]).Trim() : "";
                    r.SchedulePrompt = sd.ContainsKey("prompt") && sd["prompt"] != null ? Convert.ToString(sd["prompt"]).Trim() : "";
                    if (sd.ContainsKey("interval_minutes") && sd["interval_minutes"] != null)
                    {
                        try { r.ScheduleIntervalMinutes = Convert.ToInt32(sd["interval_minutes"]); } catch { }
                    }
                }
            }
            if (intent == "schedule" && r.ScheduleIntervalMinutes <= 0)
            {
                intent = "chat";
                if (r.Reply.Length == 0) r.Reply = "我理解这是周期性需求，请告诉我希望的间隔（例如每 30 分钟 / 每天 9 点）。";
            }
            if (intent == "dispatch" && r.Tasks.Count == 0)
            {
                intent = "chat";
                if (r.Reply.Length == 0) r.Reply = "需要我派给哪位助手执行哪项任务？请补充目标。";
            }
            if (intent != "dispatch" && r.Tasks.Count > 0) r.Tasks.Clear(); // chat / schedule 永不携带任务
            if (r.Reply.Length == 0)
            {
                if (intent == "dispatch") r.Reply = "已安排 " + r.Tasks.Count + " 项任务，各助手将在独立会话中真实执行，完成后结果回到这里。";
                else if (intent == "schedule") r.Reply = "已识别为周期性任务，将创建自动化。";
                else r.Reply = "（模型未返回文字回复）";
            }
            r.Intent = intent;
            r.Ok = true;
            return r;
        }

        // ------------------------------------------------------------------ prompt builder (BTX Bot)
        public static string RoleOf(AppState st)
        {
            if (st == null) return "Member";
            MemberInfo mi = (st.MembersRoster ?? new List<MemberInfo>()).FirstOrDefault(x => x.Name == st.ActiveMemberName);
            return mi != null && !string.IsNullOrEmpty(mi.Role) ? mi.Role : "Member";
        }

        public static void BuildBotPrompt(AiConfig cfg, AppState st, SpaceInfo sp, Channel ch, string prompt, out string systemPrompt, out string userPrompt)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("你是 BTX 第一代（多智能体协作工作台）的协调器「BTX Bot」，由真实大模型驱动。你的职责：理解用户消息的真实意图，决定直接答复、拆解派单给合适的助手、或创建周期自动化；只输出一个符合 JSON Schema 的 JSON 对象，不要 Markdown 代码块，不要 JSON 以外的任何文字。");
            sb.AppendLine();
            sb.AppendLine("【可用助手（assistant 字段只能从下面列表里选 Name 或 Handle 原文，禁止编造新助手，也禁止填模型名）】");
            List<Assistant> pool = (st.Assistants ?? new List<Assistant>()).Where(a => !a.IsBot).ToList();
            if (pool.Count == 0) sb.AppendLine("（当前没有可用助手：此时 intent 只能是 chat 或 schedule）");
            foreach (Assistant a in pool)
            {
                sb.AppendLine("- " + a.Name + "（" + a.Handle + "）｜职责：" + (a.Job ?? "") + "｜执行：" + a.Agent + (string.IsNullOrEmpty(a.Model) ? "" : " · " + a.Model) + "｜专长：" + string.Join("、", (a.Skills ?? new List<string>()).ToArray()));
            }
            sb.AppendLine();
            sb.AppendLine("【输出字段规则】");
            sb.AppendLine("1. intent 三选一：");
            sb.AppendLine("   · \"chat\"：闲聊、问候、咨询、询问工作台/助手/工作项情况，或信息不足需要先反问。tasks 必须是空数组 []，reply 直接、简洁回答（只能引用下方快照里的事实，不要编造数据）。");
            sb.AppendLine("   · \"dispatch\"：用户要完成具体工作。在 tasks 里给出 1~3 个任务，每个任务会由对应助手在独立 CLI 会话中真实执行。");
            sb.AppendLine("   · \"schedule\"：用户要周期/定时执行（每天、每周、每小时、每 N 分钟等）。填写 schedule 对象，tasks 必须为空数组 []，reply 告知将创建自动化。");
            sb.AppendLine("2. schedule 字段每次都必须出现：不是定时意图时填 {\"name\":\"\",\"prompt\":\"\",\"interval_minutes\":0}；定时意图时 name 不超过 14 个字，prompt 写清每次要执行的完整指令，interval_minutes 为分钟数（每天=1440、每周=10080、每小时=60，最小 10）。");
            sb.AppendLine("3. 派单粒度（帮用户节省真实模型额度）：默认只派给最匹配的 1 位助手；只有用户明确要求并行/分工/拆解/多路/同时派，或任务明显跨越多个专业领域且可独立并行时，才拆成 2~3 个 tasks；用户点名 @handle 或助手名字时必须派给该助手。");
            sb.AppendLine("4. 每个 task：title（不超过 18 个字的短标题）；assistant（上方列表里的 Name 或 Handle 原文）；prompt（写给该助手独立会话的完整自包含指令：背景、目标、验收标准、输出要求，不要假设它能看到聊天记录）；parallel（是否与其他任务并行，独立任务填 true，单任务填 false）。");
            sb.AppendLine("5. reply：发给用户看的中文简短回复（1~3 句）。dispatch 时说明派给了谁、为什么；不要伪造执行结果。");
            systemPrompt = sb.ToString();

            StringBuilder u = new StringBuilder();
            u.AppendLine("【工作台实时快照】");
            u.AppendLine("成员：" + st.ActiveMemberName + "（角色 " + RoleOf(st) + "）｜当前时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm") + "｜空间：" + sp.Name + "（" + sp.Kind + (sp.IsCollab ? " · 协作空间" : "") + "）");
            List<WorkItem> wis = (st.WorkItems ?? new List<WorkItem>()).Where(w => (w.SpaceId ?? "local") == sp.Id && w.State != "Done").ToList();
            u.AppendLine("进行中的工作项（" + wis.Count + "）：" + (wis.Count == 0 ? "无" : string.Join("；", wis.Take(6).Select(w => w.Title + "[" + w.State + " → " + string.Join("/", (w.Assignees ?? new List<string>()).ToArray()) + "]").ToArray())));
            List<Automation> aus = (st.Automations ?? new List<Automation>()).Where(a => (a.SpaceId ?? "local") == sp.Id).ToList();
            u.AppendLine("已有自动化（" + aus.Count + "）：" + (aus.Count == 0 ? "无" : string.Join("；", aus.Take(6).Select(a => a.Name + "（" + a.Schedule + "）").ToArray())));
            u.AppendLine("最近对话（旧→新）：");
            List<ChatMessage> msgs = ch != null && ch.Messages != null ? ch.Messages : new List<ChatMessage>();
            List<ChatMessage> recent = new List<ChatMessage>();
            foreach (ChatMessage m in msgs) { if (m != null && (m.Kind == "user" || m.Kind == "bot")) recent.Add(m); }
            if (recent.Count > 0 && recent[recent.Count - 1].Kind == "user" && (recent[recent.Count - 1].Text ?? "").Trim() == (prompt ?? "").Trim())
                recent.RemoveAt(recent.Count - 1);
            recent = recent.Skip(Math.Max(0, recent.Count - 8)).ToList();
            if (recent.Count == 0) u.AppendLine("（无历史对话）");
            foreach (ChatMessage m in recent)
            {
                string t = (m.Text ?? "").Replace("\r", " ").Replace("\n", " ");
                if (t.Length > 240) t = t.Substring(0, 240) + "…";
                u.AppendLine((m.Kind == "user" ? (string.IsNullOrEmpty(m.Sender) ? "用户" : m.Sender) : "BTX Bot") + "：" + t);
            }
            u.AppendLine();
            u.AppendLine("【用户新消息】");
            u.AppendLine(prompt ?? "");
            u.AppendLine();
            u.AppendLine("请只输出符合 JSON Schema 的 JSON。");
            userPrompt = u.ToString();
        }

        // ------------------------------------------------------------------ real connection test (UI button)
        public static AiBrainResult TestConnection(AiConfig cfg)
        {
            string nonce = Guid.NewGuid().ToString("N").Substring(0, 6);
            string sys = "你是 BTX 的 AI 大脑连通性测试助手。只输出一个符合 JSON Schema 的 JSON：intent 固定填 \"chat\"；reply 用一句中文确认连通正常并带上用户给出的编号；tasks 填空数组 []；schedule 填 {\"name\":\"\",\"prompt\":\"\",\"interval_minutes\":0}。";
            string usr = "连通性测试编号：" + nonce + "。请回复：BTX AI 大脑连通正常（编号 " + nonce + "）。";
            AiBrainResult r;
            try { r = AskBot(cfg, sys, usr); }
            catch (Exception ex) { r = Fail(FriendlyError(ex)); }
            if (r != null) r.ScheduleName = nonce; // remember nonce for the UI detail line
            return r;
        }

        // ------------------------------------------------------------------ small helpers
        public static string Head(string s, int n)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string t = s.Replace("\r", " ").Replace("\n", " ").Trim();
            return t.Length <= n ? t : t.Substring(0, n) + "…";
        }

        private static string FriendlyError(Exception ex)
        {
            if (ex == null) return "未知错误";
            string msg = ex.Message ?? "";
            if (ex is WebException)
            {
                WebException we = (WebException)ex;
                if (we.Status == WebExceptionStatus.Timeout) return "API 请求超时（" + (ApiTimeoutMs / 1000) + " 秒）";
                if (we.Status == WebExceptionStatus.ConnectFailure) return "API 无法连接（检查 Base URL 与网络）：" + Head(msg, 120);
            }
            return Head(msg, 300);
        }
    }
}

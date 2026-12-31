using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace Chalkak
{
    /// <summary>
    /// 월 구독으로 AI 쓰기. 이 PC 에 설치된 공식 프로그램(Claude Code / Codex)을 그대로 실행한다.
    /// 로그인은 그 프로그램이 직접 하며, 찰칵은 로그인 정보를 읽거나 저장하지 않는다.
    /// </summary>
    internal static class PlanClient
    {
        public enum State { NotInstalled, SignedOut, Ready, NotPlan }

        public static string ToolName(AiProvider p) { return p.Id == "claude" ? "Claude Code" : "Codex"; }
        public static string GuidePage(AiProvider p) { return p.Id == "claude" ? "https://code.claude.com/docs/en/setup" : "https://learn.chatgpt.com/docs/codex/cli"; }

#if CHALKAK_TEST
        internal static string TestDir;
#endif

        /// <summary>설치된 프로그램 위치. 없으면 null</summary>
        public static string Find(AiProvider p)
        {
            string name = p.Id == "claude" ? "claude" : "codex";
            var dirs = new List<string>();
#if CHALKAK_TEST
            if (TestDir != null) dirs.Add(TestDir); else
#endif
            {
                string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                dirs.Add(Path.Combine(home, ".local", "bin"));
                if (p.Id == "claude") dirs.Add(Path.Combine(roaming, "npm", "node_modules", "@anthropic-ai", "claude-code", "bin"));
                dirs.Add(Path.Combine(roaming, "npm"));
                // 찰칵을 켠 뒤에 설치했을 수도 있으므로 지금 등록된 PATH 도 읽는다
                foreach (var path in new[] { Environment.GetEnvironmentVariable("PATH"), RegPath(Registry.CurrentUser, "Environment"),
                    RegPath(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\Environment") })
                    if (path != null) dirs.AddRange(path.Split(';').Select(d => Environment.ExpandEnvironmentVariables(d.Trim().Trim('"'))).Where(d => d.Length > 3 && Path.IsPathRooted(d)));
            }
            foreach (var d in dirs)
                foreach (var ext in new[] { ".exe", ".cmd" })
                {
                    try { string f = Path.Combine(d, name + ext); if (File.Exists(f)) return f; } catch { }
                }
            return null;
        }

        static string RegPath(RegistryKey root, string sub)
        {
            try { using (var k = root.OpenSubKey(sub)) return k == null ? null : k.GetValue("Path") as string; } catch { return null; }
        }

        class Result { public int Code; public string Out, Err; }

        static ProcessStartInfo Info(string exe, IEnumerable<string> args)
        {
            var psi = new ProcessStartInfo { UseShellExecute = false };
            if (exe.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase))
            {
                psi.FileName = "cmd.exe";                                // 명령줄에는 찰칵이 정한 옵션만 들어가고, 캡처한 글자는 표준 입력으로만 보낸다
                psi.Arguments = "/d /s /c \"\"" + exe + "\" " + string.Join(" ", args.Select(a => "\"" + a + "\"")) + "\"";
            }
            else { psi.FileName = exe; foreach (var a in args) psi.ArgumentList.Add(a); }
            // API 키가 환경 변수에 있으면 구독 대신 요금이 나가므로 넘기지 않는다
            foreach (var k in new[] { "ANTHROPIC_API_KEY", "ANTHROPIC_AUTH_TOKEN", "ANTHROPIC_BASE_URL", "CLAUDE_CODE_USE_BEDROCK", "CLAUDE_CODE_USE_VERTEX", "CLAUDE_CODE_USE_FOUNDRY", "OPENAI_API_KEY", "CODEX_API_KEY", "OPENAI_BASE_URL" })
                psi.Environment.Remove(k);
            return psi;
        }

        static async Task<Result> Run(string exe, IEnumerable<string> args, string dir, string input, int timeoutSec)
        {
            var utf8 = new UTF8Encoding(false);
            var psi = Info(exe, args);
            psi.WorkingDirectory = dir; psi.CreateNoWindow = true;
            psi.RedirectStandardInput = psi.RedirectStandardOutput = psi.RedirectStandardError = true;
            psi.StandardInputEncoding = psi.StandardOutputEncoding = psi.StandardErrorEncoding = utf8;
            using (var pr = new Process { StartInfo = psi })
            {
                pr.Start();
                var o = pr.StandardOutput.ReadToEndAsync(); var e = pr.StandardError.ReadToEndAsync();
                try { if (input != null) await pr.StandardInput.WriteAsync(input).ConfigureAwait(false); pr.StandardInput.Close(); } catch (IOException) { }
                var all = Task.WhenAll(o, e, pr.WaitForExitAsync());
                if (await Task.WhenAny(all, Task.Delay(timeoutSec * 1000)).ConfigureAwait(false) != all)
                {
                    try { pr.Kill(true); } catch { }
                    throw new AiException("답이 너무 늦어서 멈췄어요. 잠시 뒤 다시 해 주세요.");
                }
                return new Result { Code = pr.ExitCode, Out = o.Result, Err = e.Result };
            }
        }

        static string NewDir()
        {
            string d = Path.Combine(AppSettings.TempRoot, "ai", Guid.NewGuid().ToString("N"));   // 다른 파일이 없는 빈 폴더에서 실행
            Directory.CreateDirectory(d);
            return d;
        }

        /// <summary>설치와 로그인 상태만 확인한다. AI 에게는 아무것도 보내지 않는다.</summary>
        public static async Task<State> CheckAsync(AiProvider p)
        {
            string exe = await Task.Run(() => Find(p));
            if (exe == null) return State.NotInstalled;
            string dir = NewDir();
            try
            {
                var r = await Run(exe, p.Id == "claude" ? new[] { "auth", "status" } : new[] { "login", "status" }, dir, null, 30);
                if (r.Code != 0) return State.SignedOut;
                if (p.Id != "claude") return (r.Out + r.Err).Contains("ChatGPT") ? State.Ready : State.NotPlan;
                int a = r.Out.IndexOf('{'), b = r.Out.LastIndexOf('}');
                if (a < 0 || b < a) return State.SignedOut;
                using (var d = JsonDocument.Parse(r.Out.Substring(a, b - a + 1)))
                {
                    JsonElement m;
                    string how = d.RootElement.TryGetProperty("authMethod", out m) ? m.GetString() : "";
                    return how == "claude.ai" || how == "oauth_token" ? State.Ready : State.NotPlan;
                }
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }

        /// <summary>공식 프로그램의 로그인 창을 연다.</summary>
        public static void OpenLogin(AiProvider p)
        {
            string exe = Find(p);
            if (exe == null) return;
            Process.Start(Info(exe, p.Id == "claude" ? new[] { "auth", "login" } : new[] { "login" }));
        }

        public static async Task<string> AskAsync(AiProvider p, string prompt, byte[] jpeg)
        {
            string exe = Find(p);
            if (exe == null) throw new AiException(ToolName(p) + "가 설치되어 있지 않아요. 설정 > 연결을 확인해 주세요.");
            string dir = NewDir();
            try { return p.Id == "claude" ? await Claude(exe, dir, p, prompt, jpeg).ConfigureAwait(false) : await Codex(exe, dir, p, prompt, jpeg).ConfigureAwait(false); }
            catch (System.ComponentModel.Win32Exception) { throw new AiException(ToolName(p) + "를 실행하지 못했어요."); }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }

        static async Task<string> Claude(string exe, string dir, AiProvider p, string prompt, byte[] jpeg)
        {
            object text = new { type = "text", text = prompt };
            object[] content = jpeg == null ? new[] { text }
                : new[] { new { type = "image", source = new { type = "base64", media_type = "image/jpeg", data = Convert.ToBase64String(jpeg) } }, text };
            string msg = JsonSerializer.Serialize(new
            {
                type = "user",
                message = new { role = "user", content }
            }) + "\n";
            var r = await Run(exe, new[] { "-p", "--input-format", "stream-json", "--output-format", "stream-json", "--verbose", "--safe-mode", "--strict-mcp-config",
                "--tools", "", "--disable-slash-commands", "--no-session-persistence", "--model", AppSettings.Current.AiBest ? "sonnet" : "haiku", "--effort", "low",
                "--system-prompt", "You help a screen capture app. Answer only what is asked, with no tools." }, dir, msg, 150).ConfigureAwait(false);
            string answer = null, error = "";
            foreach (var line in r.Out.Split('\n'))
            {
                if (!line.StartsWith("{")) continue;
                try
                {
                    using (var d = JsonDocument.Parse(line))
                    {
                        var e = d.RootElement; JsonElement t, res, bad;
                        if (!e.TryGetProperty("type", out t) || t.GetString() != "result") continue;
                        string text = e.TryGetProperty("result", out res) && res.ValueKind == JsonValueKind.String ? res.GetString() : "";
                        if (e.TryGetProperty("is_error", out bad) && bad.ValueKind == JsonValueKind.True) error = text; else answer = text;
                    }
                }
                catch (JsonException) { }
            }
            if (!string.IsNullOrWhiteSpace(answer)) return answer;
            throw Explain(p, error + " " + r.Err);
        }

        static async Task<string> Codex(string exe, string dir, AiProvider p, string prompt, byte[] jpeg)
        {
            var args = new List<string> { "exec", "--ephemeral", "--ignore-user-config", "--ignore-rules", "--skip-git-repo-check", "--sandbox", "read-only", "--color", "never",
                "-c", "features.shell_tool=false", "-c", "features.unified_exec=false", "-c", "model_reasoning_effort=low", "-m", p.Model,
                "-o", "answer.txt" };
            if (jpeg != null) { File.WriteAllBytes(Path.Combine(dir, "capture.jpg"), jpeg); args.Add("--image"); args.Add("capture.jpg"); }
            args.Add("-");
            var r = await Run(exe, args, dir, prompt, 150).ConfigureAwait(false);
            string f = Path.Combine(dir, "answer.txt");
            string answer = r.Code == 0 ? (File.Exists(f) ? File.ReadAllText(f) : r.Out) : "";
            if (!string.IsNullOrWhiteSpace(answer)) return answer;
            throw Explain(p, r.Err + " " + r.Out);
        }

        static AiException Explain(AiProvider p, string raw)
        {
            Func<string, bool> has = s => raw.IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0;
            string tool = ToolName(p);
            if (has("not logged in") || has("/login") || has("401") || has("authentication")) return new AiException(tool + " 로그인이 필요해요. 설정 > 연결에서 로그인해 주세요.");
            if (has("limit") || has("429")) return new AiException(p.Name + " 구독의 사용 한도에 걸렸어요. 한도가 풀리면 다시 해 주세요.");
            if (has("unknown option") || has("unexpected argument") || has("unknown configuration")) return new AiException(tool + "가 오래된 버전이에요. 업데이트한 뒤 다시 해 주세요.");
            if (has("model")) return new AiException("이 구독에서는 고른 품질의 모델을 쓸 수 없어요. 설정 > 연결에서 품질을 바꿔 보세요.");
            return new AiException(tool + "가 답하지 못했어요. 설정 > 연결에서 상태를 확인해 주세요.");
        }
    }
}

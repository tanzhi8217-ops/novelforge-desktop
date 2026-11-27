using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace NovelForge {
    public enum ModelRole {
        Writer,
        Logic
    }

    public interface IModelClient {
        Task<string> GenerateAsync(ModelRole role, string prompt, int maxTokens, IProgress<string> progress, CancellationToken token);
        string Describe(ModelRole role);
    }

    public sealed class DefaultModelClient : IModelClient {
        readonly Library library;
        readonly Book book;

        public DefaultModelClient(Library library, Book book) {
            this.library = library;
            this.book = book;
        }

        public string Describe(ModelRole role) {
            if (role == ModelRole.Writer && book != null && !string.IsNullOrEmpty(book.LocalModel)) {
                return "执笔·本地LoRA模型";
            }
            if (role == ModelRole.Logic && !library.Prefs.DualModelEnabled && book != null && !string.IsNullOrEmpty(book.LocalModel)) {
                return "逻辑·本地LoRA模型";
            }
            ModelProfile profile = library.Prefs.ResolveProfile(role);
            string roleTag = library.Prefs.DualModelEnabled
                ? (role == ModelRole.Logic ? "逻辑大脑·" : "正文执笔·")
                : "";
            string name = profile.Engine == "api"
                ? (string.IsNullOrWhiteSpace(profile.Model) ? "兼容接口" : profile.Model)
                : "本机 Codex";
            return roleTag + name;
        }

        public async Task<string> GenerateAsync(ModelRole role, string prompt, int maxTokens, IProgress<string> progress, CancellationToken token) {
            bool useLocal = false;
            if (book != null && !string.IsNullOrEmpty(book.LocalModel)) {
                if (role == ModelRole.Writer || !library.Prefs.DualModelEnabled) {
                    useLocal = true;
                }
            }
            if (useLocal) {
                var trainer = new Training(library.Root, book);
                return (await trainer.Generate(book.LocalModel, prompt, false, maxTokens, progress, token)).Text;
            }
            return await Engine.Generate(library.Prefs, role, prompt, token);
        }
    }

    public static class Engine {
        public static string FindCodex() {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string cache = Path.Combine(local, "OpenAI", "Codex", "bin");
            if (Directory.Exists(cache)) {
                foreach (string dir in Directory.GetDirectories(cache).OrderByDescending(Directory.GetLastWriteTimeUtc)) {
                    string exe = Path.Combine(dir, "codex.exe");
                    if (File.Exists(exe)) return exe;
                }
            }
            string npm = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm", "node_modules", "@openai", "codex");
            if (Directory.Exists(npm)) {
                string exe = Directory.GetFiles(npm, "codex.exe", SearchOption.AllDirectories).FirstOrDefault();
                if (exe != null) return exe;
            }
            foreach (string dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')) {
                if (!Path.IsPathRooted(dir.Trim('"'))) continue;
                string exe = Path.Combine(dir.Trim('"'), "codex.exe");
                if (File.Exists(exe)) return exe;
            }
            return null;
        }

        public static string Protect(string key) {
            if (string.IsNullOrEmpty(key)) return "";
            return Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(key), null, DataProtectionScope.CurrentUser));
        }

        public static string Unprotect(string key) {
            if (string.IsNullOrEmpty(key)) return "";
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(key), null, DataProtectionScope.CurrentUser));
        }

        public static Uri ChatUri(string endpoint) {
            Uri uri;
            if (!Uri.TryCreate((endpoint ?? "").Trim().TrimEnd('/') + "/", UriKind.Absolute, out uri) ||
                !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment)
                || (uri.Scheme != "https" && !(uri.Scheme == "http" && uri.IsLoopback)))
                throw new ArgumentException("接口地址请输入 HTTPS 根路径，例如 https://api.openai.com/v1。本机模型也支持 http://localhost:11434/v1。");
            return new Uri(uri, "chat/completions");
        }

        public static bool IsSameOrigin(string firstEndpoint, string secondEndpoint) {
            try {
                Uri a = ChatUri(firstEndpoint);
                Uri b = ChatUri(secondEndpoint);
                return string.Equals(a.Scheme, b.Scheme, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(a.Host, b.Host, StringComparison.OrdinalIgnoreCase)
                    && a.Port == b.Port;
            } catch {
                return false;
            }
        }

        public static Task<string> Generate(Preferences prefs, string prompt, CancellationToken token) {
            return Generate(prefs, ModelRole.Writer, prompt, token);
        }

        public static Task<string> Generate(Preferences prefs, ModelRole role, string prompt, CancellationToken token) {
            ModelProfile profile = prefs.ResolveProfile(role);
            return GenerateProfile(profile, prompt, token);
        }

        public static async Task<string> GenerateProfile(ModelProfile profile, string prompt, CancellationToken token) {
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token)) {
                timeout.CancelAfter(TimeSpan.FromMinutes(8));
                try {
                    string result = profile.Engine == "api"
                        ? await Api(profile, prompt, timeout.Token)
                        : await Task.Run(() => Codex(prompt, timeout.Token), timeout.Token);
                    if (string.IsNullOrWhiteSpace(result))
                        throw new InvalidOperationException("模型返回了空内容，请调整要求后重试。");
                    return result.Trim();
                } catch (OperationCanceledException) {
                    if (!token.IsCancellationRequested)
                        throw new TimeoutException("模型等待超时，请缩短本次要求或重试。");
                    throw;
                }
            }
        }

        static string Codex(string prompt, CancellationToken token) {
            string exe = FindCodex();
            if (exe == null) throw new InvalidOperationException("未找到 Codex 命令行。请在“模型设置”中配置兼容接口，或安装并登录 Codex CLI。");
            string dir = Path.Combine(Path.GetTempPath(), "NovelForge-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, "draft.txt");
            try {
                var info = new ProcessStartInfo(exe, "exec --ignore-user-config --skip-git-repo-check --ephemeral -s read-only --disable shell_tool --disable apps --disable plugins -c web_search=disabled -c model_reasoning_effort=low -o draft.txt -") {
                    WorkingDirectory = dir,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };
                using (var p = new Process { StartInfo = info }) {
                    p.Start();
                    using (token.Register(() => { try { if (!p.HasExited) p.Kill(); } catch (InvalidOperationException) { } })) {
                        var output = p.StandardOutput.ReadToEndAsync();
                        var error = p.StandardError.ReadToEndAsync();
                        byte[] data = new UTF8Encoding(false).GetBytes(prompt);
                        try {
                            p.StandardInput.BaseStream.Write(data, 0, data.Length);
                            p.StandardInput.Close();
                        } catch (IOException) {
                            token.ThrowIfCancellationRequested();
                            if (!p.HasExited) throw;
                        }
                        p.WaitForExit();
                        Task.WaitAll(output, error);
                        token.ThrowIfCancellationRequested();
                        if (p.ExitCode != 0 || !File.Exists(file)) {
                            string log = error.Result.ToLowerInvariant();
                            if (log.Contains("401") || log.Contains("not logged") || log.Contains("unauthorized"))
                                throw new InvalidOperationException("Codex 登录已失效，请在命令行运行 codex login 后重试。");
                            if (log.Contains("429") || log.Contains("usage limit"))
                                throw new InvalidOperationException("模型额度或调用频率已到上限，请稍后重试或更换模型。");
                            throw new InvalidOperationException("Codex 生成失败（退出码 " + p.ExitCode + "）。请检查网络和 Codex 登录，或在模型设置中更换接口。");
                        }
                        return File.ReadAllText(file, Encoding.UTF8);
                    }
                }
            } finally {
                try { if (File.Exists(file)) File.Delete(file); Directory.Delete(dir); } catch (IOException) { }
            }
        }

        static async Task<string> Api(ModelProfile profile, string prompt, CancellationToken token) {
            var uri = ChatUri(profile.Endpoint);
            if (string.IsNullOrWhiteSpace(profile.Model))
                throw new ArgumentException("请先在模型设置中填写模型名称。");
            using (var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = System.Threading.Timeout.InfiniteTimeSpan })
            using (var req = new HttpRequestMessage(HttpMethod.Post, uri)) {
                string key = Unprotect(profile.ProtectedKey);
                if (!string.IsNullOrWhiteSpace(key))
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
                var body = new { model = profile.Model, messages = new[] { new { role = "user", content = prompt } }, stream = false };
                req.Content = new StringContent(Library.Json().Serialize(body), Encoding.UTF8, "application/json");
                using (var response = await http.SendAsync(req, token)) {
                    if (!response.IsSuccessStatusCode)
                        throw new InvalidOperationException("模型接口返回 HTTP " + (int)response.StatusCode + "。请检查地址、模型名称、密钥和额度。");
                    var reply = Library.Json().Deserialize<ApiReply>(await response.Content.ReadAsStringAsync());
                    return reply != null && reply.choices != null && reply.choices.Length > 0 && reply.choices[0].message != null
                        ? reply.choices[0].message.content : "";
                }
            }
        }

        public class ApiReply { public ApiChoice[] choices { get; set; } }
        public class ApiChoice { public ApiMessage message { get; set; } }
        public class ApiMessage { public string content { get; set; } }
    }
}

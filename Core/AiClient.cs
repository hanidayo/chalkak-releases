using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Chalkak
{
    /// <summary>사용자가 고를 수 있는 AI 서비스</summary>
    internal class AiProvider
    {
        public string Id, Name, Company, KeyPage, FastModel, BestModel, Note;

        public static readonly AiProvider[] All =
        {
            new AiProvider { Id = "claude", Name = "Claude", Company = "Anthropic", KeyPage = "https://platform.claude.com/settings/keys",
                FastModel = "claude-haiku-5-5", BestModel = "claude-sonnet-5-6", Note = "API는 월 구독과 별개로, 쓴 만큼 요금이 나올 수 있어요." },
            new AiProvider { Id = "openai", Name = "ChatGPT", Company = "OpenAI", KeyPage = "https://platform.openai.com/api-keys",
                FastModel = "gpt-6-luna", BestModel = "gpt-6.2-sol", Note = "API는 월 구독과 별개로, 쓴 만큼 요금이 나올 수 있어요." },
            new AiProvider { Id = "gemini", Name = "Gemini", Company = "Google", KeyPage = "https://aistudio.google.com/apikey",
                FastModel = "gemini-3.5-flash-lite", BestModel = "gemini-3.8-flash", Note = "무료로도 쓸 수 있지만, 무료 사용분은 Google이 서비스 개선에 활용해요. 유료로 바꾸면 쓴 만큼 요금이 나와요." },
        };

        public static AiProvider Get(string id) { return All.FirstOrDefault(p => p.Id == id) ?? All[0]; }
        public static AiProvider Current { get { return Get(AppSettings.Current.AiProvider); } }
        /// <summary>월 구독으로 쓸 수 있는 서비스인지. Claude 는 Anthropic 약관상 배포판에서 구독 연결을 제공할 수 없어 본인 PC 에서만 켠다.</summary>
        public bool PlanAllowed { get { return Id == "openai" || (Id == "claude" && AppSettings.Current.PersonalClaude); } }
        public bool UsePlan
        {
            get
            {
                if (!PlanAllowed) return false;
                string m = AppSettings.Current.AiMode;
                return m == "plan" || (m != "api" && !KeyStore.Has(Id));      // 고른 적이 없으면: 이미 키를 넣어 둔 사람은 그대로 API
            }
        }

        public Task<string> AskAsync(string prompt, byte[] jpeg)
        {
            if (UsePlan) return PlanClient.AskAsync(this, prompt, jpeg);
            string key = KeyStore.Load(Id);
            if (string.IsNullOrEmpty(key)) throw new AiException("API 키가 없어요. 설정 > 연결을 확인해 주세요.");
            return AiClient.AskAsync(this, key, prompt, jpeg);
        }

        public string Model { get { return AppSettings.Current.AiBest ? BestModel : FastModel; } }
    }

    /// <summary>API 키 보관. Windows 계정으로 암호화(DPAPI)해 이 PC 에만 저장하고, 설정 파일이나 로그에는 남기지 않는다.</summary>
    internal static class KeyStore
    {
        static string FileOf(string id) { return Path.Combine(AppSettings.DataDir, "Keys", id + ".bin"); }
        static readonly byte[] Salt = Encoding.UTF8.GetBytes("Chalkak.Keys.v1");

        public static void Save(string id, string key)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FileOf(id)));
            File.WriteAllBytes(FileOf(id), ProtectedData.Protect(Encoding.UTF8.GetBytes(key.Trim()), Salt, DataProtectionScope.CurrentUser));
        }

        public static string Load(string id)
        {
            try { return File.Exists(FileOf(id)) ? Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(FileOf(id)), Salt, DataProtectionScope.CurrentUser)) : null; }
            catch { return null; }
        }

        public static void Delete(string id) { if (File.Exists(FileOf(id))) File.Delete(FileOf(id)); }
        public static bool Has(string id) { return !string.IsNullOrEmpty(Load(id)); }

        /// <summary>화면 표시용: 끝 네 자리만</summary>
        public static string Masked(string id)
        {
            string k = Load(id);
            return string.IsNullOrEmpty(k) ? null : "•••• " + (k.Length >= 12 ? k.Substring(k.Length - 4) : "");
        }
    }

    internal class AiException : Exception { public AiException(string m) : base(m) { } }

    /// <summary>AI 서비스 호출. 한 번 부르면 한 번만 보내고 자동으로 다시 시도하지 않는다.</summary>
    internal static class AiClient
    {
        static HttpClient http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(90) };
#if CHALKAK_TEST
        internal static void UseFake(HttpMessageHandler h) { http = new HttpClient(h); }
#endif

        static HttpRequestMessage Make(HttpMethod method, AiProvider p, string key, string path)
        {
            string host = p.Id == "claude" ? "https://api.anthropic.com/v1/" : p.Id == "openai" ? "https://api.openai.com/v1/" : "https://generativelanguage.googleapis.com/v1beta/";
            var r = new HttpRequestMessage(method, host + path);
            bool ok = true;
            if (p.Id == "claude") { ok = r.Headers.TryAddWithoutValidation("x-api-key", key); r.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01"); }
            else if (p.Id == "openai") ok = r.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key);
            else ok = r.Headers.TryAddWithoutValidation("x-goog-api-key", key);
            if (!ok) throw new AiException("API 키 형식이 올바르지 않아요.");
            return r;
        }

        static async Task<string> Send(HttpRequestMessage req, AiProvider p)
        {
            HttpResponseMessage resp;
            try { resp = await http.SendAsync(req).ConfigureAwait(false); }
            catch (TaskCanceledException) { throw new AiException(p.Name + "의 답이 너무 늦어요. 요금은 나왔을 수 있어요."); }
            catch (HttpRequestException) { throw new AiException(p.Name + "에 연결하지 못했어요. 인터넷 연결을 확인해 주세요."); }
            using (resp)
            {
                string body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                if (resp.IsSuccessStatusCode) return body;
                int c = (int)resp.StatusCode;                           // 서버가 보낸 문장에는 키 일부가 섞일 수 있어 그대로 보여 주지 않는다
                if (c == 401 || c == 403 || (c == 400 && body.Contains("API_KEY_INVALID"))) throw new AiException("API 키가 맞지 않거나 권한이 없어요. 설정 > 연결에서 키를 확인해 주세요.");
                if (c == 402 || (c == 400 && body.Contains("credit balance")) || body.Contains("insufficient_quota")) throw new AiException(p.Company + " 계정의 잔액이 부족해요. 결제 정보를 확인해 주세요.");
                if (c == 404) throw new AiException("이 AI 모델을 쓸 수 없어요. 찰칵을 업데이트하거나 다른 품질을 골라 주세요.");
                if (c == 429) throw new AiException("지금은 사용 한도에 걸렸어요. 잠시 뒤 다시 해 주세요.");
                if (c >= 500) throw new AiException(p.Name + " 서비스가 잠시 불안정해요. 나중에 다시 해 주세요.");
                throw new AiException(p.Name + "가 요청을 받아 주지 않았어요. (오류 " + c + ")");
            }
        }

        /// <summary>키가 맞는지만 확인한다. 그림도 글자도 보내지 않고 요금도 들지 않는 목록 조회를 쓴다.</summary>
        public static Task TestAsync(AiProvider p, string key) { return Send(Make(HttpMethod.Get, p, key, "models"), p); }

        static object[] Parts(object image, object text) { return image == null ? new[] { text } : new[] { image, text }; }

        /// <summary>글과 (있으면) 그림(JPEG)을 보내고 답 글을 받는다.</summary>
        public static async Task<string> AskAsync(AiProvider p, string key, string prompt, byte[] jpeg)
        {
            string b64 = jpeg == null ? null : Convert.ToBase64String(jpeg);
            object body; string path;
            if (p.Id == "claude")
            {
                path = "messages";
                body = new
                {
                    model = p.Model, max_tokens = 16000, output_config = new { effort = "low" },
                    messages = new[] { new { role = "user", content = Parts(
                        b64 == null ? null : new { type = "image", source = new { type = "base64", media_type = "image/jpeg", data = b64 } },
                        new { type = "text", text = prompt }) } }
                };
            }
            else if (p.Id == "openai")
            {
                path = "responses";
                body = new
                {
                    model = p.Model, store = false, reasoning = new { effort = "low" },
                    input = new[] { new { role = "user", content = Parts(
                        b64 == null ? null : new { type = "input_image", image_url = "data:image/jpeg;base64," + b64, detail = "auto" },
                        new { type = "input_text", text = prompt }) } }
                };
            }
            else
            {
                path = "models/" + p.Model + ":generateContent";
                body = new { contents = new[] { new { role = "user", parts = Parts(
                    b64 == null ? null : new { inline_data = new { mime_type = "image/jpeg", data = b64 } }, new { text = prompt }) } } };
            }
            var req = Make(HttpMethod.Post, p, key, path);
            req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
            string json = await Send(req, p).ConfigureAwait(false);
            string text;
            try { text = Extract(p, json); }
            catch (Exception ex) when (!(ex is AiException)) { throw new AiException(p.Name + "의 답을 읽지 못했어요."); }
            if (string.IsNullOrWhiteSpace(text)) throw new AiException(p.Name + "가 빈 답을 보냈어요.");
            return text;
        }

        static string Extract(AiProvider p, string json)
        {
            var sb = new StringBuilder();
            using (var d = JsonDocument.Parse(json))
            {
                var root = d.RootElement;
                JsonElement e;
                if (p.Id == "claude")
                {
                    foreach (var c in root.GetProperty("content").EnumerateArray())
                        if (c.GetProperty("type").GetString() == "text") sb.Append(c.GetProperty("text").GetString());
                }
                else if (p.Id == "openai")
                {
                    foreach (var o in root.GetProperty("output").EnumerateArray())
                        if (o.TryGetProperty("content", out e) && e.ValueKind == JsonValueKind.Array)
                            foreach (var c in e.EnumerateArray())
                                if (c.GetProperty("type").GetString() == "output_text") sb.Append(c.GetProperty("text").GetString());
                }
                else
                {
                    JsonElement cands, content, parts, thought;
                    if (root.TryGetProperty("candidates", out cands) && cands.GetArrayLength() > 0 &&
                        cands[0].TryGetProperty("content", out content) && content.TryGetProperty("parts", out parts))
                        foreach (var x in parts.EnumerateArray())
                            if (x.TryGetProperty("text", out e) && !(x.TryGetProperty("thought", out thought) && thought.ValueKind == JsonValueKind.True)) sb.Append(e.GetString());
                }
            }
            return sb.ToString();
        }

        /// <summary>보낼 그림을 긴 변 2000px 이하 JPEG 로 만든다.</summary>
        public static byte[] ToJpeg(BitmapSource img)
        {
            double k = Math.Min(1.0, 2000.0 / Math.Max(img.PixelWidth, img.PixelHeight));
            BitmapSource s = img;
            if (k < 1) s = new TransformedBitmap(s, new ScaleTransform(k, k));
            s = new FormatConvertedBitmap(s, PixelFormats.Bgr24, null, 0);
            var enc = new JpegBitmapEncoder { QualityLevel = 88 };
            enc.Frames.Add(BitmapFrame.Create(s));
            using (var ms = new MemoryStream()) { enc.Save(ms); return ms.ToArray(); }
        }
    }
}

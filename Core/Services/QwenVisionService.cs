using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace RSImageProcessor.Core.Services
{
    /// <summary>
    /// Qwen视觉API服务 - 完整实现
    /// </summary>
    public class QwenVisionService : IDisposable
    {
        private HttpClient _httpClient;
        private bool _disposed;
        private int _timeout = 180;

        #region 属性

        public string BaseUrl { get; set; } = "http://localhost:8080";

        /// <summary>
        /// API认证Token - 必须与服务器.env的VALID_TOKENS一致
        /// </summary>
        public string Token { get; set; } = "sk-zhouhui1122444";

        public string Model { get; set; } = "qwen3-vl-plus";

        public int Timeout
        {
            get => _timeout;
            set
            {
                if (_timeout != value)
                {
                    _timeout = value;
                    RecreateHttpClient();
                }
            }
        }

        public int MaxRetries { get; set; } = 3;
        public bool EnableThinking { get; set; } = false;
        public int? ThinkingBudget { get; set; } = null;

        #endregion

        #region 构造函数

        public QwenVisionService()
        {
            _httpClient = CreateHttpClient();
        }

        public QwenVisionService(string baseUrl, string token, string model = "qwen3-vl-plus")
        {
            BaseUrl = baseUrl;
            Token = token;
            Model = model;
            _httpClient = CreateHttpClient();
        }

        private HttpClient CreateHttpClient()
        {
            var handler = new HttpClientHandler
            {
                ServerCertificateCustomValidationCallback = (m, c, ch, e) => true
            };
            return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(_timeout) };
        }

        private void RecreateHttpClient()
        {
            var old = _httpClient;
            _httpClient = CreateHttpClient();
            old?.Dispose();
        }

        #endregion

        #region 核心认证方法

        /// <summary>
        /// 添加Bearer Token认证头 - 关键方法
        /// </summary>
        private void AddAuthHeader(HttpRequestMessage request)
        {
            if (string.IsNullOrWhiteSpace(Token))
            {
                Debug.WriteLine("[Auth] 警告: Token为空!");
                throw new UnauthorizedAccessException("认证失败：缺少有效的Token");
            }
            else
            {
                var cleanToken = Token.Trim();
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cleanToken);
                Debug.WriteLine($"[Auth] Bearer {cleanToken.Substring(0, Math.Min(8, cleanToken.Length))}***");
            }
        }

        /// <summary>
        /// 解析HTTP错误响应
        /// </summary>
        private async Task<string> ParseError(HttpResponseMessage resp, CancellationToken ct)
        {
            var code = (int)resp.StatusCode;
            var body = "";
            try { body = await resp.Content.ReadAsStringAsync(ct); } catch { }

            return code switch
            {
                401 => $"认证失败(401): 缺少Authorization头\n详情: {body}",
                403 => $"访问拒绝(403): Token无效\n当前Token: {Token}\n请确保与服务器.env中VALID_TOKENS一致\n详情: {body}",
                404 => $"接口不存在(404)\n详情: {body}",
                500 => $"服务器错误(500)\n详情: {body}",
                _ => $"HTTP {code}: {body}"
            };
        }

        #endregion

        #region 健康检查 (不需要认证)

        public async Task<(bool IsHealthy, string Message)> CheckHealthAsync(CancellationToken ct = default)
        {
            try
            {
                var resp = await _httpClient.GetAsync($"{BaseUrl.TrimEnd('/')}/health", ct);
                var body = await resp.Content.ReadAsStringAsync(ct);
                return resp.IsSuccessStatusCode ? (true, body) : (false, $"HTTP {(int)resp.StatusCode}");
            }
            catch (Exception ex) { return (false, ex.Message); }
        }

        #endregion

        #region 获取模型列表 (不需要认证)

        public async Task<(bool Success, List<ModelInfo>? Models, string Error)> GetModelsAsync(CancellationToken ct = default)
        {
            try
            {
                var resp = await _httpClient.GetAsync($"{BaseUrl.TrimEnd('/')}/v1/models", ct);
                if (resp.IsSuccessStatusCode)
                {
                    var json = await resp.Content.ReadAsStringAsync(ct);
                    var result = JsonSerializer.Deserialize<ModelsResponse>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                    return (true, result?.Data, "");
                }
                return (false, null, $"HTTP {(int)resp.StatusCode}");
            }
            catch (Exception ex) { return (false, null, ex.Message); }
        }

        #endregion

        #region 图像上传并对话 (需要认证)

        /// <summary>
        /// 上传图像并对话 - 非流式
        /// </summary>
        public async Task<(bool Success, string Result)> UploadAndChatAsync(
            string imagePath, string prompt, CancellationToken ct = default)
        {
            var url = $"{BaseUrl.TrimEnd('/')}/v1/image/upload_and_chat";
            Debug.WriteLine($"[API] POST {url}");
            Debug.WriteLine($"[API] Token={Token}, Model={Model}");

            for (int i = 1; i <= MaxRetries; i++)
            {
                try
                {
                    using var form = new MultipartFormDataContent();
                    var bytes = await File.ReadAllBytesAsync(imagePath, ct);
                    var imgContent = new ByteArrayContent(bytes);
                    imgContent.Headers.ContentType = new MediaTypeHeaderValue(GetMime(imagePath));
                    form.Add(imgContent, "image", Path.GetFileName(imagePath));
                    form.Add(new StringContent(prompt), "prompt");
                    form.Add(new StringContent(Model), "model");
                    form.Add(new StringContent("false"), "stream");
                    form.Add(new StringContent(EnableThinking.ToString().ToLower()), "enable_thinking");
                    if (ThinkingBudget.HasValue)
                        form.Add(new StringContent(ThinkingBudget.Value.ToString()), "thinking_budget");

                    using var req = new HttpRequestMessage(HttpMethod.Post, url);
                    AddAuthHeader(req);
                    req.Content = form;

                    var resp = await _httpClient.SendAsync(req, ct);
                    Debug.WriteLine($"[API] Response: {(int)resp.StatusCode}");

                    if (resp.IsSuccessStatusCode)
                    {
                        var json = await resp.Content.ReadAsStringAsync(ct);
                        return (true, ExtractText(json));
                    }
                    var err = await ParseError(resp, ct);
                    if (i == MaxRetries) return (false, err);
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    if (i == MaxRetries) return (false, $"请求异常: {ex.Message}");
                }
                if (i < MaxRetries) await Task.Delay((int)Math.Pow(2, i) * 1000, ct);
            }
            return (false, $"重试{MaxRetries}次后失败");
        }

        /// <summary>
        /// 上传图像并对话 - 流式
        /// </summary>
        public async IAsyncEnumerable<string> UploadAndChatStreamAsync(
            string imagePath, string prompt,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
        {
            var url = $"{BaseUrl.TrimEnd('/')}/v1/image/upload_and_chat";
            Debug.WriteLine($"[Stream] POST {url}, Token={Token}");

            using var form = new MultipartFormDataContent();
            var bytes = await File.ReadAllBytesAsync(imagePath, ct);
            var imgContent = new ByteArrayContent(bytes);
            imgContent.Headers.ContentType = new MediaTypeHeaderValue(GetMime(imagePath));
            form.Add(imgContent, "image", Path.GetFileName(imagePath));
            form.Add(new StringContent(prompt), "prompt");
            form.Add(new StringContent(Model), "model");
            form.Add(new StringContent("true"), "stream");
            form.Add(new StringContent(EnableThinking.ToString().ToLower()), "enable_thinking");
            if (ThinkingBudget.HasValue)
                form.Add(new StringContent(ThinkingBudget.Value.ToString()), "thinking_budget");

            using var req = new HttpRequestMessage(HttpMethod.Post, url);
            AddAuthHeader(req);
            req.Content = form;

            var resp = await _httpClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            Debug.WriteLine($"[Stream] Response: {(int)resp.StatusCode}");

            if (!resp.IsSuccessStatusCode)
            {
                var err = await ParseError(resp, ct);
                throw new HttpRequestException(err);
            }

            using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var reader = new StreamReader(stream);
            while (!reader.EndOfStream)
            {
                var line = await reader.ReadLineAsync();
                if (string.IsNullOrEmpty(line)) continue;
                if (line.StartsWith("data: "))
                {
                    var data = line.Substring(6);
                    if (data == "[DONE]") break;
                    var chunk = ExtractDelta(data);
                    if (!string.IsNullOrEmpty(chunk)) yield return chunk;
                }
            }
        }

        #endregion

        #region Base64图像对话 (需要认证) - 新增方法

        /// <summary>
        /// 使用Base64编码图像进行对话 - 非流式
        /// </summary>
        /// <param name="imageBase64">Base64编码的图像数据（不含前缀）</param>
        /// <param name="prompt">用户提示</param>
        /// <param name="mimeType">图像MIME类型，默认为image/jpeg</param>
        /// <param name="ct">取消令牌</param>
        public async Task<(bool Success, string Result)> ChatWithImageBase64Async(
            string imageBase64, string prompt, string mimeType = "image/jpeg", CancellationToken ct = default)
        {
            var url = $"{BaseUrl.TrimEnd('/')}/v1/chat/completions";
            Debug.WriteLine($"[Base64Chat] POST {url}");
            Debug.WriteLine($"[Base64Chat] Token={Token}, Model={Model}");

            for (int i = 1; i <= MaxRetries; i++)
            {
                try
                {
                    // 构建带图像的消息内容
                    var imageUrl = $"data:{mimeType};base64,{imageBase64}";

                    var messages = new List<object>
                    {
                        new
                        {
                            role = "user",
                            content = new object[]
                            {
                                new { type = "image_url", image_url = new { url = imageUrl } },
                                new { type = "text", text = prompt }
                            }
                        }
                    };

                    var body = new Dictionary<string, object>
                    {
                        ["model"] = Model,
                        ["messages"] = messages,
                        ["stream"] = false,
                        ["enable_thinking"] = EnableThinking
                    };

                    if (ThinkingBudget.HasValue)
                        body["thinking_budget"] = ThinkingBudget.Value;

                    var json = JsonSerializer.Serialize(body);

                    using var req = new HttpRequestMessage(HttpMethod.Post, url);
                    AddAuthHeader(req);
                    req.Content = new StringContent(json, Encoding.UTF8, "application/json");

                    var resp = await _httpClient.SendAsync(req, ct);
                    Debug.WriteLine($"[Base64Chat] Response: {(int)resp.StatusCode}");

                    if (resp.IsSuccessStatusCode)
                    {
                        var responseJson = await resp.Content.ReadAsStringAsync(ct);
                        return (true, ExtractText(responseJson));
                    }
                    var err = await ParseError(resp, ct);
                    if (i == MaxRetries) return (false, err);
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    if (i == MaxRetries) return (false, $"请求异常: {ex.Message}");
                }
                if (i < MaxRetries) await Task.Delay((int)Math.Pow(2, i) * 1000, ct);
            }
            return (false, $"重试{MaxRetries}次后失败");
        }

        /// <summary>
        /// 从文件路径读取并使用Base64对话
        /// </summary>
        public async Task<(bool Success, string Result)> ChatWithImageFileBase64Async(
            string imagePath, string prompt, CancellationToken ct = default)
        {
            var bytes = await File.ReadAllBytesAsync(imagePath, ct);
            var base64 = Convert.ToBase64String(bytes);
            var mimeType = GetMime(imagePath);
            return await ChatWithImageBase64Async(base64, prompt, mimeType, ct);
        }

        #endregion

        #region 纯文本对话 (需要认证)

        public async Task<(bool Success, string Result)> ChatAsync(
            string prompt, List<ChatMessage>? history = null, CancellationToken ct = default)
        {
            var url = $"{BaseUrl.TrimEnd('/')}/v1/chat/completions";
            var msgs = new List<object>();
            if (history != null)
            {
                foreach (var m in history)
                {
                    msgs.Add(new { role = m.Role, content = m.Content });
                }
            }
            msgs.Add(new { role = "user", content = prompt });

            var body = new Dictionary<string, object>
            {
                ["model"] = Model,
                ["messages"] = msgs,
                ["stream"] = false,
                ["enable_thinking"] = EnableThinking
            };
            if (ThinkingBudget.HasValue) body["thinking_budget"] = ThinkingBudget.Value;

            using var req = new HttpRequestMessage(HttpMethod.Post, url);
            AddAuthHeader(req);
            req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

            try
            {
                var resp = await _httpClient.SendAsync(req, ct);
                Debug.WriteLine($"[Chat] Response: {(int)resp.StatusCode}");
                if (resp.IsSuccessStatusCode)
                {
                    var json = await resp.Content.ReadAsStringAsync(ct);
                    return (true, ExtractText(json));
                }
                return (false, await ParseError(resp, ct));
            }
            catch (Exception ex) { return (false, ex.Message); }
        }

        #endregion

        #region 多模态对话 (需要认证)

        public async Task<(bool Success, string Result)> MultimodalChatAsync(
            List<MultimodalMessage> messages, CancellationToken ct = default)
        {
            var url = $"{BaseUrl.TrimEnd('/')}/v1/chat/multimodal";

            var body = new Dictionary<string, object>
            {
                ["model"] = Model,
                ["messages"] = messages.ConvertAll(m => m.ToDictionary()),
                ["stream"] = false,
                ["enable_thinking"] = EnableThinking
            };

            if (ThinkingBudget.HasValue)
                body["thinking_budget"] = ThinkingBudget.Value;

            var json = JsonSerializer.Serialize(body);

            using var request = new HttpRequestMessage(HttpMethod.Post, url);
            AddAuthHeader(request);
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");

            try
            {
                var response = await _httpClient.SendAsync(request, ct);

                if (response.IsSuccessStatusCode)
                {
                    var responseJson = await response.Content.ReadAsStringAsync(ct);
                    return (true, ExtractText(responseJson));
                }
                else
                {
                    var error = await ParseError(response, ct);
                    return (false, error);
                }
            }
            catch (Exception ex)
            {
                return (false, $"请求失败: {ex.Message}");
            }
        }

        #endregion

        #region 辅助方法

        private string GetMime(string path)
        {
            var ext = Path.GetExtension(path).ToLower();
            return ext switch
            {
                ".png" => "image/png",
                ".gif" => "image/gif",
                ".webp" => "image/webp",
                ".bmp" => "image/bmp",
                _ => "image/jpeg"
            };
        }

        private string ExtractText(string json)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("choices", out var ch) && ch.GetArrayLength() > 0)
                    if (ch[0].TryGetProperty("message", out var m) && m.TryGetProperty("content", out var c))
                        return c.GetString() ?? "";
                if (doc.RootElement.TryGetProperty("content", out var ct)) return ct.GetString() ?? "";
                if (doc.RootElement.TryGetProperty("response", out var r)) return r.GetString() ?? "";
                if (doc.RootElement.TryGetProperty("text", out var t)) return t.GetString() ?? "";
                return json;
            }
            catch { return json; }
        }

        private string ExtractDelta(string data)
        {
            try
            {
                using var doc = JsonDocument.Parse(data);
                if (doc.RootElement.TryGetProperty("choices", out var ch) && ch.GetArrayLength() > 0)
                    if (ch[0].TryGetProperty("delta", out var d) && d.TryGetProperty("content", out var c))
                        return c.GetString() ?? "";
                return "";
            }
            catch { return ""; }
        }

        #endregion

        #region IDisposable

        public void Dispose()
        {
            if (!_disposed)
            {
                _httpClient?.Dispose();
                _disposed = true;
            }
        }

        #endregion
    }

    #region 数据模型

    /// <summary>
    /// 聊天消息 - 包含完整属性
    /// </summary>
    public class ChatMessage
    {
        /// <summary>
        /// 消息角色: user, assistant, system
        /// </summary>
        public string Role { get; set; } = "user";

        /// <summary>
        /// 消息内容
        /// </summary>
        public string Content { get; set; } = "";

        /// <summary>
        /// 关联的图像路径（可选）
        /// </summary>
        public string? ImagePath { get; set; }

        /// <summary>
        /// 消息时间戳
        /// </summary>
        public DateTime Timestamp { get; set; } = DateTime.Now;
    }

    /// <summary>
    /// 多模态消息
    /// </summary>
    public class MultimodalMessage
    {
        public string Role { get; set; } = "user";
        public List<MultimodalContent> Content { get; set; } = new();

        public Dictionary<string, object> ToDictionary()
        {
            return new Dictionary<string, object>
            {
                ["role"] = Role,
                ["content"] = Content.ConvertAll(c => c.ToDictionary())
            };
        }
    }

    /// <summary>
    /// 多模态内容
    /// </summary>
    public class MultimodalContent
    {
        public string Type { get; set; } = "text";
        public string? Text { get; set; }
        public string? ImageUrl { get; set; }

        public Dictionary<string, object> ToDictionary()
        {
            var dict = new Dictionary<string, object> { ["type"] = Type };
            if (Type == "text" && Text != null)
                dict["text"] = Text;
            else if (Type == "image_url" && ImageUrl != null)
                dict["image_url"] = new { url = ImageUrl };
            return dict;
        }
    }

    /// <summary>
    /// 模型信息
    /// </summary>
    public class ModelInfo
    {
        [JsonPropertyName("id")]
        public string Id { get; set; } = "";

        [JsonPropertyName("object")]
        public string Object { get; set; } = "model";

        [JsonPropertyName("owned_by")]
        public string OwnedBy { get; set; } = "";
    }

    /// <summary>
    /// 模型列表响应
    /// </summary>
    public class ModelsResponse
    {
        [JsonPropertyName("data")]
        public List<ModelInfo> Data { get; set; } = new();
    }

    #endregion
}
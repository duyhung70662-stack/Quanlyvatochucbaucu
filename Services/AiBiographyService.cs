using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Quanlyvatochucbaucu.Models;
using UglyToad.PdfPig;

namespace Quanlyvatochucbaucu.Services
{
    public interface IAiBiographyService
    {
        (string? ExtractedText, string? Error) ExtractTextFromPdf(Stream pdfStream);
        Task<(string? Summary, string? Error)> SummarizeBiographyAsync(
            string fullName,
            string? organization,
            string rawBiography,
            string? campaignMessage = null,
            CancellationToken ct = default);
        Task<(string? HtmlTable, string? Error)> CompareCandidatesAsync(
            Candidate first,
            Candidate second,
            CancellationToken ct = default);
        Task<(string? Reply, string? Error)> ChatAsync(
            string userMessage,
            IReadOnlyList<(string Role, string Text)>? history,
            string systemContext,
            CancellationToken ct = default);
    }

    // Dịch vụ tích hợp Gemini AI: đọc PDF hồ sơ, tóm tắt tiểu sử trung lập, so sánh 2 ứng viên và chatbot hỗ trợ
    public class AiBiographyService : IAiBiographyService
    {
        private readonly HttpClient _httpClient;
        private readonly IConfiguration _configuration;
        private readonly IMemoryCache _cache;
        private readonly ILogger<AiBiographyService> _logger;

        private const string DefaultModel = "gemini-3.5-flash-lite";

        public AiBiographyService(
            HttpClient httpClient,
            IConfiguration configuration,
            IMemoryCache cache,
            ILogger<AiBiographyService> logger)
        {
            _httpClient = httpClient;
            _configuration = configuration;
            _cache = cache;
            _logger = logger;
        }

        // Bước 1: Dùng thư viện PdfPig đọc lần lượt từng trang file PDF hồ sơ ứng viên để rút trích văn bản
        public (string? ExtractedText, string? Error) ExtractTextFromPdf(Stream pdfStream)
        {
            try
            {
                using var document = PdfDocument.Open(pdfStream);
                var sb = new StringBuilder();
                foreach (var page in document.GetPages())
                {
                    if (!string.IsNullOrWhiteSpace(page.Text))
                    {
                        sb.AppendLine(page.Text.Trim());
                        sb.AppendLine();
                    }
                }

                // Nếu file là ảnh scan hoặc rỗng -> không lấy được chữ
                var extracted = sb.ToString().Trim();
                if (string.IsNullOrWhiteSpace(extracted))
                {
                    return (null, "Không trích xuất được văn bản từ file PDF (file có thể là ảnh scan hoặc rỗng).");
                }

                // Giới hạn tối đa 15.000 ký tự để tránh quá tải token khi gửi sang AI
                if (extracted.Length > 15000)
                {
                    extracted = extracted[..15000];
                }

                return (extracted, null);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Lỗi đọc file PDF hồ sơ ứng viên.");
                return (null, "File PDF không hợp lệ hoặc không thể đọc được nội dung.");
            }
        }

        // Gửi hồ sơ gốc sang Gemini kèm System Prompt bắt buộc trung lập để nhận 3 gạch đầu dòng tóm tắt lưu vào DB
        public async Task<(string? Summary, string? Error)> SummarizeBiographyAsync(
            string fullName,
            string? organization,
            string rawBiography,
            string? campaignMessage = null,
            CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(rawBiography) && string.IsNullOrWhiteSpace(campaignMessage))
            {
                return (null, "Vui lòng nhập Tiểu sử & Quá trình công tác (hoặc tải file PDF hồ sơ) trước khi tạo tóm tắt AI.");
            }

            var systemPrompt =
                "Bạn là trợ lý tổng hợp thông tin bầu cử hoạt động với nguyên tắc TRUNG LẬP TUYỆT ĐỐI.\n" +
                "Nhiệm vụ: Tóm tắt hồ sơ ứng cử viên từ dữ liệu gốc được cung cấp.\n" +
                "Quy tắc bắt buộc:\n" +
                "1. Chỉ sử dụng thông tin có thật trong văn bản đầu vào, tuyệt đối không bịa đặt hay suy diễn.\n" +
                "2. Không dùng từ ngữ khen ngợi, cổ vũ, đánh giá chủ quan hoặc thiên vị (tránh các từ như 'xuất sắc nhất', 'xứng đáng nhất', 'tài ba').\n" +
                "3. Trả về đúng 3 gạch đầu dòng ngắn gọn bằng tiếng Việt (mỗi dòng bắt đầu bằng '- '), tập trung theo thứ tự:\n" +
                "   - Học vấn & chuyên môn:\n" +
                "   - Kinh nghiệm & thành tích:\n" +
                "   - Định hướng hành động:\n" +
                "4. Mỗi gạch đầu dòng ngắn gọn, súc tích (khoảng 20-35 từ), không thêm lời mở đầu hay kết luận ngoài 3 dòng đó.";

            var userPrompt = new StringBuilder();
            userPrompt.AppendLine($"Ứng cử viên: {(string.IsNullOrWhiteSpace(fullName) ? "Chưa rõ" : fullName)}");
            if (!string.IsNullOrWhiteSpace(organization))
                userPrompt.AppendLine($"Đơn vị công tác: {organization}");
            if (!string.IsNullOrWhiteSpace(rawBiography))
                userPrompt.AppendLine($"Tiểu sử & Quá trình công tác:\n{rawBiography}");
            if (!string.IsNullOrWhiteSpace(campaignMessage))
                userPrompt.AppendLine($"Chương trình hành động:\n{campaignMessage}");

            var (text, error) = await CallGeminiAsync(systemPrompt, userPrompt.ToString(), expectJson: false, ct);
            if (!string.IsNullOrEmpty(error) || string.IsNullOrWhiteSpace(text))
            {
                return (null, error ?? "AI không trả về nội dung tóm tắt.");
            }

            // Chuẩn hóa ký tự đầu dòng (*, • -> -) và giữ tối đa 3 gạch đầu dòng súc tích
            var cleanedLines = text
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(l => l.StartsWith("* ") ? "- " + l[2..] : (l.StartsWith("• ") ? "- " + l[2..] : l))
                .Where(l => !string.IsNullOrWhiteSpace(l))
                .Take(3)
                .ToList();

            var finalSummary = cleanedLines.Count > 0 ? string.Join("\n", cleanedLines) : text.Trim();
            return (finalSummary, null);
        }

        // So sánh khách quan 2 ứng cử viên và trả về bảng HTML 2 cột (có lưu cache 30 phút để tiết kiệm quota AI)
        public async Task<(string? HtmlTable, string? Error)> CompareCandidatesAsync(
            Candidate first,
            Candidate second,
            CancellationToken ct = default)
        {
            // Sắp xếp cố định theo thứ tự tranh cử để khóa cache không bị lặp khi chọn ngược (A,B vs B,A)
            var (c1, c2) = first.DisplayOrder <= second.DisplayOrder ? (first, second) : (second, first);

            // Kiểm tra MemoryCache trước: nếu đã so sánh cặp ứng viên này với cùng nội dung hồ sơ thì trả về ngay
            string cacheKey = $"ai_compare_{c1.Id}_{c2.Id}_{(c1.AiSummary ?? c1.Biography)?.GetHashCode()}_{(c2.AiSummary ?? c2.Biography)?.GetHashCode()}";
            if (_cache.TryGetValue(cacheKey, out string? cachedHtml) && !string.IsNullOrEmpty(cachedHtml))
            {
                return (cachedHtml, null);
            }

            var systemPrompt =
                "Bạn là trợ lý phân tích dữ liệu bầu cử công bằng, trung lập tuyệt đối.\n" +
                "Hãy đối chiếu khách quan thông tin của 2 ứng cử viên dựa đúng trên hồ sơ được cung cấp, KHÔNG đánh giá ai hơn ai, KHÔNG khuyên cử tri chọn ai.\n" +
                "Trả về JSON hợp lệ theo đúng cấu trúc:\n" +
                "{\n" +
                "  \"rows\": [\n" +
                "    { \"criteria\": \"Học vấn & Chuyên môn\", \"candidateA\": \"...\", \"candidateB\": \"...\" },\n" +
                "    { \"criteria\": \"Kinh nghiệm & Thành tích\", \"candidateA\": \"...\", \"candidateB\": \"...\" },\n" +
                "    { \"criteria\": \"Định hướng & Cam kết\", \"candidateA\": \"...\", \"candidateB\": \"...\" }\n" +
                "  ],\n" +
                "  \"neutralNote\": \"Ghi chú ngắn gọn nhắc nhở tính đối chiếu khách quan dựa trên hồ sơ công bố.\"\n" +
                "}";

            static string BuildProfileText(Candidate c, string label)
            {
                var summary = !string.IsNullOrWhiteSpace(c.AiSummary)
                    ? c.AiSummary
                    : (!string.IsNullOrWhiteSpace(c.Biography) ? c.Biography : "Chưa cung cấp thông tin chi tiết.");
                return $"{label}: #{c.DisplayOrder} {c.FullName} (Đơn vị: {c.Organization ?? "Độc lập"})\nTóm tắt/Hồ sơ:\n{summary}\nThông điệp hành động: {c.CampaignMessage ?? "Không có"}";
            }

            var userPrompt = $"{BuildProfileText(c1, "Ứng viên A")}\n\n---\n\n{BuildProfileText(c2, "Ứng viên B")}";
            var (jsonText, error) = await CallGeminiAsync(systemPrompt, userPrompt, expectJson: true, ct);
            if (!string.IsNullOrEmpty(error) || string.IsNullOrWhiteSpace(jsonText))
            {
                return (null, error ?? "Không thể tạo bảng so sánh vào lúc này.");
            }

            try
            {
                // Xóa khung markdown ```json nếu AI trả về kèm fence rồi phân tích JSON thành bảng HTML (mã hóa HtmlEncode chống XSS)
                var cleanedJson = StripMarkdownCodeFence(jsonText);
                using var doc = JsonDocument.Parse(cleanedJson);
                if (!doc.RootElement.TryGetProperty("rows", out var rowsElem) || rowsElem.ValueKind != JsonValueKind.Array)
                {
                    return (null, "Dữ liệu so sánh từ AI không đúng định dạng.");
                }

                var html = new StringBuilder();
                html.AppendLine("<div class=\"table-responsive\">");
                html.AppendLine("<table class=\"table table-bordered table-hover align-middle mb-0\">");
                html.AppendLine("<thead class=\"table-light\">");
                html.AppendLine("<tr>");
                html.AppendLine("<th style=\"width: 22%;\" class=\"text-secondary small text-uppercase\">Tiêu chí</th>");
                html.AppendLine($"<th style=\"width: 39%;\" class=\"text-primary\"><span class=\"badge bg-primary me-1\">#{c1.DisplayOrder}</span> {WebUtility.HtmlEncode(c1.FullName)}</th>");
                html.AppendLine($"<th style=\"width: 39%;\" class=\"text-success\"><span class=\"badge bg-success me-1\">#{c2.DisplayOrder}</span> {WebUtility.HtmlEncode(c2.FullName)}</th>");
                html.AppendLine("</tr>");
                html.AppendLine("</thead>");
                html.AppendLine("<tbody>");

                foreach (var row in rowsElem.EnumerateArray())
                {
                    var criteria = row.TryGetProperty("criteria", out var cr) ? cr.GetString() ?? "" : "";
                    var valA = row.TryGetProperty("candidateA", out var a) ? a.GetString() ?? "" : "";
                    var valB = row.TryGetProperty("candidateB", out var b) ? b.GetString() ?? "" : "";

                    html.AppendLine("<tr>");
                    html.AppendLine($"<td class=\"fw-semibold bg-light small text-dark\">{WebUtility.HtmlEncode(criteria)}</td>");
                    html.AppendLine($"<td class=\"small\">{WebUtility.HtmlEncode(valA)}</td>");
                    html.AppendLine($"<td class=\"small\">{WebUtility.HtmlEncode(valB)}</td>");
                    html.AppendLine("</tr>");
                }

                html.AppendLine("</tbody>");
                html.AppendLine("</table>");
                html.AppendLine("</div>");

                if (doc.RootElement.TryGetProperty("neutralNote", out var noteElem) && !string.IsNullOrWhiteSpace(noteElem.GetString()))
                {
                    html.AppendLine($"<div class=\"alert alert-light border mt-3 mb-0 small text-muted\"><i class=\"bi bi-info-circle me-1\"></i>{WebUtility.HtmlEncode(noteElem.GetString())}</div>");
                }

                // Lưu bảng HTML đã tạo vào cache trong 30 phút
                var finalHtml = html.ToString();
                _cache.Set(cacheKey, finalHtml, TimeSpan.FromMinutes(30));
                return (finalHtml, null);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Lỗi phân tích JSON so sánh từ Gemini: {Raw}", jsonText);
                return (null, "Lỗi xử lý kết quả so sánh từ AI.");
            }
        }

        // Xử lý hội thoại với Chatbot trợ lý nổi: kèm ngữ cảnh hệ thống và giữ tối đa 8 lượt chat gần nhất
        public async Task<(string? Reply, string? Error)> ChatAsync(
            string userMessage,
            IReadOnlyList<(string Role, string Text)>? history,
            string systemContext,
            CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(userMessage))
            {
                return (null, "Vui lòng nhập câu hỏi của bạn.");
            }

            var systemPrompt =
                "Bạn là Trợ lý AI chính thức của hệ thống Vote Portal (Quản lý & Tổ chức Bầu cử Điện tử).\n" +
                "Nguyên tắc bắt buộc:\n" +
                "1. TRUNG LẬP TUYỆT ĐỐI: Không bao giờ khuyên, định hướng hay đánh giá cử tri nên bầu cho ứng cử viên nào.\n" +
                "2. BẢO MẬT & CHÍNH XÁC: Chỉ trả lời dựa trên ngữ cảnh được phép bên dưới và kiến thức về quy trình hệ thống Vote Portal " +
                "(bỏ phiếu kín Secret Ballot tách rời lượt bầu và lá phiếu ẩn danh, mã biên nhận QR, xác minh CCCD bởi Admin, phòng phiếu Private + Room Passcode, so sánh 2 ứng viên). Nếu được hỏi về phòng phiếu Private bị khóa hoặc dữ liệu không có trong ngữ cảnh, hãy từ chối khéo và hướng dẫn người dùng đăng nhập/nhập Passcode.\n" +
                "3. PHONG CÁCH: Trả lời ngắn gọn, súc tích, thân thiện bằng tiếng Việt (ưu tiên gạch đầu dòng rõ ràng, tối đa ~180 từ).\n\n" +
                "--- NGỮ CẢNH HỆ THỐNG HIỆN TẠI ---\n" +
                systemContext;

            var contents = new List<object>();
            if (history != null && history.Count > 0)
            {
                foreach (var (role, text) in history.TakeLast(8))
                {
                    if (string.IsNullOrWhiteSpace(text)) continue;
                    var normalizedRole = string.Equals(role, "model", StringComparison.OrdinalIgnoreCase) ? "model" : "user";
                    contents.Add(new
                    {
                        role = normalizedRole,
                        parts = new[] { new { text = text.Trim() } }
                    });
                }
            }

            contents.Add(new
            {
                role = "user",
                parts = new[] { new { text = userMessage.Trim() } }
            });

            return await SendGeminiAsync(systemPrompt, contents, expectJson: false, temperature: 0.3, ct);
        }

        private Task<(string? Text, string? Error)> CallGeminiAsync(
            string systemPrompt,
            string userPrompt,
            bool expectJson,
            CancellationToken ct)
        {
            var contents = new[]
            {
                new
                {
                    role = "user",
                    parts = new[] { new { text = userPrompt } }
                }
            };
            return SendGeminiAsync(systemPrompt, contents, expectJson, temperature: 0.2, ct);
        }

        // Đọc API Key (từ appsettings/User Secrets hoặc biến môi trường) và gửi HTTP POST tới Gemini API
        private async Task<(string? Text, string? Error)> SendGeminiAsync(
            string systemPrompt,
            object contents,
            bool expectJson,
            double temperature,
            CancellationToken ct)
        {
            var apiKey = _configuration["GeminiAi:ApiKey"] ?? Environment.GetEnvironmentVariable("GEMINI_API_KEY");
            var model = _configuration["GeminiAi:Model"];
            if (string.IsNullOrWhiteSpace(model))
            {
                model = DefaultModel;
            }

            if (string.IsNullOrWhiteSpace(apiKey))
            {
                return (null, "Chưa cấu hình khóa GeminiAi:ApiKey trong appsettings.json hoặc biến môi trường.");
            }

            var endpoint = $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(model)}:generateContent";

            var generationConfig = new Dictionary<string, object>
            {
                ["temperature"] = temperature
            };
            if (expectJson)
            {
                generationConfig["responseMimeType"] = "application/json";
            }

            var payload = new
            {
                systemInstruction = new
                {
                    parts = new[] { new { text = systemPrompt } }
                },
                contents,
                generationConfig
            };

            using var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
            };
            req.Headers.TryAddWithoutValidation("x-goog-api-key", apiKey);

            try
            {
                using var resp = await _httpClient.SendAsync(req, ct);
                var raw = await resp.Content.ReadAsStringAsync(ct);

                if (!resp.IsSuccessStatusCode)
                {
                    _logger.LogWarning("Gemini API trả về lỗi {StatusCode}: {Body}", (int)resp.StatusCode, raw);
                    return (null, $"Dịch vụ AI tạm thời không phản hồi (mã {(int)resp.StatusCode}). Vui lòng thử lại sau.");
                }

                // Bỏ qua các phần suy luận nội bộ (thought=true) và chỉ ghép văn bản trả lời cuối cùng
                using var doc = JsonDocument.Parse(raw);
                if (doc.RootElement.TryGetProperty("candidates", out var candidates) && candidates.GetArrayLength() > 0)
                {
                    var parts = candidates[0].GetProperty("content").GetProperty("parts");
                    var textBuilder = new StringBuilder();
                    foreach (var part in parts.EnumerateArray())
                    {
                        if (part.TryGetProperty("thought", out var isThought) && isThought.ValueKind == JsonValueKind.True)
                        {
                            continue;
                        }
                        if (part.TryGetProperty("text", out var txt))
                        {
                            textBuilder.Append(txt.GetString());
                        }
                    }

                    var output = textBuilder.ToString().Trim();
                    return string.IsNullOrWhiteSpace(output)
                        ? (null, "AI không tạo được nội dung phản hồi.")
                        : (output, null);
                }

                return (null, "Không tìm thấy kết quả trong phản hồi của AI.");
            }
            catch (TaskCanceledException)
            {
                return (null, "Yêu cầu tới Gemini AI quá thời gian chờ.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Lỗi kết nối tới Gemini API.");
                return (null, "Không thể kết nối tới dịch vụ AI.");
            }
        }

        // Loại bỏ dấu ``` ở đầu và cuối chuỗi JSON/văn bản do AI bọc markdown
        private static string StripMarkdownCodeFence(string input)
        {
            var s = input.Trim();
            if (s.StartsWith("```"))
            {
                var firstNewLine = s.IndexOf('\n');
                if (firstNewLine >= 0)
                {
                    s = s[(firstNewLine + 1)..];
                }
                if (s.EndsWith("```"))
                {
                    s = s[..^3];
                }
            }
            return s.Trim();
        }
    }
}

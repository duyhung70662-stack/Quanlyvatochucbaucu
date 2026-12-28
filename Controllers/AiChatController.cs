using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Quanlyvatochucbaucu.Data;
using Quanlyvatochucbaucu.Models;
using Quanlyvatochucbaucu.Services;

namespace Quanlyvatochucbaucu.Controllers
{
    [Route("api/ai")]
    public class AiChatController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly IElectionLifecycleService _lifecycleService;
        private readonly IAiBiographyService _aiService;

        public AiChatController(
            ApplicationDbContext context,
            UserManager<ApplicationUser> userManager,
            IElectionLifecycleService lifecycleService,
            IAiBiographyService aiService)
        {
            _context = context;
            _userManager = userManager;
            _lifecycleService = lifecycleService;
            _aiService = aiService;
        }

        // API POST /api/ai/chat: tiếp nhận câu hỏi từ nút chat AI nổi (có chống CSRF và giới hạn 20 lượt/phút/IP)
        [HttpPost("chat")]
        [AllowAnonymous]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("StrictEndpointPolicy")]
        public async Task<IActionResult> Chat([FromBody] AiChatRequest? request, CancellationToken ct)
        {
            // Kiểm tra nội dung câu hỏi và cắt ngắn nếu vượt quá 1.000 ký tự
            if (request == null || string.IsNullOrWhiteSpace(request.Message))
            {
                return BadRequest(new { success = false, message = "Vui lòng nhập nội dung câu hỏi." });
            }

            var message = request.Message.Trim();
            if (message.Length > 1000)
            {
                message = message[..1000];
            }

            // Đồng bộ trạng thái bầu cử và xác định vai trò người hỏi để chỉ cung cấp ngữ cảnh được phép xem
            await _lifecycleService.SyncStatusesAsync();

            ApplicationUser? currentUser = null;
            bool isAdmin = User.IsInRole("Admin");
            if (User.Identity != null && User.Identity.IsAuthenticated)
            {
                currentUser = await _userManager.GetUserAsync(User);
            }

            string roleLabel = isAdmin ? "Quản trị viên (Admin)"
                : User.IsInRole("Organizer") ? "Người tổ chức (Organizer)"
                : User.IsInRole("Voter") ? "Cử tri (Voter)"
                : "Khách (Chưa đăng nhập)";

            var elections = await _context.Elections
                .AsNoTracking()
                .Include(e => e.AllowedVoters)
                .Include(e => e.Candidates)
                .OrderByDescending(e => e.StartDate)
                .ToListAsync(ct);

            var ctxBuilder = new StringBuilder();
            ctxBuilder.AppendLine($"Người dùng hiện tại: {(currentUser?.FullName ?? "Khách")} | Vai trò: {roleLabel}");
            if (currentUser != null)
            {
                ctxBuilder.AppendLine($"Trạng thái tài khoản: {(currentUser.IsVerified ? "Đã xác minh CCCD" : "Đang chờ Admin xác minh CCCD")}");
            }
            ctxBuilder.AppendLine("Danh sách kỳ bầu cử người dùng này được phép xem:");

            // Lọc từng kỳ bầu cử: tuyệt đối không đưa thông tin kỳ Private chưa được phép/chưa mở khóa Passcode cho AI
            int accessibleCount = 0;
            foreach (var e in elections)
            {
                if (!await _lifecycleService.CanUserAccessElectionAsync(e, currentUser, isAdmin))
                {
                    continue;
                }

                bool isUnlocked = _lifecycleService.IsPrivateRoomUnlocked(e, currentUser, isAdmin);
                accessibleCount++;

                string statusVn = e.EffectiveStatus switch
                {
                    ElectionStatus.Active => "Đang diễn ra",
                    ElectionStatus.Draft => "Chưa bắt đầu",
                    ElectionStatus.Paused => "Tạm dừng",
                    ElectionStatus.Closed => "Đã kết thúc",
                    _ => e.EffectiveStatus.ToString()
                };

                ctxBuilder.AppendLine($"- Kỳ #{e.Id}: \"{e.Title}\" | Trạng thái: {statusVn} | Phạm vi: {(e.IsPrivate ? "Private" : "Công khai")} | Thời gian: {e.StartDate:dd/MM/yyyy HH:mm} -> {e.EndDate:dd/MM/yyyy HH:mm}");

                if (e.IsPrivate && !isUnlocked)
                {
                    ctxBuilder.AppendLine("  (Phòng phiếu Private này đang khóa Passcode — không hiển thị ứng cử viên cho tới khi người dùng nhập đúng Passcode.)");
                    continue;
                }

                if (e.Candidates.Any())
                {
                    foreach (var c in e.Candidates.OrderBy(x => x.DisplayOrder))
                    {
                        var shortInfo = !string.IsNullOrWhiteSpace(c.AiSummary)
                            ? c.AiSummary.Replace('\n', ' ')
                            : (c.CampaignMessage ?? "");
                        if (shortInfo.Length > 260) shortInfo = shortInfo[..260] + "...";
                        ctxBuilder.AppendLine($"  * Ứng viên #{c.DisplayOrder}: {c.FullName} ({c.Organization ?? "Độc lập"}) — {shortInfo}");
                    }
                }
            }

            if (accessibleCount == 0)
            {
                ctxBuilder.AppendLine("- Hiện không có kỳ bầu cử nào khả dụng cho tài khoản này.");
            }

            // Chuẩn hóa lịch sử hội thoại (mỗi tin tối đa 600 ký tự) rồi gửi sang dịch vụ Gemini AI
            var historyPairs = request.History?
                .Select(h =>
                {
                    var txt = (h.Text ?? string.Empty).Trim();
                    if (txt.Length > 600) txt = txt[..600];
                    return (h.Role ?? "user", txt);
                })
                .ToList();

            var (reply, error) = await _aiService.ChatAsync(message, historyPairs, ctxBuilder.ToString(), ct);
            if (!string.IsNullOrEmpty(error) || string.IsNullOrWhiteSpace(reply))
            {
                return StatusCode(500, new { success = false, message = error ?? "Trợ lý AI tạm thời bận, vui lòng thử lại sau." });
            }

            return Json(new { success = true, reply });
        }

        public class AiChatRequest
        {
            public string Message { get; set; } = string.Empty;
            public List<AiChatHistoryItem>? History { get; set; }
        }

        public class AiChatHistoryItem
        {
            public string? Role { get; set; }
            public string? Text { get; set; }
        }
    }
}

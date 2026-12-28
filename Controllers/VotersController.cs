using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Quanlyvatochucbaucu.Data;
using Quanlyvatochucbaucu.Models;
using Quanlyvatochucbaucu.Models.ViewModels;
using Quanlyvatochucbaucu.Services;

namespace Quanlyvatochucbaucu.Controllers
{
    // Chỉ Quản trị viên (Admin) mới được phép truy cập các chức năng quản lý tài khoản cử tri & nhật ký kiểm toán
    [Authorize(Roles = "Admin")]
    public class VotersController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly IAuditLogService _auditLog;
        private readonly IMemoryCache _cache;

        public VotersController(
            ApplicationDbContext context,
            UserManager<ApplicationUser> userManager,
            IAuditLogService auditLog,
            IMemoryCache cache)
        {
            _context = context;
            _userManager = userManager;
            _auditLog = auditLog;
            _cache = cache;
        }

        // GET: Voters
        // Hiển thị danh sách cử tri (không gồm Admin), có tìm kiếm, lọc theo trạng thái và phân trang
        public async Task<IActionResult> Index(string? searchString, string? filterStatus, int page = 1)
        {
            var allUsers = await _context.Users
                .Include(u => u.VoterTurnouts)
                .OrderBy(u => u.IsVerified)
                .ThenByDescending(u => u.CreatedAt)
                .ToListAsync();

            var adminUsers = await _userManager.GetUsersInRoleAsync("Admin");
            var adminIds = adminUsers.Select(a => a.Id).ToHashSet();

            var organizerUsers = await _userManager.GetUsersInRoleAsync("Organizer");
            var organizerIds = organizerUsers.Select(o => o.Id).ToHashSet();

            // Chỉ thống kê trên danh sách người dùng không phải Admin
            var votersOnly = allUsers.Where(u => !adminIds.Contains(u.Id)).ToList();

            ViewBag.TotalVoters = votersOnly.Count;
            ViewBag.PendingCount = votersOnly.Count(u => !u.IsVerified && u.IsActive);
            ViewBag.VerifiedCount = votersOnly.Count(u => u.IsVerified && u.IsActive);
            ViewBag.OrganizerCount = votersOnly.Count(u => organizerIds.Contains(u.Id));
            ViewBag.LockedCount = votersOnly.Count(u => !u.IsActive);
            ViewBag.AdminIds = adminIds;
            ViewBag.OrganizerIds = organizerIds;

            IEnumerable<ApplicationUser> filtered = votersOnly;

            // Lọc danh sách theo từ khóa (họ tên, email, CCCD, địa chỉ) và tab trạng thái
            if (!string.IsNullOrWhiteSpace(searchString))
            {
                var keyword = searchString.Trim();
                filtered = filtered.Where(u =>
                    u.FullName.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                    (u.Email != null && u.Email.Contains(keyword, StringComparison.OrdinalIgnoreCase)) ||
                    u.CitizenId.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                    (u.Address != null && u.Address.Contains(keyword, StringComparison.OrdinalIgnoreCase)));
            }

            filtered = filterStatus switch
            {
                "Pending" => filtered.Where(u => !u.IsVerified && u.IsActive),
                "Verified" => filtered.Where(u => u.IsVerified && u.IsActive),
                "Organizer" => filtered.Where(u => organizerIds.Contains(u.Id)),
                "Locked" => filtered.Where(u => !u.IsActive),
                _ => filtered
            };

            ViewData["CurrentFilter"] = searchString;
            ViewData["CurrentStatus"] = filterStatus;

            var paged = PaginatedList<ApplicationUser>.CreateFromList(filtered.ToList(), page, pageSize: 10);
            return View(paged);
        }

        // GET: Voters/AuditLogs
        // Hiển thị trang Nhật ký kiểm toán (Audit Logs) của toàn hệ thống, hỗ trợ tìm kiếm và phân trang
        public async Task<IActionResult> AuditLogs(string? searchString, int page = 1)
        {
            var query = _context.AuditLogs.AsNoTracking().AsQueryable();
            // Lọc nhật ký kiểm toán theo từ khóa (hành động, email người thực hiện, loại đối tượng hoặc chi tiết)
            if (!string.IsNullOrWhiteSpace(searchString))
            {
                var kw = searchString.Trim();
                query = query.Where(a =>
                    a.Action.Contains(kw) ||
                    a.ActorEmail.Contains(kw) ||
                    a.EntityType.Contains(kw) ||
                    (a.Details != null && a.Details.Contains(kw)));
            }

            ViewData["CurrentFilter"] = searchString;
            var paged = await PaginatedList<AuditLog>.CreateAsync(
                query.OrderByDescending(a => a.CreatedAt),
                page,
                pageSize: 15);
            return View(paged);
        }

        // POST: Voters/Approve
        // Admin duyệt xác minh CCCD -> bật IsVerified = true để cử tri được phép bỏ phiếu
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Approve(string id)
        {
            var user = await _userManager.FindByIdAsync(id);
            if (user == null)
            {
                TempData["ErrorMessage"] = "Không tìm thấy tài khoản cử tri.";
                return RedirectToAction(nameof(Index));
            }

            user.IsVerified = true;
            user.VerifiedAt = DateTime.UtcNow;
            user.VerifiedBy = User.Identity?.Name ?? "Admin";

            var result = await _userManager.UpdateAsync(user);
            if (result.Succeeded)
            {
                // Xóa cache đếm thông báo trên thanh menu Admin và ghi nhật ký kiểm toán
                _cache.Remove("admin_nav_counts");
                await _auditLog.LogAsync("APPROVE_VOTER", "User", user.Id, $"Xác minh cử tri {user.FullName} ({user.Email}, CCCD: {user.CitizenId})");
                TempData["SuccessMessage"] = $"Đã xác minh & cấp quyền bỏ phiếu cho cử tri \"{user.FullName}\" (CCCD/Mã: {user.CitizenId}).";
            }
            else
            {
                TempData["ErrorMessage"] = "Không thể cập nhật trạng thái duyệt cử tri.";
            }

            return RedirectToAction(nameof(Index));
        }

        // POST: Voters/Revoke
        // Admin thu hồi xác minh cử tri -> tạm ngưng quyền bỏ phiếu và làm mới SecurityStamp để áp dụng ngay
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Revoke(string id)
        {
            var user = await _userManager.FindByIdAsync(id);
            if (user == null)
            {
                TempData["ErrorMessage"] = "Không tìm thấy tài khoản cử tri.";
                return RedirectToAction(nameof(Index));
            }

            if (await _userManager.IsInRoleAsync(user, "Admin"))
            {
                TempData["ErrorMessage"] = "Không thể hủy xác minh đối với tài khoản Quản trị viên.";
                return RedirectToAction(nameof(Index));
            }

            user.IsVerified = false;
            user.VerifiedAt = null;
            user.VerifiedBy = null;

            await _userManager.UpdateAsync(user);
            await _userManager.UpdateSecurityStampAsync(user);
            _cache.Remove("admin_nav_counts");
            await _auditLog.LogAsync("REVOKE_VOTER", "User", user.Id, $"Thu hồi xác minh cử tri {user.FullName} ({user.Email})");
            TempData["SuccessMessage"] = $"Đã thu hồi trạng thái xác minh của cử tri \"{user.FullName}\".";
            return RedirectToAction(nameof(Index));
        }

        // POST: Voters/GrantOrganizer
        // Admin cấp quyền Tổ chức bầu cử (Organizer) cho một tài khoản cử tri (tự động xác minh luôn nếu chưa duyệt)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> GrantOrganizer(string id)
        {
            var user = await _userManager.FindByIdAsync(id);
            if (user == null)
            {
                TempData["ErrorMessage"] = "Không tìm thấy tài khoản.";
                return RedirectToAction(nameof(Index));
            }

            if (await _userManager.IsInRoleAsync(user, "Admin"))
            {
                TempData["ErrorMessage"] = "Tài khoản Quản trị viên không thể kiêm nhiệm Organizer.";
                return RedirectToAction(nameof(Index));
            }

            if (!await _userManager.IsInRoleAsync(user, "Organizer"))
            {
                await _userManager.AddToRoleAsync(user, "Organizer");
            }

            if (!user.IsVerified)
            {
                user.IsVerified = true;
                user.VerifiedAt = DateTime.UtcNow;
                user.VerifiedBy = User.Identity?.Name ?? "Admin";
                await _userManager.UpdateAsync(user);
            }

            await _userManager.UpdateSecurityStampAsync(user);
            _cache.Remove("admin_nav_counts");
            await _auditLog.LogAsync("GRANT_ORGANIZER", "User", user.Id, $"Cấp quyền Organizer cho {user.FullName} ({user.Email})");
            TempData["SuccessMessage"] = $"Đã cấp quyền Tổ chức bầu cử (Organizer) cho \"{user.FullName}\"!";
            return RedirectToAction(nameof(Index));
        }

        // POST: Voters/RevokeOrganizer
        // Admin thu hồi quyền Organizer và đảm bảo tài khoản vẫn giữ vai trò Voter cơ bản
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RevokeOrganizer(string id)
        {
            var user = await _userManager.FindByIdAsync(id);
            if (user == null)
            {
                TempData["ErrorMessage"] = "Không tìm thấy tài khoản.";
                return RedirectToAction(nameof(Index));
            }

            if (await _userManager.IsInRoleAsync(user, "Organizer"))
            {
                await _userManager.RemoveFromRoleAsync(user, "Organizer");
            }

            if (!await _userManager.IsInRoleAsync(user, "Voter"))
            {
                await _userManager.AddToRoleAsync(user, "Voter");
            }

            await _userManager.UpdateSecurityStampAsync(user);
            await _auditLog.LogAsync("REVOKE_ORGANIZER", "User", user.Id, $"Thu hồi quyền Organizer của {user.FullName} ({user.Email})");
            TempData["SuccessMessage"] = $"Đã thu hồi quyền Organizer của \"{user.FullName}\".";
            return RedirectToAction(nameof(Index));
        }

        // POST: Voters/ToggleActive
        // Admin khóa hoặc mở khóa tài khoản cử tri (không cho khóa tài khoản Admin)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ToggleActive(string id)
        {
            var user = await _userManager.FindByIdAsync(id);
            if (user == null)
            {
                TempData["ErrorMessage"] = "Không tìm thấy tài khoản cử tri.";
                return RedirectToAction(nameof(Index));
            }

            if (await _userManager.IsInRoleAsync(user, "Admin"))
            {
                TempData["ErrorMessage"] = "Không thể khóa tài khoản Quản trị viên.";
                return RedirectToAction(nameof(Index));
            }

            user.IsActive = !user.IsActive;
            await _userManager.UpdateAsync(user);
            await _userManager.UpdateSecurityStampAsync(user);
            _cache.Remove("admin_nav_counts");
            await _auditLog.LogAsync(user.IsActive ? "UNLOCK_USER" : "LOCK_USER", "User", user.Id, $"{(user.IsActive ? "Mở khóa" : "Khóa")} tài khoản {user.FullName} ({user.Email})");

            TempData["SuccessMessage"] = user.IsActive
                ? $"Đã mở khóa tài khoản cử tri \"{user.FullName}\"."
                : $"Đã khóa tài khoản cử tri \"{user.FullName}\".";

            return RedirectToAction(nameof(Index));
        }

        // POST: Voters/Delete
        // Admin xóa tài khoản cử tri (chỉ cho xóa khi chưa từng bỏ phiếu để bảo toàn lịch sử điểm danh)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(string id)
        {
            var user = await _context.Users
                .Include(u => u.VoterTurnouts)
                .FirstOrDefaultAsync(u => u.Id == id);

            if (user == null)
            {
                TempData["ErrorMessage"] = "Không tìm thấy tài khoản cử tri.";
                return RedirectToAction(nameof(Index));
            }

            if (await _userManager.IsInRoleAsync(user, "Admin"))
            {
                TempData["ErrorMessage"] = "Không thể xóa tài khoản Quản trị viên.";
                return RedirectToAction(nameof(Index));
            }

            if (user.VoterTurnouts.Any())
            {
                TempData["ErrorMessage"] = $"Cử tri \"{user.FullName}\" đã tham gia bỏ phiếu ({user.VoterTurnouts.Count} lượt), không thể xóa lịch sử. Bạn có thể chọn Khóa tài khoản.";
                return RedirectToAction(nameof(Index));
            }

            var deletedInfo = $"{user.FullName} ({user.Email}, CCCD: {user.CitizenId})";
            var deletedId = user.Id;
            var result = await _userManager.DeleteAsync(user);
            if (result.Succeeded)
            {
                _cache.Remove("admin_nav_counts");
                await _auditLog.LogAsync("DELETE_USER", "User", deletedId, $"Xóa tài khoản chưa phát sinh phiếu: {deletedInfo}");
                TempData["SuccessMessage"] = $"Đã xóa tài khoản cử tri \"{user.FullName}\" khỏi hệ thống.";
            }
            else
            {
                TempData["ErrorMessage"] = "Xảy ra lỗi khi xóa tài khoản.";
            }

            return RedirectToAction(nameof(Index));
        }
    }
}

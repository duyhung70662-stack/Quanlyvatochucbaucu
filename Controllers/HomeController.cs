using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Quanlyvatochucbaucu.Data;
using Quanlyvatochucbaucu.Models;
using Quanlyvatochucbaucu.Models.ViewModels;
using Quanlyvatochucbaucu.Services;
using System.Diagnostics;

namespace Quanlyvatochucbaucu.Controllers
{
    public class HomeController : Controller
    {
        private readonly ILogger<HomeController> _logger;
        private readonly ApplicationDbContext _context;
        private readonly IElectionLifecycleService _lifecycleService;
        private readonly UserManager<ApplicationUser> _userManager;

        public HomeController(
            ILogger<HomeController> logger,
            ApplicationDbContext context,
            IElectionLifecycleService lifecycleService,
            UserManager<ApplicationUser> userManager)
        {
            _logger = logger;
            _context = context;
            _lifecycleService = lifecycleService;
            _userManager = userManager;
        }

        // Trang chủ / Dashboard: thống kê tổng quan, danh sách kỳ đang mở/sắp diễn ra, nhắc nhở bỏ phiếu và bảng xếp hạng realtime
        public async Task<IActionResult> Index()
        {
            // Đồng bộ trạng thái các kỳ bầu cử theo giờ Việt Nam trước khi truy vấn
            await _lifecycleService.SyncStatusesAsync();
            var now = VietnamTime.Now;

            // Lấy thông tin người dùng hiện tại (nếu đã đăng nhập) để phân quyền hiển thị
            ApplicationUser? currentUser = null;
            bool isAdmin = User.IsInRole("Admin");
            if (User.Identity != null && User.Identity.IsAuthenticated)
            {
                currentUser = await _userManager.GetUserAsync(User);
            }

            // Truy vấn tất cả kỳ bầu cử đã được Admin duyệt và đang trong thời gian bỏ phiếu
            var allApprovedActiveRaw = await _context.Elections
                .Where(e => e.ApprovalStatus == ElectionApprovalStatus.Approved
                            && e.Status == ElectionStatus.Active
                            && e.StartDate <= now && e.EndDate > now)
                .Include(e => e.Candidates)
                .Include(e => e.AllowedVoters)
                .Include(e => e.VoterTurnouts)
                .Include(e => e.AnonymousVotes)
                .OrderByDescending(e => e.VoterTurnouts.Count)
                .ThenBy(e => e.EndDate)
                .ToListAsync();

            // Lọc biệt lập phòng phiếu Private: Chỉ người có trong danh sách mới nhìn thấy
            var visibleActiveElections = new List<Election>();
            foreach (var e in allApprovedActiveRaw)
            {
                if (await _lifecycleService.CanUserAccessElectionAsync(e, currentUser, isAdmin))
                {
                    visibleActiveElections.Add(e);
                }
            }

            // Truy vấn các kỳ bầu cử đã được duyệt nhưng chưa tới giờ bắt đầu (Sắp diễn ra)
            var upcomingRaw = await _context.Elections
                .Where(e => e.ApprovalStatus == ElectionApprovalStatus.Approved
                            && e.Status == ElectionStatus.Draft
                            && e.StartDate > now)
                .Include(e => e.Candidates)
                .Include(e => e.AllowedVoters)
                .OrderBy(e => e.StartDate)
                .ToListAsync();

            var visibleUpcomingElections = new List<Election>();
            foreach (var e in upcomingRaw)
            {
                if (await _lifecycleService.CanUserAccessElectionAsync(e, currentUser, isAdmin))
                {
                    visibleUpcomingElections.Add(e);
                }
            }

            // Đếm tổng kỳ bầu cử, ứng cử viên và lượt bầu công khai/được phép thấy
            var allElectionsRaw = await _context.Elections
                .Include(e => e.AllowedVoters)
                .ToListAsync();
            var visibleElectionIds = new List<int>();
            foreach (var e in allElectionsRaw)
            {
                if (await _lifecycleService.CanUserAccessElectionAsync(e, currentUser, isAdmin))
                {
                    visibleElectionIds.Add(e.Id);
                }
            }

            // Đóng gói dữ liệu thống kê & tối đa 4 kỳ đang mở / 4 kỳ sắp diễn ra cho View
            var model = new DashboardViewModel
            {
                TotalElections = visibleElectionIds.Count,
                ActiveElectionsCount = visibleActiveElections.Count,
                TotalCandidates = await _context.Candidates.CountAsync(c => visibleElectionIds.Contains(c.ElectionId)),
                TotalVoterTurnout = await _context.VoterTurnouts.CountAsync(vt => visibleElectionIds.Contains(vt.ElectionId)),
                ActiveElections = visibleActiveElections.Take(4).ToList(),
                UpcomingElections = visibleUpcomingElections.Take(4).ToList(),
                IsCurrentUserVerified = currentUser?.IsVerified ?? true,
                IsCurrentUserActive = currentUser?.IsActive ?? true
            };

            // Nhắc nhở cử tri có kỳ bầu cử đang mở/sắp hết giờ (bao gồm cả Private nếu được mời)
            if (currentUser != null && !isAdmin && (User.IsInRole("Voter") || visibleActiveElections.Any(e => e.IsPrivate)))
            {
                model.UnvotedActiveReminders = visibleActiveElections
                    .Where(e =>
                    {
                        if (e.VoterTurnouts.Any(vt => vt.UserId == currentUser.Id)) return false;
                        if (e.IsPrivate) return _lifecycleService.IsUserInvitedToPrivateElection(e, currentUser);
                        return User.IsInRole("Voter");
                    })
                    .OrderBy(e => e.EndDate)
                    .Select(e => new ElectionReminderItem
                    {
                        ElectionId = e.Id,
                        Title = e.Title,
                        EndDate = e.EndDate,
                        TimeRemaining = e.EndDate - now
                    })
                    .ToList();
            }

            // Chọn cuộc bầu cử nổi bật (đã lọc theo quyền Private, đã mở khóa Passcode & không ẩn kết quả Live) cho Bảng Real-Time
            var featured = visibleActiveElections.FirstOrDefault(e =>
                e.Candidates.Any()
                && !e.ShouldHideResultsFromVoters
                && _lifecycleService.IsPrivateRoomUnlocked(e, currentUser, isAdmin));
            if (featured == null)
            {
                var closedRaw = await _context.Elections
                    .Where(e => e.ApprovalStatus == ElectionApprovalStatus.Approved && e.Status == ElectionStatus.Closed)
                    .Include(e => e.Candidates)
                    .Include(e => e.AllowedVoters)
                    .Include(e => e.VoterTurnouts)
                    .Include(e => e.AnonymousVotes)
                    .OrderByDescending(e => e.VoterTurnouts.Count)
                    .ThenByDescending(e => e.EndDate)
                    .ToListAsync();

                foreach (var c in closedRaw)
                {
                    if (c.Candidates.Any()
                        && await _lifecycleService.CanUserAccessElectionAsync(c, currentUser, isAdmin)
                        && _lifecycleService.IsPrivateRoomUnlocked(c, currentUser, isAdmin))
                    {
                        featured = c;
                        break;
                    }
                }
            }

            if (featured != null && featured.Candidates.Any())
            {
                model.FeaturedElection = featured;
                var totalVotes = featured.AnonymousVotes.Count;
                model.FeaturedTotalVotes = totalVotes;

                // Nhóm lá phiếu ẩn danh theo từng ứng cử viên để tính số phiếu & phần trăm
                var voteMap = featured.AnonymousVotes
                    .GroupBy(v => v.CandidateId)
                    .ToDictionary(g => g.Key, g => g.Count());

                // Sắp xếp bảng xếp hạng theo số phiếu giảm dần, nếu bằng nhau thì theo số thứ tự tranh cử
                model.FeaturedLeaderboard = featured.Candidates
                    .Select(c =>
                    {
                        var count = voteMap.TryGetValue(c.Id, out var cnt) ? cnt : 0;
                        return new CandidateStandingItem
                        {
                            CandidateId = c.Id,
                            FullName = c.FullName,
                            Organization = c.Organization,
                            AvatarUrl = c.AvatarUrl,
                            DisplayOrder = c.DisplayOrder,
                            VoteCount = count,
                            Percentage = totalVotes > 0 ? Math.Round((double)count * 100 / totalVotes, 1) : 0
                        };
                    })
                    .OrderByDescending(x => x.VoteCount)
                    .ThenBy(x => x.DisplayOrder)
                    .ToList();
            }

            return View(model);
        }

        // Trang chính sách bảo mật & nguyên tắc bỏ phiếu kín
        public IActionResult Privacy()
        {
            return View();
        }

        // Trang hiển thị lỗi chung khi hệ thống gặp ngoại lệ (môi trường Production)
        [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
        public IActionResult Error()
        {
            return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
        }
    }
}

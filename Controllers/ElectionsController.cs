using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Quanlyvatochucbaucu.Data;
using Quanlyvatochucbaucu.Hubs;
using Quanlyvatochucbaucu.Models;
using Quanlyvatochucbaucu.Models.ViewModels;
using Quanlyvatochucbaucu.Services;
using System.Security.Cryptography;
using System.Text;

namespace Quanlyvatochucbaucu.Controllers
{
    public class ElectionsController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly IElectionLifecycleService _lifecycleService;
        private readonly IHubContext<ElectionHub> _hubContext;
        private readonly IAiBiographyService _aiService;
        private readonly IAuditLogService _auditLog;
        private readonly IMemoryCache _cache;

        public ElectionsController(
            ApplicationDbContext context,
            UserManager<ApplicationUser> userManager,
            IElectionLifecycleService lifecycleService,
            IHubContext<ElectionHub> hubContext,
            IAiBiographyService aiService,
            IAuditLogService auditLog,
            IMemoryCache cache)
        {
            _context = context;
            _userManager = userManager;
            _lifecycleService = lifecycleService;
            _hubContext = hubContext;
            _aiService = aiService;
            _auditLog = auditLog;
            _cache = cache;
        }

        // GET: Elections
        // Danh sách kỳ bầu cử: hỗ trợ tìm kiếm, lọc trạng thái/duyệt, xem "Của tôi" và ẩn phòng Private không có quyền
        [AllowAnonymous]
        public async Task<IActionResult> Index(
            string? searchString,
            ElectionStatus? status,
            ElectionApprovalStatus? approvalStatus,
            bool onlyMine = false,
            int page = 1)
        {
            await _lifecycleService.SyncStatusesAsync();

            ApplicationUser? currentUser = null;
            bool isAdmin = User.IsInRole("Admin");
            if (User.Identity != null && User.Identity.IsAuthenticated)
            {
                currentUser = await _userManager.GetUserAsync(User);
            }

            var query = _context.Elections
                .AsNoTracking()
                .Include(e => e.Candidates)
                .Include(e => e.AllowedVoters)
                .Include(e => e.VoterTurnouts)
                .Include(e => e.Organizer)
                .AsQueryable();

            if (!string.IsNullOrWhiteSpace(searchString))
            {
                query = query.Where(e => e.Title.Contains(searchString) || (e.Description != null && e.Description.Contains(searchString)));
            }

            if (status.HasValue)
            {
                query = query.Where(e => e.Status == status.Value);
            }

            if (approvalStatus.HasValue)
            {
                query = query.Where(e => e.ApprovalStatus == approvalStatus.Value);
            }

            if (onlyMine && currentUser != null)
            {
                query = query.Where(e => e.OrganizerId == currentUser.Id);
            }

            var rawList = await query.OrderByDescending(e => e.CreatedAt).ThenByDescending(e => e.StartDate).ToListAsync();

            // Lọc biệt lập phòng phiếu Private & ẩn các cuộc bầu cử chưa được Admin duyệt với người dùng thường
            var visibleElections = new List<Election>();
            foreach (var e in rawList)
            {
                if (await _lifecycleService.CanUserAccessElectionAsync(e, currentUser, isAdmin))
                {
                    visibleElections.Add(e);
                }
            }

            ViewData["CurrentFilter"] = searchString;
            ViewData["CurrentStatus"] = status;
            ViewData["CurrentApprovalStatus"] = approvalStatus;
            ViewData["OnlyMine"] = onlyMine;
            ViewBag.CurrentUserId = currentUser?.Id;

            var paged = PaginatedList<Election>.CreateFromList(visibleElections, page, pageSize: 6);
            return View(paged);
        }

        // GET: Elections/Details/5
        // Trang chi tiết kỳ bầu cử & phòng bỏ phiếu (kiểm tra quyền Private, Passcode, trạng thái đã bầu & bảng xếp hạng)
        [AllowAnonymous]
        public async Task<IActionResult> Details(int? id)
        {
            if (id == null)
            {
                return NotFound();
            }

            await _lifecycleService.SyncStatusesAsync();

            var election = await _context.Elections
                .Include(e => e.Candidates)
                .Include(e => e.AllowedVoters)
                .Include(e => e.VoterTurnouts)
                .Include(e => e.AnonymousVotes)
                .Include(e => e.Organizer)
                .FirstOrDefaultAsync(m => m.Id == id);

            if (election == null)
            {
                return NotFound();
            }

            ApplicationUser? currentUser = null;
            bool isAdmin = User.IsInRole("Admin");
            if (User.Identity != null && User.Identity.IsAuthenticated)
            {
                currentUser = await _userManager.GetUserAsync(User);
            }

            // Chặn cứng truy cập link trực tiếp đối với phòng phiếu Private hoặc cuộc bầu cử chưa duyệt
            if (!await _lifecycleService.CanUserAccessElectionAsync(election, currentUser, isAdmin))
            {
                if (currentUser == null)
                {
                    return Challenge();
                }
                return Forbid();
            }

            // Nếu là phòng phiếu Private có đặt Mật khẩu phòng phiếu, yêu cầu mở khóa trước khi xem ứng viên & bỏ phiếu
            if (!_lifecycleService.IsPrivateRoomUnlocked(election, currentUser, isAdmin))
            {
                return RedirectToAction(nameof(UnlockPrivate), new { id = election.Id });
            }

            // Xác định quyền bỏ phiếu của người dùng hiện tại và lấy mã biên nhận nếu đã bầu trước đó
            bool hasVoted = false;
            string? receiptCode = null;
            bool isUserVerified = false;
            bool isUserActive = false;
            bool isEligibleForThisElection = false;

            if (currentUser != null)
            {
                isUserVerified = currentUser.IsVerified;
                isUserActive = currentUser.IsActive;

                if (election.IsPrivate)
                {
                    isEligibleForThisElection = _lifecycleService.IsUserInvitedToPrivateElection(election, currentUser);
                }
                else
                {
                    isEligibleForThisElection = !isAdmin && User.IsInRole("Voter");
                }

                var turnout = await _context.VoterTurnouts
                    .FirstOrDefaultAsync(vt => vt.ElectionId == election.Id && vt.UserId == currentUser.Id);
                if (turnout != null)
                {
                    hasVoted = true;
                    receiptCode = turnout.ReceiptCode;
                }
            }

            // Nếu Organizer bật "Ẩn kết quả trực tiếp" thì chỉ Admin và chủ sở hữu kỳ bầu cử được thấy số phiếu khi chưa đóng
            bool isOwnerOrganizer = currentUser != null && !string.IsNullOrEmpty(election.OrganizerId) && election.OrganizerId == currentUser.Id;
            bool hideLiveResultsForViewer = election.ShouldHideResultsFromVoters && !isAdmin && !isOwnerOrganizer;

            ViewBag.HasVoted = hasVoted;
            ViewBag.ReceiptCode = receiptCode;
            ViewBag.IsUserVerified = isUserVerified;
            ViewBag.IsUserActive = isUserActive;
            ViewBag.IsEligibleForThisElection = isEligibleForThisElection;
            ViewBag.IsOwnerOrganizer = isOwnerOrganizer;
            ViewBag.HideLiveResults = hideLiveResultsForViewer;

            var voteCounts = hideLiveResultsForViewer
                ? new Dictionary<int, int>()
                : election.AnonymousVotes
                    .GroupBy(v => v.CandidateId)
                    .ToDictionary(g => g.Key, g => g.Count());
            var totalVotes = hideLiveResultsForViewer ? 0 : election.AnonymousVotes.Count;

            ViewBag.VoteCounts = voteCounts;
            ViewBag.TotalVotes = totalVotes;
            ViewBag.Leaderboard = hideLiveResultsForViewer
                ? new List<CandidateStandingItem>()
                : election.Candidates
                    .Select(c =>
                    {
                        var cnt = voteCounts.TryGetValue(c.Id, out var vCount) ? vCount : 0;
                        return new CandidateStandingItem
                        {
                            CandidateId = c.Id,
                            FullName = c.FullName,
                            Organization = c.Organization,
                            AvatarUrl = c.AvatarUrl,
                            DisplayOrder = c.DisplayOrder,
                            VoteCount = cnt,
                            Percentage = totalVotes > 0 ? Math.Round((double)cnt * 100 / totalVotes, 1) : 0
                        };
                    })
                    .OrderByDescending(x => x.VoteCount)
                    .ThenBy(x => x.DisplayOrder)
                    .ToList();

            return View(election);
        }

        // POST: Elections/CastVote (MVC Form)
        // Xử lý bỏ phiếu từ Form MVC: kiểm tra hợp lệ -> ghi giao dịch bỏ phiếu kín -> phát SignalR realtime
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize]
        public async Task<IActionResult> CastVote(int electionId, int candidateId)
        {
            var currentUser = await _userManager.GetUserAsync(User);
            if (currentUser == null)
            {
                return Challenge();
            }

            var (canVote, reason, election) = await _lifecycleService.ValidateVotingEligibilityAsync(electionId, currentUser.Id);
            if (!canVote)
            {
                TempData["ErrorMessage"] = reason;
                if (election != null && !await _lifecycleService.CanUserAccessElectionAsync(election, currentUser, User.IsInRole("Admin")))
                {
                    return Forbid();
                }
                return RedirectToAction(nameof(Details), new { id = electionId });
            }

            var candidate = await _context.Candidates
                .FirstOrDefaultAsync(c => c.Id == candidateId && c.ElectionId == electionId);
            if (candidate == null)
            {
                TempData["ErrorMessage"] = "Ứng cử viên được chọn không hợp lệ hoặc không thuộc kỳ bầu cử này.";
                return RedirectToAction(nameof(Details), new { id = electionId });
            }

            try
            {
                var receiptCode = await ExecuteSecretBallotTransactionAsync(electionId, candidateId, currentUser.Id);
                await BroadcastVoteUpdateAsync(electionId);
                TempData["SuccessMessage"] = $"Bỏ phiếu thành công cho ứng cử viên \"{candidate.FullName}\"! Mã biên nhận ẩn danh: {receiptCode}";
            }
            catch (DbUpdateException)
            {
                TempData["ErrorMessage"] = "Bạn đã thực hiện quyền bỏ phiếu cho kỳ bầu cử này rồi.";
            }

            return RedirectToAction(nameof(Details), new { id = electionId });
        }

        // POST: /api/elections/{electionId}/vote (Backend API Endpoint)
        // Xử lý bỏ phiếu qua JSON API (dùng cùng quy tắc kiểm tra và giao dịch bỏ phiếu kín như CastVote)
        [HttpPost("/api/elections/{electionId}/vote")]
        [Authorize]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CastVoteApi(int electionId, [FromBody] VoteApiRequest request)
        {
            if (request == null || request.CandidateId <= 0)
            {
                return BadRequest(new { success = false, message = "Dữ liệu ứng cử viên không hợp lệ." });
            }

            var currentUser = await _userManager.GetUserAsync(User);
            if (currentUser == null)
            {
                return Unauthorized(new { success = false, message = "Phiên đăng nhập không hợp lệ." });
            }

            var (canVote, reason, election) = await _lifecycleService.ValidateVotingEligibilityAsync(electionId, currentUser.Id);
            if (election == null)
            {
                return NotFound(new { success = false, message = reason });
            }

            if (!canVote)
            {
                return StatusCode(StatusCodes.Status403Forbidden, new { success = false, message = reason });
            }

            var candidateExists = await _context.Candidates
                .AnyAsync(c => c.Id == request.CandidateId && c.ElectionId == electionId);
            if (!candidateExists)
            {
                return BadRequest(new { success = false, message = "Ứng cử viên không thuộc kỳ bầu cử này." });
            }

            try
            {
                var receiptCode = await ExecuteSecretBallotTransactionAsync(electionId, request.CandidateId, currentUser.Id);
                await BroadcastVoteUpdateAsync(electionId);
                return Ok(new
                {
                    success = true,
                    message = "Bỏ phiếu kín thành công!",
                    receiptCode
                });
            }
            catch (DbUpdateException)
            {
                return Conflict(new { success = false, message = "Cử tri đã thực hiện bỏ phiếu trong kỳ này." });
            }
        }

        // Giao dịch SQL nguyên tử đảm bảo nguyên tắc Bỏ phiếu kín (Secret Ballot):
        // 1. Bảng VoterTurnouts chỉ lưu ai đã bỏ phiếu + ReceiptCode (KHÔNG lưu chọn ứng viên nào)
        // 2. Bảng AnonymousVotes chỉ lưu CandidateId + giờ làm mờ + BallotHash (KHÔNG lưu UserId)
        private async Task<string> ExecuteSecretBallotTransactionAsync(int electionId, int candidateId, string userId)
        {
            await using var transaction = await _context.Database.BeginTransactionAsync();

            // Sinh mã biên nhận ngẫu nhiên 32 ký tự in hoa để cử tri tự tra cứu sau khi bầu
            var receiptCode = Guid.NewGuid().ToString("N").ToUpper();
            var nowUtc = DateTime.UtcNow;

            // Ghi sổ điểm danh cử tri (chống bỏ phiếu 2 lần nhờ ràng buộc Unique Index ElectionId + UserId)
            var turnout = new VoterTurnout
            {
                ElectionId = electionId,
                UserId = userId,
                VotedAt = nowUtc,
                ReceiptCode = receiptCode
            };
            _context.VoterTurnouts.Add(turnout);

            // Làm mờ thời gian xuống theo giờ (00:00 phút) để không thể đối chiếu thời điểm với bảng VoterTurnouts
            var blurredTime = new DateTime(nowUtc.Year, nowUtc.Month, nowUtc.Day, nowUtc.Hour, 0, 0, DateTimeKind.Utc);
            using var sha = SHA256.Create();
            var rawPayload = $"{electionId}:{candidateId}:{Guid.NewGuid():N}:{nowUtc.Ticks}";
            var hashString = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(rawPayload)))
                .Replace("-", "")
                .ToLowerInvariant();

            // Thả lá phiếu ẩn danh vào hòm phiếu
            var anonymousVote = new AnonymousVote
            {
                ElectionId = electionId,
                CandidateId = candidateId,
                VotedAt = blurredTime,
                BallotHash = hashString
            };
            _context.AnonymousVotes.Add(anonymousVote);

            // Commit cùng lúc cả 2 bảng: thành công cả hai hoặc rollback cả hai
            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            return receiptCode;
        }

        // Phát sóng cập nhật số phiếu & bảng xếp hạng qua SignalR ngay sau khi có người bỏ phiếu
        private async Task BroadcastVoteUpdateAsync(int electionId)
        {
            var electionMeta = await _context.Elections
                .AsNoTracking()
                .FirstOrDefaultAsync(e => e.Id == electionId);
            if (electionMeta == null) return;

            var isPrivate = electionMeta.IsPrivate;
            var hideLive = electionMeta.ShouldHideResultsFromVoters;
            var electionTurnout = await _context.VoterTurnouts.CountAsync(vt => vt.ElectionId == electionId);
            var globalTurnout = await _context.VoterTurnouts.CountAsync();

            // Nếu bật ẩn kết quả trực tiếp -> chỉ gửi tổng lượt điểm danh, tuyệt đối không gửi số phiếu từng ứng viên
            if (hideLive)
            {
                var turnoutOnlyPayload = new
                {
                    electionId,
                    electionTurnout,
                    globalTurnout,
                    resultsHidden = true
                };
                await _hubContext.Clients.Group($"election-{electionId}").SendAsync("ReceiveVoteUpdate", turnoutOnlyPayload);
                if (!isPrivate)
                {
                    await _hubContext.Clients.All.SendAsync("ReceiveDashboardTurnoutUpdate", turnoutOnlyPayload);
                }
                return;
            }

            var candidates = await _context.Candidates
                .Where(c => c.ElectionId == electionId)
                .ToListAsync();

            var voteCounts = await _context.AnonymousVotes
                .Where(v => v.ElectionId == electionId)
                .GroupBy(v => v.CandidateId)
                .Select(g => new { CandidateId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.CandidateId, x => x.Count);

            var totalVotes = voteCounts.Values.Sum();

            var leaderboard = candidates
                .Select(c =>
                {
                    var cnt = voteCounts.TryGetValue(c.Id, out var vCnt) ? vCnt : 0;
                    return new CandidateStandingItem
                    {
                        CandidateId = c.Id,
                        FullName = c.FullName,
                        Organization = c.Organization,
                        AvatarUrl = string.IsNullOrEmpty(c.AvatarUrl) ? "/images/default-avatar.svg" : c.AvatarUrl,
                        DisplayOrder = c.DisplayOrder,
                        VoteCount = cnt,
                        Percentage = totalVotes > 0 ? Math.Round((double)cnt * 100 / totalVotes, 1) : 0
                    };
                })
                .OrderByDescending(x => x.VoteCount)
                .ThenBy(x => x.DisplayOrder)
                .ToList();

            var payload = new
            {
                electionId,
                electionTurnout,
                globalTurnout,
                totalVotes,
                leaderboard
            };

            // Gửi dữ liệu mới tới nhóm đang xem chi tiết kỳ bầu cử; chỉ phát lên Dashboard chung nếu là bầu cử công khai
            await _hubContext.Clients.Group($"election-{electionId}").SendAsync("ReceiveVoteUpdate", payload);
            if (!isPrivate)
            {
                await _hubContext.Clients.All.SendAsync("ReceiveDashboardTurnoutUpdate", payload);
            }
        }

        // GET: Elections/Create (Chỉ Organizer tạo cuộc bầu cử mới)
        [Authorize(Roles = "Organizer")]
        public IActionResult Create()
        {
            var now = VietnamTime.Now;
            var trimmedNow = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0);
            var model = new Election
            {
                StartDate = trimmedNow.AddMinutes(5),
                EndDate = trimmedNow.AddDays(7),
                Status = ElectionStatus.Draft,
                IsPrivate = true,
                ApprovalStatus = ElectionApprovalStatus.Draft,
                CreatedBy = User.Identity?.Name ?? "Organizer"
            };
            return View(model);
        }

        // GET: Elections/UnlockPrivate/5
        // Hiển thị màn hình yêu cầu nhập Mật khẩu phòng phiếu (Passcode) cho cuộc bầu cử Private
        [HttpGet]
        [Authorize]
        public async Task<IActionResult> UnlockPrivate(int? id)
        {
            if (id == null) return NotFound();

            var election = await _context.Elections
                .Include(e => e.AllowedVoters)
                .FirstOrDefaultAsync(e => e.Id == id);

            if (election == null) return NotFound();

            var currentUser = await _userManager.GetUserAsync(User);
            bool isAdmin = User.IsInRole("Admin");

            if (!await _lifecycleService.CanUserAccessElectionAsync(election, currentUser, isAdmin))
            {
                if (currentUser == null) return Challenge();
                return Forbid();
            }

            if (_lifecycleService.IsPrivateRoomUnlocked(election, currentUser, isAdmin))
            {
                return RedirectToAction(nameof(Details), new { id = election.Id });
            }

            return View(election);
        }

        // POST: Elections/UnlockPrivate/5
        // Kiểm tra Mật khẩu phòng phiếu (Passcode); có giới hạn tốc độ gọi để chống dò mật khẩu brute-force
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize]
        [EnableRateLimiting("StrictEndpointPolicy")]
        public async Task<IActionResult> UnlockPrivate(int id, string? passcode)
        {
            var election = await _context.Elections
                .Include(e => e.AllowedVoters)
                .FirstOrDefaultAsync(e => e.Id == id);

            if (election == null) return NotFound();

            var currentUser = await _userManager.GetUserAsync(User);
            bool isAdmin = User.IsInRole("Admin");

            if (!await _lifecycleService.CanUserAccessElectionAsync(election, currentUser, isAdmin))
            {
                if (currentUser == null) return Challenge();
                return Forbid();
            }

            if (currentUser == null) return Challenge();

            if (_lifecycleService.IsPrivateRoomUnlocked(election, currentUser, isAdmin))
            {
                return RedirectToAction(nameof(Details), new { id = election.Id });
            }

            string entered = (passcode ?? string.Empty).Trim();
            string expected = (election.RoomPasscode ?? string.Empty).Trim();

            if (string.IsNullOrEmpty(entered) || !string.Equals(entered, expected, StringComparison.Ordinal))
            {
                ViewBag.UnlockError = "Mật khẩu phòng phiếu (Passcode) không chính xác. Vui lòng kiểm tra lại với Người tổ chức.";
                return View(election);
            }

            // Nếu nhập đúng Passcode -> đánh dấu mở khóa vào Session và chuyển vào trang phòng phiếu
            _lifecycleService.MarkPrivateRoomUnlocked(election.Id, currentUser.Id);
            TempData["SuccessMessage"] = $"Đã mở khóa phòng phiếu \"{election.Title}\" thành công!";
            return RedirectToAction(nameof(Details), new { id = election.Id });
        }

        // POST: Elections/Create
        // Lưu bản nháp cuộc bầu cử mới (Private bắt buộc Passcode tối thiểu 4 ký tự)
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Organizer")]
        public async Task<IActionResult> Create([Bind("Title,Description,StartDate,EndDate,IsPrivate,RoomPasscode,HideLiveResultsUntilClosed")] Election election)
        {
            var currentUser = await _userManager.GetUserAsync(User);
            if (currentUser == null)
            {
                return Challenge();
            }

            if (election.EndDate <= election.StartDate)
            {
                ModelState.AddModelError("EndDate", "Thời gian kết thúc phải diễn ra sau thời gian bắt đầu.");
            }

            if (election.IsPrivate)
            {
                var passcode = election.RoomPasscode?.Trim() ?? string.Empty;
                if (passcode.Length < 4)
                {
                    ModelState.AddModelError("RoomPasscode", "Phòng phiếu Private bắt buộc phải có Mật khẩu phòng phiếu (tối thiểu 4 ký tự).");
                }
                else
                {
                    election.RoomPasscode = passcode;
                }
            }
            else
            {
                election.RoomPasscode = null;
            }

            if (ModelState.IsValid)
            {
                election.CreatedAt = DateTime.UtcNow;
                election.OrganizerId = currentUser.Id;
                election.CreatedBy = currentUser.FullName;
                election.Status = ElectionStatus.Draft;
                election.ApprovalStatus = ElectionApprovalStatus.Draft;

                _context.Add(election);
                await _context.SaveChangesAsync();
                TempData["SuccessMessage"] = $"Đã tạo bản nháp cuộc bầu cử \"{election.Title}\". Hãy thêm ứng cử viên, nạp danh sách cử tri (nếu Private) rồi bấm Gửi Admin phê duyệt!";
                return RedirectToAction(nameof(Details), new { id = election.Id });
            }
            return View(election);
        }

        // GET: Elections/Edit/5 (Chỉ Organizer chủ sở hữu và chỉ khi Draft/Rejected)
        [Authorize(Roles = "Organizer")]
        public async Task<IActionResult> Edit(int? id)
        {
            if (id == null)
            {
                return NotFound();
            }

            await _lifecycleService.SyncStatusesAsync();

            var election = await _context.Elections
                .Include(e => e.VoterTurnouts)
                .Include(e => e.AnonymousVotes)
                .FirstOrDefaultAsync(e => e.Id == id);
            if (election == null)
            {
                return NotFound();
            }

            var currentUser = await _userManager.GetUserAsync(User);
            if (currentUser == null || election.OrganizerId != currentUser.Id)
            {
                return Forbid();
            }

            if (!election.IsEditableByOrganizer)
            {
                TempData["ErrorMessage"] = "Cuộc bầu cử đang chờ Admin phê duyệt hoặc đã được duyệt, đã khóa quyền chỉnh sửa.";
                return RedirectToAction(nameof(Details), new { id = election.Id });
            }

            return View(election);
        }

        // POST: Elections/Edit/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Organizer")]
        public async Task<IActionResult> Edit(int id, [Bind("Id,Title,Description,StartDate,EndDate,IsPrivate,RoomPasscode,HideLiveResultsUntilClosed")] Election formModel)
        {
            if (id != formModel.Id)
            {
                return NotFound();
            }

            var election = await _context.Elections
                .Include(e => e.VoterTurnouts)
                .Include(e => e.AnonymousVotes)
                .FirstOrDefaultAsync(e => e.Id == id);
            if (election == null)
            {
                return NotFound();
            }

            var currentUser = await _userManager.GetUserAsync(User);
            if (currentUser == null || election.OrganizerId != currentUser.Id)
            {
                return Forbid();
            }

            if (!election.IsEditableByOrganizer)
            {
                TempData["ErrorMessage"] = "Cuộc bầu cử đang chờ duyệt hoặc đã được phê duyệt, không thể chỉnh sửa.";
                return RedirectToAction(nameof(Details), new { id = election.Id });
            }

            if (formModel.EndDate <= formModel.StartDate)
            {
                ModelState.AddModelError("EndDate", "Thời gian kết thúc phải diễn ra sau thời gian bắt đầu.");
            }

            string? normalizedPasscode = null;
            if (formModel.IsPrivate)
            {
                var passcode = formModel.RoomPasscode?.Trim() ?? string.Empty;
                if (passcode.Length < 4)
                {
                    ModelState.AddModelError("RoomPasscode", "Phòng phiếu Private bắt buộc phải có Mật khẩu phòng phiếu (tối thiểu 4 ký tự).");
                }
                else
                {
                    normalizedPasscode = passcode;
                }
            }

            if (ModelState.IsValid)
            {
                election.Title = formModel.Title;
                election.Description = formModel.Description;
                election.StartDate = formModel.StartDate;
                election.EndDate = formModel.EndDate;
                election.IsPrivate = formModel.IsPrivate;
                election.RoomPasscode = normalizedPasscode;
                election.HideLiveResultsUntilClosed = formModel.HideLiveResultsUntilClosed;

                await _context.SaveChangesAsync();
                TempData["SuccessMessage"] = $"Cập nhật cuộc bầu cử \"{election.Title}\" thành công!";
                return RedirectToAction(nameof(Details), new { id = election.Id });
            }
            election.IsPrivate = formModel.IsPrivate;
            election.RoomPasscode = formModel.RoomPasscode;
            return View(election);
        }

        // POST: Elections/SubmitForApproval (Bước 3 - Organizer gửi Admin phê duyệt)
        // Kiểm tra đủ điều kiện (có ít nhất 1 ứng viên, và nếu Private phải có ít nhất 1 cử tri mời) rồi khóa sửa chờ Admin duyệt
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Organizer")]
        public async Task<IActionResult> SubmitForApproval(int id)
        {
            var election = await _context.Elections
                .Include(e => e.Candidates)
                .Include(e => e.AllowedVoters)
                .FirstOrDefaultAsync(e => e.Id == id);
            if (election == null)
            {
                return NotFound();
            }

            var currentUser = await _userManager.GetUserAsync(User);
            if (currentUser == null || election.OrganizerId != currentUser.Id)
            {
                return Forbid();
            }

            if (!election.IsEditableByOrganizer)
            {
                TempData["ErrorMessage"] = "Cuộc bầu cử đã được gửi duyệt hoặc phê duyệt trước đó.";
                return RedirectToAction(nameof(Details), new { id });
            }

            if (!election.Candidates.Any())
            {
                TempData["ErrorMessage"] = "Vui lòng thêm ít nhất 1 ứng cử viên trước khi gửi Admin phê duyệt.";
                return RedirectToAction(nameof(Details), new { id });
            }

            if (election.IsPrivate && !election.AllowedVoters.Any())
            {
                TempData["ErrorMessage"] = "Đây là cuộc bầu cử nội bộ (Private). Vui lòng nạp ít nhất 1 cử tri vào danh sách được phép bầu trước khi gửi duyệt.";
                return RedirectToAction(nameof(ManageVoters), new { id });
            }

            election.ApprovalStatus = ElectionApprovalStatus.PendingApproval;
            election.RejectionReason = null;
            election.SubmittedForApprovalAt = DateTime.UtcNow;
            election.Status = ElectionStatus.Draft;

            await _context.SaveChangesAsync();
            _cache.Remove("admin_nav_counts");
            await _auditLog.LogAsync("SUBMIT_ELECTION", "Election", election.Id.ToString(), $"Organizer gửi yêu cầu phê duyệt: {election.Title}");
            TempData["SuccessMessage"] = $"Đã gửi cuộc bầu cử \"{election.Title}\" lên Quản trị viên phê duyệt. Quyền chỉnh sửa hiện đã tạm khóa.";
            return RedirectToAction(nameof(Details), new { id });
        }

        // POST: Elections/ApproveElection (Bước 4 - Admin duyệt)
        // Admin phê duyệt cuộc bầu cử -> chuyển sang Approved, kích hoạt vòng đời tự chạy theo giờ & ghi Audit Log
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> ApproveElection(int id)
        {
            var election = await _context.Elections.FindAsync(id);
            if (election == null)
            {
                return NotFound();
            }

            if (election.ApprovalStatus != ElectionApprovalStatus.PendingApproval)
            {
                TempData["ErrorMessage"] = "Chỉ có thể phê duyệt các cuộc bầu cử đang ở trạng thái Chờ phê duyệt (PendingApproval).";
                return RedirectToAction(nameof(Details), new { id });
            }

            election.ApprovalStatus = ElectionApprovalStatus.Approved;
            election.ApprovedAt = DateTime.UtcNow;
            election.ApprovedBy = User.Identity?.Name ?? "Admin";
            election.RejectionReason = null;
            election.Status = election.ComputeLifecycleStatus();

            await _context.SaveChangesAsync();
            _cache.Remove("admin_nav_counts");
            await _auditLog.LogAsync("APPROVE_ELECTION", "Election", election.Id.ToString(), $"Phê duyệt cuộc bầu cử: {election.Title}");
            TempData["SuccessMessage"] = $"Đã PHÊ DUYỆT cuộc bầu cử \"{election.Title}\". Hệ thống đã kích hoạt vòng đời tự động theo ngày giờ quy định!";
            return RedirectToAction(nameof(Details), new { id });
        }

        // POST: Elections/RejectElection (Bước 4 - Admin từ chối kèm lý do)
        // Admin từ chối cuộc bầu cử kèm lý do -> trả về trạng thái Rejected để Organizer sửa và gửi lại
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> RejectElection(int id, string rejectionReason)
        {
            var election = await _context.Elections.FindAsync(id);
            if (election == null)
            {
                return NotFound();
            }

            if (election.ApprovalStatus != ElectionApprovalStatus.PendingApproval)
            {
                TempData["ErrorMessage"] = "Chỉ có thể từ chối các cuộc bầu cử đang ở trạng thái Chờ phê duyệt (PendingApproval).";
                return RedirectToAction(nameof(Details), new { id });
            }

            if (string.IsNullOrWhiteSpace(rejectionReason))
            {
                TempData["ErrorMessage"] = "Vui lòng nhập lý do từ chối để Organizer biết và chỉnh sửa lại.";
                return RedirectToAction(nameof(Details), new { id });
            }

            election.ApprovalStatus = ElectionApprovalStatus.Rejected;
            election.RejectionReason = rejectionReason.Trim();
            election.Status = ElectionStatus.Draft;

            await _context.SaveChangesAsync();
            _cache.Remove("admin_nav_counts");
            await _auditLog.LogAsync("REJECT_ELECTION", "Election", election.Id.ToString(), $"Từ chối cuộc bầu cử \"{election.Title}\": {election.RejectionReason}");
            TempData["SuccessMessage"] = $"Đã TỪ CHỐI cuộc bầu cử \"{election.Title}\" và trả về cho Organizer chỉnh sửa.";
            return RedirectToAction(nameof(Details), new { id });
        }

        // POST: Elections/TogglePauseElection (Admin tạm dừng khẩn cấp / mở lại cuộc bầu cử)
        // Admin tạm dừng nhận phiếu khẩn cấp hoặc mở lại hòm phiếu (khi chưa hết giờ kết thúc)
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> TogglePauseElection(int id)
        {
            var election = await _context.Elections.FindAsync(id);
            if (election == null)
            {
                return NotFound();
            }

            if (election.ApprovalStatus != ElectionApprovalStatus.Approved)
            {
                TempData["ErrorMessage"] = "Chỉ có thể tạm dừng hoặc tiếp tục cuộc bầu cử đã được phê duyệt.";
                return RedirectToAction(nameof(Details), new { id });
            }

            var now = VietnamTime.Now;
            if (now >= election.EndDate)
            {
                TempData["ErrorMessage"] = "Cuộc bầu cử đã kết thúc, không thể thay đổi trạng thái tạm dừng.";
                return RedirectToAction(nameof(Details), new { id });
            }

            if (election.Status == ElectionStatus.Paused)
            {
                election.Status = now < election.StartDate ? ElectionStatus.Draft : ElectionStatus.Active;
                await _context.SaveChangesAsync();
                await _auditLog.LogAsync("RESUME_ELECTION", "Election", election.Id.ToString(), $"Mở lại cuộc bầu cử: {election.Title}");
                TempData["SuccessMessage"] = $"Đã MỞ LẠI hòm phiếu cho cuộc bầu cử \"{election.Title}\".";
            }
            else
            {
                election.Status = ElectionStatus.Paused;
                await _context.SaveChangesAsync();
                await _auditLog.LogAsync("PAUSE_ELECTION", "Election", election.Id.ToString(), $"Tạm dừng cuộc bầu cử: {election.Title}");
                TempData["SuccessMessage"] = $"Đã TẠM DỪNG nhận phiếu cho cuộc bầu cử \"{election.Title}\".";
            }

            return RedirectToAction(nameof(Details), new { id });
        }

        // GET: Elections/ManageVoters/5 (Organizer nạp danh sách cử tri Private)
        // Trang quản lý danh sách Email/CCCD/MSSV được phép vào phòng phiếu Private
        [Authorize(Roles = "Organizer")]
        public async Task<IActionResult> ManageVoters(int id)
        {
            var election = await _context.Elections
                .Include(e => e.AllowedVoters)
                .Include(e => e.VoterTurnouts)
                .Include(e => e.AnonymousVotes)
                .FirstOrDefaultAsync(e => e.Id == id);
            if (election == null)
            {
                return NotFound();
            }

            var currentUser = await _userManager.GetUserAsync(User);
            if (currentUser == null || election.OrganizerId != currentUser.Id)
            {
                return Forbid();
            }

            if (!election.IsPrivate)
            {
                TempData["ErrorMessage"] = "Cuộc bầu cử này đang ở chế độ Công khai (Public), không cần danh sách cử tri riêng.";
                return RedirectToAction(nameof(Details), new { id });
            }

            return View(election);
        }

        // POST: Elections/AddAllowedVoter
        // Thêm từng cử tri (chuẩn hóa chữ in hoa, chống trùng) vào danh sách được phép bầu phòng Private
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Organizer")]
        public async Task<IActionResult> AddAllowedVoter(int electionId, string identifier, string? note)
        {
            var election = await _context.Elections
                .Include(e => e.AllowedVoters)
                .Include(e => e.VoterTurnouts)
                .Include(e => e.AnonymousVotes)
                .FirstOrDefaultAsync(e => e.Id == electionId);
            if (election == null)
            {
                return NotFound();
            }

            var currentUser = await _userManager.GetUserAsync(User);
            if (currentUser == null || election.OrganizerId != currentUser.Id)
            {
                return Forbid();
            }

            if (!election.IsEditableByOrganizer)
            {
                TempData["ErrorMessage"] = "Cuộc bầu cử đã khóa chỉnh sửa danh sách cử tri.";
                return RedirectToAction(nameof(ManageVoters), new { id = electionId });
            }

            if (string.IsNullOrWhiteSpace(identifier))
            {
                TempData["ErrorMessage"] = "Vui lòng nhập Email hoặc CCCD / Mã sinh viên.";
                return RedirectToAction(nameof(ManageVoters), new { id = electionId });
            }

            var norm = identifier.Trim().ToUpperInvariant();
            if (election.AllowedVoters.Any(av => av.Identifier == norm))
            {
                TempData["ErrorMessage"] = $"Định danh \"{identifier}\" đã có sẵn trong danh sách.";
                return RedirectToAction(nameof(ManageVoters), new { id = electionId });
            }

            _context.ElectionAllowedVoters.Add(new ElectionAllowedVoter
            {
                ElectionId = electionId,
                Identifier = norm,
                Note = note?.Trim(),
                AddedBy = currentUser.Email,
                AddedAt = DateTime.UtcNow
            });

            await _context.SaveChangesAsync();
            TempData["SuccessMessage"] = $"Đã thêm \"{norm}\" vào phòng phiếu kín!";
            return RedirectToAction(nameof(ManageVoters), new { id = electionId });
        }

        // POST: Elections/BulkImportAllowedVoters
        // Nhập hàng loạt cử tri (tách theo dòng/dấu phẩy/chấm phẩy) và tự động bỏ qua mã bị trùng
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Organizer")]
        public async Task<IActionResult> BulkImportAllowedVoters(int electionId, string bulkIdentifiers)
        {
            var election = await _context.Elections
                .Include(e => e.AllowedVoters)
                .Include(e => e.VoterTurnouts)
                .Include(e => e.AnonymousVotes)
                .FirstOrDefaultAsync(e => e.Id == electionId);
            if (election == null)
            {
                return NotFound();
            }

            var currentUser = await _userManager.GetUserAsync(User);
            if (currentUser == null || election.OrganizerId != currentUser.Id)
            {
                return Forbid();
            }

            if (!election.IsEditableByOrganizer)
            {
                TempData["ErrorMessage"] = "Cuộc bầu cử đã khóa chỉnh sửa danh sách cử tri.";
                return RedirectToAction(nameof(ManageVoters), new { id = electionId });
            }

            if (string.IsNullOrWhiteSpace(bulkIdentifiers))
            {
                TempData["ErrorMessage"] = "Vui lòng nhập danh sách Email hoặc Mã sinh viên.";
                return RedirectToAction(nameof(ManageVoters), new { id = electionId });
            }

            var existingSet = election.AllowedVoters.Select(a => a.Identifier).ToHashSet();
            var tokens = bulkIdentifiers
                .Split(new[] { '\r', '\n', ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(t => t.Trim().ToUpperInvariant())
                .Where(t => !string.IsNullOrEmpty(t))
                .Distinct()
                .ToList();

            int addedCount = 0;
            foreach (var token in tokens)
            {
                if (existingSet.Contains(token)) continue;
                _context.ElectionAllowedVoters.Add(new ElectionAllowedVoter
                {
                    ElectionId = electionId,
                    Identifier = token,
                    Note = "Nhập hàng loạt",
                    AddedBy = currentUser.Email,
                    AddedAt = DateTime.UtcNow
                });
                existingSet.Add(token);
                addedCount++;
            }

            await _context.SaveChangesAsync();
            TempData["SuccessMessage"] = $"Đã nạp thành công {addedCount} cử tri mới vào danh sách phòng phiếu kín (bỏ qua {tokens.Count - addedCount} mục trùng).";
            return RedirectToAction(nameof(ManageVoters), new { id = electionId });
        }

        // POST: Elections/RemoveAllowedVoter
        // Xóa một cử tri khỏi danh sách được mời (chỉ khi cuộc bầu cử vẫn ở trạng thái sửa được)
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Organizer")]
        public async Task<IActionResult> RemoveAllowedVoter(int id)
        {
            var entry = await _context.ElectionAllowedVoters
                .Include(av => av.Election)
                    .ThenInclude(e => e!.VoterTurnouts)
                .Include(av => av.Election)
                    .ThenInclude(e => e!.AnonymousVotes)
                .FirstOrDefaultAsync(av => av.Id == id);
            if (entry == null || entry.Election == null)
            {
                return NotFound();
            }

            var currentUser = await _userManager.GetUserAsync(User);
            if (currentUser == null || entry.Election.OrganizerId != currentUser.Id)
            {
                return Forbid();
            }

            if (!entry.Election.IsEditableByOrganizer)
            {
                TempData["ErrorMessage"] = "Cuộc bầu cử đã khóa chỉnh sửa danh sách cử tri.";
                return RedirectToAction(nameof(ManageVoters), new { id = entry.ElectionId });
            }

            var electionId = entry.ElectionId;
            _context.ElectionAllowedVoters.Remove(entry);
            await _context.SaveChangesAsync();
            TempData["SuccessMessage"] = $"Đã xóa \"{entry.Identifier}\" khỏi danh sách phòng phiếu kín.";
            return RedirectToAction(nameof(ManageVoters), new { id = electionId });
        }

        // GET: Elections/Delete/5
        // Trang xác nhận xóa kỳ bầu cử (cấm xóa nếu đã có phiếu để bảo toàn biên nhận và lịch sử)
        [Authorize(Roles = "Admin,Organizer")]
        public async Task<IActionResult> Delete(int? id)
        {
            if (id == null)
            {
                return NotFound();
            }

            await _lifecycleService.SyncStatusesAsync();

            var election = await _context.Elections
                .Include(e => e.Candidates)
                .Include(e => e.VoterTurnouts)
                .Include(e => e.AnonymousVotes)
                .FirstOrDefaultAsync(m => m.Id == id);
            if (election == null)
            {
                return NotFound();
            }

            if (election.VoterTurnouts.Any() || election.AnonymousVotes.Any())
            {
                TempData["ErrorMessage"] = "Không thể xóa cuộc bầu cử đã phát sinh phiếu bầu để bảo toàn biên nhận và lịch sử kiểm phiếu.";
                return RedirectToAction(nameof(Details), new { id });
            }

            if (!User.IsInRole("Admin"))
            {
                var currentUser = await _userManager.GetUserAsync(User);
                if (currentUser == null || election.OrganizerId != currentUser.Id)
                {
                    return Forbid();
                }

                if (!election.IsEditableByOrganizer)
                {
                    TempData["ErrorMessage"] = "Organizer không thể xóa cuộc bầu cử đang chờ duyệt hoặc đã được phê duyệt.";
                    return RedirectToAction(nameof(Details), new { id });
                }
            }

            return View(election);
        }

        // POST: Elections/Delete/5
        // Thực hiện xóa kỳ bầu cử chưa phát sinh phiếu và ghi nhận vào nhật ký kiểm toán
        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Admin,Organizer")]
        public async Task<IActionResult> DeleteConfirmed(int id)
        {
            var election = await _context.Elections
                .Include(e => e.Candidates)
                .Include(e => e.VoterTurnouts)
                .Include(e => e.AnonymousVotes)
                .FirstOrDefaultAsync(e => e.Id == id);
            if (election != null)
            {
                if (election.VoterTurnouts.Any() || election.AnonymousVotes.Any())
                {
                    TempData["ErrorMessage"] = "Không thể xóa cuộc bầu cử đã phát sinh phiếu bầu để bảo toàn biên nhận và lịch sử kiểm phiếu.";
                    return RedirectToAction(nameof(Details), new { id });
                }

                if (!User.IsInRole("Admin"))
                {
                    var currentUser = await _userManager.GetUserAsync(User);
                    if (currentUser == null || election.OrganizerId != currentUser.Id)
                    {
                        return Forbid();
                    }

                    if (!election.IsEditableByOrganizer)
                    {
                        TempData["ErrorMessage"] = "Organizer không thể xóa cuộc bầu cử đang chờ duyệt hoặc đã được phê duyệt.";
                        return RedirectToAction(nameof(Details), new { id });
                    }
                }

                var deletedTitle = election.Title;
                _context.Elections.Remove(election);
                await _context.SaveChangesAsync();
                _cache.Remove("admin_nav_counts");
                await _auditLog.LogAsync("DELETE_ELECTION", "Election", id.ToString(), $"Xóa cuộc bầu cử chưa phát sinh phiếu: {deletedTitle}");
                TempData["SuccessMessage"] = $"Đã xóa kỳ bầu cử \"{deletedTitle}\" thành công!";
            }

            return RedirectToAction(nameof(Index));
        }

        // GET: Elections/VerifyReceipt?code=...
        // Trang công khai tra cứu & xác minh mã biên nhận 32 ký tự (không tiết lộ ứng viên đã chọn)
        [HttpGet]
        [AllowAnonymous]
        public async Task<IActionResult> VerifyReceipt(string? code)
        {
            var model = new VerifyReceiptViewModel
            {
                QueryCode = code?.Trim()
            };

            // Nếu người dùng bấm Kiểm tra khi bỏ trống ô mã -> hiển thị cảnh báo nhắc nhập mã
            if (string.IsNullOrWhiteSpace(model.QueryCode))
            {
                if (Request.Query.ContainsKey("code"))
                {
                    ViewBag.ValidationError = "Vui lòng nhập mã biên nhận điện tử (32 ký tự) trước khi kiểm tra.";
                }
                return View(model);
            }

            // Chuẩn hóa sang chữ in hoa để tra cứu không phân biệt hoa/thường
            model.Searched = true;
            var normalized = model.QueryCode.Trim().ToUpperInvariant();

            var turnout = await _context.VoterTurnouts
                .AsNoTracking()
                .Include(vt => vt.Election)
                .Include(vt => vt.User)
                .FirstOrDefaultAsync(vt => vt.ReceiptCode == normalized);

            if (turnout == null || turnout.Election == null)
            {
                model.Found = false;
                return View(model);
            }

            // Đổ thông tin xác thực: tên kỳ, giờ bầu (UTC+7) và định danh cử tri đã che bớt ký tự
            model.Found = true;
            model.ReceiptCode = turnout.ReceiptCode;
            model.ElectionId = turnout.ElectionId;
            model.ElectionTitle = turnout.Election.Title;
            model.IsPrivateElection = turnout.Election.IsPrivate;
            model.ElectionStatus = turnout.Election.EffectiveStatus;
            model.VotedAtVietnam = VietnamTime.ToVietnamTime(turnout.VotedAt);
            model.MaskedVoterHint = MaskEmailOrId(turnout.User?.Email ?? turnout.User?.CitizenId);

            return View(model);
        }

        // Che bớt email hoặc CCCD trước khi hiển thị công khai trên trang tra cứu biên nhận (VD: vo***@voting.local)
        private static string MaskEmailOrId(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "Ẩn danh";
            var atIdx = raw.IndexOf('@');
            if (atIdx > 2)
            {
                return raw[..2] + "***" + raw[atIdx..];
            }
            if (raw.Length > 4)
            {
                return raw[..2] + "***" + raw[^2..];
            }
            return "***";
        }

        // GET: Elections/ExportResultsCsv/5
        // Xuất biên bản kiểm phiếu ra file CSV UTF-8 (có BOM để Excel đọc đúng tiếng Việt, chỉ cho tải khi đã đóng hoặc là Admin/Owner)
        [HttpGet]
        [AllowAnonymous]
        public async Task<IActionResult> ExportResultsCsv(int id)
        {
            await _lifecycleService.SyncStatusesAsync();
            var election = await _context.Elections
                .AsNoTracking()
                .Include(e => e.Candidates)
                .Include(e => e.AllowedVoters)
                .Include(e => e.VoterTurnouts)
                .Include(e => e.AnonymousVotes)
                .Include(e => e.Organizer)
                .FirstOrDefaultAsync(e => e.Id == id);

            if (election == null) return NotFound();

            ApplicationUser? currentUser = null;
            bool isAdmin = User.IsInRole("Admin");
            if (User.Identity != null && User.Identity.IsAuthenticated)
            {
                currentUser = await _userManager.GetUserAsync(User);
            }

            if (!await _lifecycleService.CanUserAccessElectionAsync(election, currentUser, isAdmin)
                || !_lifecycleService.IsPrivateRoomUnlocked(election, currentUser, isAdmin))
            {
                if (currentUser == null) return Challenge();
                return Forbid();
            }

            bool isOwner = currentUser != null && !string.IsNullOrEmpty(election.OrganizerId) && election.OrganizerId == currentUser.Id;
            if (election.EffectiveStatus != ElectionStatus.Closed && !isAdmin && !isOwner)
            {
                TempData["ErrorMessage"] = "Biên bản kiểm phiếu chỉ được xuất sau khi kỳ bầu cử kết thúc.";
                return RedirectToAction(nameof(Details), new { id });
            }

            var voteMap = election.AnonymousVotes
                .GroupBy(v => v.CandidateId)
                .ToDictionary(g => g.Key, g => g.Count());
            int totalVotes = election.AnonymousVotes.Count;

            // Ngăn chặn CSV Formula Injection (thêm dấu ' nếu chuỗi bắt đầu bằng =, +, -, @)
            static string CsvEscape(string? val)
            {
                var s = val ?? string.Empty;
                if (s.StartsWith('=') || s.StartsWith('+') || s.StartsWith('-') || s.StartsWith('@'))
                {
                    s = "'" + s;
                }
                return "\"" + s.Replace("\"", "\"\"") + "\"";
            }

            var sb = new StringBuilder();
            sb.AppendLine($"\"BIÊN BẢN KIỂM PHIẾU BẦU CỬ ĐIỆN TỬ\",{CsvEscape(election.Title)}");
            sb.AppendLine($"\"Phạm vi\",{CsvEscape(election.IsPrivate ? "Phòng phiếu kín nội bộ (Private)" : "Bầu cử công khai (Public)")}");
            sb.AppendLine($"\"Đơn vị tổ chức\",{CsvEscape(election.Organizer?.FullName ?? election.CreatedBy ?? "Ban Quản trị")}");
            sb.AppendLine($"\"Thời gian mở phiếu\",{CsvEscape(election.StartDate.ToString("dd/MM/yyyy HH:mm"))}");
            sb.AppendLine($"\"Thời gian đóng phiếu\",{CsvEscape(election.EndDate.ToString("dd/MM/yyyy HH:mm"))}");
            sb.AppendLine($"\"Tổng lượt cử tri điểm danh\",\"{election.VoterTurnouts.Count}\"");
            sb.AppendLine($"\"Tổng số phiếu hợp lệ\",\"{totalVotes}\"");
            sb.AppendLine($"\"Thời điểm xuất biên bản (UTC+7)\",{CsvEscape(VietnamTime.Now.ToString("dd/MM/yyyy HH:mm:ss"))}");
            sb.AppendLine();
            sb.AppendLine("\"Xếp hạng\",\"Số thứ tự\",\"Họ và tên ứng cử viên\",\"Đơn vị công tác\",\"Số phiếu bầu\",\"Tỷ lệ (%)\",\"Kết quả\"");

            var ranked = election.Candidates
                .Select(c =>
                {
                    var cnt = voteMap.TryGetValue(c.Id, out var v) ? v : 0;
                    var pct = totalVotes > 0 ? Math.Round((double)cnt * 100.0 / totalVotes, 2) : 0;
                    return new { Candidate = c, Votes = cnt, Pct = pct };
                })
                .OrderByDescending(x => x.Votes)
                .ThenBy(x => x.Candidate.DisplayOrder)
                .ToList();

            int maxVotes = ranked.Any() ? ranked.Max(x => x.Votes) : 0;
            int rank = 1;
            foreach (var item in ranked)
            {
                bool isWinner = election.EffectiveStatus == ElectionStatus.Closed && item.Votes > 0 && item.Votes == maxVotes;
                sb.AppendLine($"\"{rank}\",\"#{item.Candidate.DisplayOrder}\",{CsvEscape(item.Candidate.FullName)},{CsvEscape(item.Candidate.Organization ?? "Độc lập")},\"{item.Votes}\",\"{item.Pct}\",{CsvEscape(isWinner ? "Đắc cử / Dẫn đầu" : "")}");
                rank++;
            }

            var utf8WithBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
            var bytes = utf8WithBom.GetBytes(sb.ToString());
            return File(bytes, "text/csv; charset=utf-8", $"BienBanKiemPhieu_Election_{election.Id}.csv");
        }

        // GET: Elections/PrintReport/5
        // Trang hiển thị Biên bản kiểm phiếu dạng chuẩn để in hoặc lưu PDF
        [HttpGet]
        [AllowAnonymous]
        public async Task<IActionResult> PrintReport(int id)
        {
            await _lifecycleService.SyncStatusesAsync();
            var election = await _context.Elections
                .AsNoTracking()
                .Include(e => e.Candidates)
                .Include(e => e.AllowedVoters)
                .Include(e => e.VoterTurnouts)
                .Include(e => e.AnonymousVotes)
                .Include(e => e.Organizer)
                .FirstOrDefaultAsync(e => e.Id == id);

            if (election == null) return NotFound();

            ApplicationUser? currentUser = null;
            bool isAdmin = User.IsInRole("Admin");
            if (User.Identity != null && User.Identity.IsAuthenticated)
            {
                currentUser = await _userManager.GetUserAsync(User);
            }

            if (!await _lifecycleService.CanUserAccessElectionAsync(election, currentUser, isAdmin)
                || !_lifecycleService.IsPrivateRoomUnlocked(election, currentUser, isAdmin))
            {
                if (currentUser == null) return Challenge();
                return Forbid();
            }

            bool isOwner = currentUser != null && !string.IsNullOrEmpty(election.OrganizerId) && election.OrganizerId == currentUser.Id;
            if (election.EffectiveStatus != ElectionStatus.Closed && !isAdmin && !isOwner)
            {
                TempData["ErrorMessage"] = "Biên bản kiểm phiếu chỉ được xem sau khi kỳ bầu cử kết thúc.";
                return RedirectToAction(nameof(Details), new { id });
            }

            var voteMap = election.AnonymousVotes
                .GroupBy(v => v.CandidateId)
                .ToDictionary(g => g.Key, g => g.Count());
            int totalVotes = election.AnonymousVotes.Count;

            ViewBag.TotalVotes = totalVotes;
            ViewBag.ReportGeneratedAt = VietnamTime.Now;
            ViewBag.Leaderboard = election.Candidates
                .Select(c =>
                {
                    var cnt = voteMap.TryGetValue(c.Id, out var v) ? v : 0;
                    return new CandidateStandingItem
                    {
                        CandidateId = c.Id,
                        FullName = c.FullName,
                        Organization = c.Organization,
                        DisplayOrder = c.DisplayOrder,
                        VoteCount = cnt,
                        Percentage = totalVotes > 0 ? Math.Round((double)cnt * 100.0 / totalVotes, 1) : 0
                    };
                })
                .OrderByDescending(x => x.VoteCount)
                .ThenBy(x => x.DisplayOrder)
                .ToList();

            return View(election);
        }

        // POST: Elections/CompareCandidates
        // API AJAX gọi Gemini AI đối chiếu song song 2 ứng cử viên khác nhau (chống CSRF + giới hạn 20 lượt/phút/IP)
        [HttpPost]
        [AllowAnonymous]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("StrictEndpointPolicy")]
        public async Task<IActionResult> CompareCandidates(int electionId, int firstCandidateId, int secondCandidateId)
        {
            if (firstCandidateId <= 0 || secondCandidateId <= 0 || firstCandidateId == secondCandidateId)
            {
                return BadRequest(new { success = false, message = "Vui lòng chọn đúng 2 ứng cử viên khác nhau để so sánh." });
            }

            var election = await _context.Elections
                .Include(e => e.AllowedVoters)
                .Include(e => e.Candidates)
                .FirstOrDefaultAsync(e => e.Id == electionId);

            if (election == null)
            {
                return NotFound(new { success = false, message = "Không tìm thấy kỳ bầu cử." });
            }

            ApplicationUser? currentUser = null;
            bool isAdmin = User.IsInRole("Admin");
            if (User.Identity != null && User.Identity.IsAuthenticated)
            {
                currentUser = await _userManager.GetUserAsync(User);
            }

            if (!await _lifecycleService.CanUserAccessElectionAsync(election, currentUser, isAdmin)
                || !_lifecycleService.IsPrivateRoomUnlocked(election, currentUser, isAdmin))
            {
                return StatusCode(403, new { success = false, message = "Bạn không có quyền truy cập kỳ bầu cử này hoặc chưa mở khóa phòng phiếu." });
            }

            var first = election.Candidates.FirstOrDefault(c => c.Id == firstCandidateId);
            var second = election.Candidates.FirstOrDefault(c => c.Id == secondCandidateId);
            if (first == null || second == null)
            {
                return NotFound(new { success = false, message = "Không tìm thấy ứng cử viên hợp lệ trong kỳ bầu cử này." });
            }

            var (html, error) = await _aiService.CompareCandidatesAsync(first, second);
            if (!string.IsNullOrEmpty(error) || string.IsNullOrEmpty(html))
            {
                return StatusCode(500, new { success = false, message = error ?? "Không thể đối chiếu hồ sơ bằng AI lúc này." });
            }

            return Json(new { success = true, html });
        }

        public class VoteApiRequest
        {
            public int CandidateId { get; set; }
        }
    }
}

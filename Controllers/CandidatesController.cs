using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using Quanlyvatochucbaucu.Data;
using Quanlyvatochucbaucu.Models;
using Quanlyvatochucbaucu.Models.ViewModels;
using Quanlyvatochucbaucu.Services;

namespace Quanlyvatochucbaucu.Controllers
{
    public class CandidatesController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly IElectionLifecycleService _lifecycleService;
        private readonly IWebHostEnvironment _environment;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly IAiBiographyService _aiService;

        public CandidatesController(
            ApplicationDbContext context,
            IElectionLifecycleService lifecycleService,
            IWebHostEnvironment environment,
            UserManager<ApplicationUser> userManager,
            IAiBiographyService aiService)
        {
            _context = context;
            _lifecycleService = lifecycleService;
            _environment = environment;
            _userManager = userManager;
            _aiService = aiService;
        }

        // GET: Candidates
        // Danh sách ứng cử viên: hỗ trợ lọc theo kỳ bầu cử, tìm kiếm, phân trang và ẩn ứng viên thuộc phòng Private chưa được phép xem
        [AllowAnonymous]
        public async Task<IActionResult> Index(int? electionId, string? searchString, int page = 1)
        {
            await _lifecycleService.SyncStatusesAsync();

            ApplicationUser? currentUser = null;
            bool isAdmin = User.IsInRole("Admin");
            if (User.Identity != null && User.Identity.IsAuthenticated)
            {
                currentUser = await _userManager.GetUserAsync(User);
            }

            var query = _context.Candidates
                .AsNoTracking()
                .Include(c => c.Election)
                    .ThenInclude(e => e!.AllowedVoters)
                .AsQueryable();

            if (electionId.HasValue)
            {
                query = query.Where(c => c.ElectionId == electionId.Value);
            }

            if (!string.IsNullOrWhiteSpace(searchString))
            {
                query = query.Where(c => c.FullName.Contains(searchString)
                    || (c.Organization != null && c.Organization.Contains(searchString))
                    || (c.CampaignMessage != null && c.CampaignMessage.Contains(searchString)));
            }

            var allCandidatesRaw = await query.OrderBy(c => c.ElectionId).ThenBy(c => c.DisplayOrder).ToListAsync();

            // Lọc biệt lập ứng cử viên thuộc các kỳ Private / chưa duyệt hoặc chưa nhập Passcode mở khóa
            var visibleCandidates = new List<Candidate>();
            foreach (var c in allCandidatesRaw)
            {
                if (c.Election != null
                    && await _lifecycleService.CanUserAccessElectionAsync(c.Election, currentUser, isAdmin)
                    && _lifecycleService.IsPrivateRoomUnlocked(c.Election, currentUser, isAdmin))
                {
                    visibleCandidates.Add(c);
                }
            }

            var allElections = await _context.Elections
                .Include(e => e.AllowedVoters)
                .OrderByDescending(e => e.StartDate)
                .ToListAsync();
            var visibleElections = new List<Election>();
            foreach (var e in allElections)
            {
                if (await _lifecycleService.CanUserAccessElectionAsync(e, currentUser, isAdmin)
                    && _lifecycleService.IsPrivateRoomUnlocked(e, currentUser, isAdmin))
                {
                    visibleElections.Add(e);
                }
            }

            ViewData["ElectionList"] = new SelectList(visibleElections, "Id", "Title", electionId);
            ViewData["CurrentElectionId"] = electionId;
            ViewData["CurrentFilter"] = searchString;
            ViewBag.CurrentUserId = currentUser?.Id;

            var paged = PaginatedList<Candidate>.CreateFromList(visibleCandidates, page, pageSize: 9);
            return View(paged);
        }

        // GET: Candidates/Details/5
        // Xem chi tiết hồ sơ ứng cử viên (kiểm tra quyền truy cập phòng Private & đã mở khóa Passcode chưa)
        [AllowAnonymous]
        public async Task<IActionResult> Details(int? id)
        {
            if (id == null)
            {
                return NotFound();
            }

            await _lifecycleService.SyncStatusesAsync();

            var candidate = await _context.Candidates
                .Include(c => c.Election)
                    .ThenInclude(e => e!.AllowedVoters)
                .Include(c => c.Election)
                    .ThenInclude(e => e!.VoterTurnouts)
                .Include(c => c.Election)
                    .ThenInclude(e => e!.AnonymousVotes)
                .FirstOrDefaultAsync(m => m.Id == id);

            if (candidate == null || candidate.Election == null)
            {
                return NotFound();
            }

            ApplicationUser? currentUser = null;
            bool isAdmin = User.IsInRole("Admin");
            if (User.Identity != null && User.Identity.IsAuthenticated)
            {
                currentUser = await _userManager.GetUserAsync(User);
            }

            // Chặn xem trực tiếp ứng viên thuộc phòng Private / chưa duyệt
            if (!await _lifecycleService.CanUserAccessElectionAsync(candidate.Election, currentUser, isAdmin))
            {
                if (currentUser == null) return Challenge();
                return Forbid();
            }

            // Nếu là phòng Private chưa nhập Passcode thì chuyển hướng về trang nhập Passcode
            if (!_lifecycleService.IsPrivateRoomUnlocked(candidate.Election, currentUser, isAdmin))
            {
                return RedirectToAction("UnlockPrivate", "Elections", new { id = candidate.ElectionId });
            }

            ViewBag.CurrentUserId = currentUser?.Id;
            return View(candidate);
        }

        // GET: Candidates/GetNextDisplayOrder
        // API AJAX gợi ý số thứ tự tranh cử tiếp theo (#1, #2...) chưa bị trùng trong một kỳ bầu cử
        [HttpGet]
        [Authorize(Roles = "Organizer")]
        public async Task<IActionResult> GetNextDisplayOrder(int electionId, int? excludeCandidateId = null)
        {
            if (electionId <= 0)
            {
                return Json(new { nextOrder = 1, usedOrders = Array.Empty<int>() });
            }

            var currentUser = await _userManager.GetUserAsync(User);
            if (currentUser == null)
            {
                return Unauthorized();
            }

            var election = await _context.Elections.AsNoTracking().FirstOrDefaultAsync(e => e.Id == electionId);
            if (election == null || election.OrganizerId != currentUser.Id)
            {
                return Forbid();
            }

            var usedOrders = await _context.Candidates
                .Where(c => c.ElectionId == electionId && (!excludeCandidateId.HasValue || c.Id != excludeCandidateId.Value))
                .OrderBy(c => c.DisplayOrder)
                .Select(c => c.DisplayOrder)
                .Distinct()
                .ToListAsync();

            var nextOrder = (usedOrders.Any() ? usedOrders.Max() : 0) + 1;
            return Json(new { nextOrder, usedOrders });
        }

        // GET: Candidates/Create (Chỉ Organizer thêm ứng cử viên cho cuộc bầu cử do mình tạo)
        // Hiển thị form thêm ứng cử viên (chỉ cho kỳ bầu cử thuộc quyền sở hữu Organizer và chưa bị khóa)
        [Authorize(Roles = "Organizer")]
        public async Task<IActionResult> Create(int? electionId)
        {
            await _lifecycleService.SyncStatusesAsync();
            var currentUser = await _userManager.GetUserAsync(User);
            if (currentUser == null) return Challenge();

            if (electionId.HasValue)
            {
                var target = await _context.Elections.FindAsync(electionId.Value);
                if (target == null || target.OrganizerId != currentUser.Id)
                {
                    return Forbid();
                }

                var (isLocked, reason) = await _lifecycleService.CheckCandidateLockAsync(electionId.Value);
                if (isLocked)
                {
                    TempData["ErrorMessage"] = reason;
                    return RedirectToAction("Details", "Elections", new { id = electionId.Value });
                }
            }

            var unlockedElections = await GetUnlockedElectionsForOrganizerAsync(currentUser.Id);
            ViewData["ElectionId"] = new SelectList(unlockedElections, "Id", "Title", electionId);
            ViewBag.HasUnlockedElections = unlockedElections.Any();

            int nextOrder = 1;
            int targetElectionId = electionId ?? unlockedElections.FirstOrDefault()?.Id ?? 0;
            if (targetElectionId > 0)
            {
                var maxOrder = await _context.Candidates
                    .Where(c => c.ElectionId == targetElectionId)
                    .MaxAsync(c => (int?)c.DisplayOrder);
                nextOrder = (maxOrder ?? 0) + 1;
            }

            var candidate = new Candidate
            {
                ElectionId = electionId ?? 0,
                DisplayOrder = nextOrder
            };
            return View(candidate);
        }

        // POST: Candidates/ExtractAndSummarizeAi
        // API AJAX đọc nội dung file PDF hồ sơ (tối đa 10MB) rồi gọi Gemini AI tạo bản tóm tắt 3 gạch đầu dòng trung lập
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Organizer")]
        public async Task<IActionResult> ExtractAndSummarizeAi(
            IFormFile? pdfFile,
            string? fullName,
            string? organization,
            string? rawBiography,
            string? campaignMessage)
        {
            string biographyText = rawBiography?.Trim() ?? string.Empty;
            string? extractedText = null;

            if (pdfFile != null && pdfFile.Length > 0)
            {
                const long maxPdfBytes = 10 * 1024 * 1024;
                if (pdfFile.Length > maxPdfBytes)
                {
                    return Json(new { success = false, message = "Dung lượng file PDF tối đa là 10MB." });
                }

                var ext = Path.GetExtension(pdfFile.FileName).ToLowerInvariant();
                if (ext != ".pdf")
                {
                    return Json(new { success = false, message = "Vui lòng chọn tệp có định dạng .pdf." });
                }

                await using var stream = pdfFile.OpenReadStream();
                var (pdfText, pdfErr) = _aiService.ExtractTextFromPdf(stream);
                if (!string.IsNullOrEmpty(pdfErr) || string.IsNullOrWhiteSpace(pdfText))
                {
                    return Json(new { success = false, message = pdfErr ?? "Không đọc được nội dung từ file PDF." });
                }

                extractedText = pdfText;
                biographyText = pdfText;
            }

            var (summary, aiErr) = await _aiService.SummarizeBiographyAsync(
                fullName ?? string.Empty,
                organization,
                biographyText,
                campaignMessage);

            if (!string.IsNullOrEmpty(aiErr))
            {
                return Json(new
                {
                    success = false,
                    message = aiErr,
                    extractedBiography = extractedText
                });
            }

            return Json(new
            {
                success = true,
                extractedBiography = extractedText,
                aiSummary = summary
            });
        }

        // POST: Candidates/Create
        // Lưu ứng cử viên mới: kiểm tra quyền sở hữu, khóa cứng vòng đời, trùng số thứ tự và an toàn ảnh đại diện
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Organizer")]
        public async Task<IActionResult> Create(
            [Bind("ElectionId,FullName,Organization,Biography,AiSummary,CampaignMessage,AvatarUrl,DisplayOrder")] Candidate candidate,
            IFormFile? AvatarFile)
        {
            var currentUser = await _userManager.GetUserAsync(User);
            if (currentUser == null) return Challenge();

            if (candidate.ElectionId > 0)
            {
                var election = await _context.Elections.FindAsync(candidate.ElectionId);
                if (election == null || election.OrganizerId != currentUser.Id)
                {
                    return Forbid();
                }

                var (isLocked, reason) = await _lifecycleService.CheckCandidateLockAsync(candidate.ElectionId);
                if (isLocked)
                {
                    ModelState.AddModelError("ElectionId", reason);
                    TempData["ErrorMessage"] = reason;
                }
                else
                {
                    await ValidateUniqueDisplayOrderAsync(candidate);
                }
            }

            // Xử lý tải ảnh chân dung lên server (kiểm tra magic bytes) hoặc kiểm tra URL ảnh an toàn
            if (AvatarFile != null && AvatarFile.Length > 0)
            {
                var (uploadedUrl, uploadError) = await SaveAvatarFileAsync(AvatarFile);
                if (!string.IsNullOrEmpty(uploadError))
                {
                    ModelState.AddModelError("AvatarUrl", uploadError);
                }
                else
                {
                    candidate.AvatarUrl = uploadedUrl;
                }
            }
            else if (!IsSafeAvatarUrl(candidate.AvatarUrl))
            {
                ModelState.AddModelError("AvatarUrl", "Đường dẫn ảnh đại diện chỉ chấp nhận URL http://, https:// hoặc đường dẫn nội bộ hợp lệ.");
            }

            if (ModelState.IsValid)
            {
                candidate.CreatedAt = DateTime.UtcNow;
                if (!string.IsNullOrWhiteSpace(candidate.AiSummary))
                {
                    candidate.AiSummaryUpdatedAt = DateTime.UtcNow;
                }
                _context.Add(candidate);
                await _context.SaveChangesAsync();
                TempData["SuccessMessage"] = $"Thêm ứng cử viên \"{candidate.FullName}\" thành công!";
                return RedirectToAction("Details", "Elections", new { id = candidate.ElectionId });
            }

            var unlockedElections = await GetUnlockedElectionsForOrganizerAsync(currentUser.Id);
            ViewData["ElectionId"] = new SelectList(unlockedElections, "Id", "Title", candidate.ElectionId);
            ViewBag.HasUnlockedElections = unlockedElections.Any();
            return View(candidate);
        }

        // GET: Candidates/Edit/5
        // Hiển thị form chỉnh sửa thông tin ứng cử viên (chặn nếu kỳ bầu cử đã gửi duyệt/đang mở/đóng/có phiếu)
        [Authorize(Roles = "Organizer")]
        public async Task<IActionResult> Edit(int? id)
        {
            if (id == null) return NotFound();

            var currentUser = await _userManager.GetUserAsync(User);
            if (currentUser == null) return Challenge();

            var candidate = await _context.Candidates
                .Include(c => c.Election)
                .FirstOrDefaultAsync(c => c.Id == id);
            if (candidate == null || candidate.Election == null) return NotFound();

            if (candidate.Election.OrganizerId != currentUser.Id)
            {
                return Forbid();
            }

            var (isLocked, reason) = await _lifecycleService.CheckCandidateLockAsync(candidate.ElectionId);
            if (isLocked)
            {
                TempData["ErrorMessage"] = reason;
                return RedirectToAction(nameof(Details), new { id = candidate.Id });
            }

            var unlockedElections = await GetUnlockedElectionsForOrganizerAsync(currentUser.Id);
            ViewData["ElectionId"] = new SelectList(unlockedElections, "Id", "Title", candidate.ElectionId);
            return View(candidate);
        }

        // POST: Candidates/Edit/5
        // Lưu thay đổi ứng cử viên: kiểm tra khóa cứng ở cả kỳ bầu cử cũ và kỳ mới (nếu đổi kỳ)
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Organizer")]
        public async Task<IActionResult> Edit(
            int id,
            [Bind("Id,ElectionId,FullName,Organization,Biography,AiSummary,CampaignMessage,AvatarUrl,DisplayOrder")] Candidate candidate,
            IFormFile? AvatarFile)
        {
            if (id != candidate.Id) return NotFound();

            var currentUser = await _userManager.GetUserAsync(User);
            if (currentUser == null) return Challenge();

            var existingCandidate = await _context.Candidates
                .Include(c => c.Election)
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == id);
            if (existingCandidate == null || existingCandidate.Election == null) return NotFound();

            if (existingCandidate.Election.OrganizerId != currentUser.Id)
            {
                return Forbid();
            }

            var (originalLocked, originalReason) = await _lifecycleService.CheckCandidateLockAsync(existingCandidate.ElectionId);
            if (originalLocked)
            {
                TempData["ErrorMessage"] = originalReason;
                return RedirectToAction(nameof(Details), new { id = candidate.Id });
            }

            if (candidate.ElectionId != existingCandidate.ElectionId)
            {
                var targetElection = await _context.Elections.FindAsync(candidate.ElectionId);
                if (targetElection == null || targetElection.OrganizerId != currentUser.Id)
                {
                    return Forbid();
                }

                var (targetLocked, targetReason) = await _lifecycleService.CheckCandidateLockAsync(candidate.ElectionId);
                if (targetLocked)
                {
                    ModelState.AddModelError("ElectionId", targetReason);
                    TempData["ErrorMessage"] = targetReason;
                }
            }

            if (candidate.ElectionId > 0)
            {
                await ValidateUniqueDisplayOrderAsync(candidate, excludeCandidateId: id);
            }

            // Xử lý tải ảnh chân dung lên server (kiểm tra magic bytes) hoặc kiểm tra URL ảnh an toàn
            if (AvatarFile != null && AvatarFile.Length > 0)
            {
                var (uploadedUrl, uploadError) = await SaveAvatarFileAsync(AvatarFile);
                if (!string.IsNullOrEmpty(uploadError))
                {
                    ModelState.AddModelError("AvatarUrl", uploadError);
                }
                else
                {
                    candidate.AvatarUrl = uploadedUrl;
                }
            }
            else if (!IsSafeAvatarUrl(candidate.AvatarUrl))
            {
                ModelState.AddModelError("AvatarUrl", "Đường dẫn ảnh đại diện chỉ chấp nhận URL http://, https:// hoặc đường dẫn nội bộ hợp lệ.");
            }

            if (ModelState.IsValid)
            {
                try
                {
                    candidate.CreatedAt = existingCandidate.CreatedAt;
                    if (!string.IsNullOrWhiteSpace(candidate.AiSummary))
                    {
                        candidate.AiSummaryUpdatedAt = candidate.AiSummary != existingCandidate.AiSummary
                            ? DateTime.UtcNow
                            : existingCandidate.AiSummaryUpdatedAt ?? DateTime.UtcNow;
                    }
                    else
                    {
                        candidate.AiSummaryUpdatedAt = null;
                    }
                    _context.Update(candidate);
                    await _context.SaveChangesAsync();
                    TempData["SuccessMessage"] = $"Cập nhật ứng cử viên \"{candidate.FullName}\" thành công!";
                }
                catch (DbUpdateConcurrencyException)
                {
                    if (!CandidateExists(candidate.Id)) return NotFound();
                    throw;
                }
                return RedirectToAction("Details", "Elections", new { id = candidate.ElectionId });
            }

            var unlockedElections = await GetUnlockedElectionsForOrganizerAsync(currentUser.Id);
            ViewData["ElectionId"] = new SelectList(unlockedElections, "Id", "Title", candidate.ElectionId);
            return View(candidate);
        }

        // GET: Candidates/Delete/5
        // Hiển thị trang xác nhận xóa ứng cử viên (chỉ khi Organizer sở hữu và kỳ chưa bị khóa)
        [Authorize(Roles = "Organizer")]
        public async Task<IActionResult> Delete(int? id)
        {
            if (id == null) return NotFound();

            var currentUser = await _userManager.GetUserAsync(User);
            if (currentUser == null) return Challenge();

            var candidate = await _context.Candidates
                .Include(c => c.Election)
                .FirstOrDefaultAsync(m => m.Id == id);
            if (candidate == null || candidate.Election == null) return NotFound();

            if (candidate.Election.OrganizerId != currentUser.Id)
            {
                return Forbid();
            }

            var (isLocked, reason) = await _lifecycleService.CheckCandidateLockAsync(candidate.ElectionId);
            if (isLocked)
            {
                TempData["ErrorMessage"] = reason;
                return RedirectToAction(nameof(Details), new { id = candidate.Id });
            }

            return View(candidate);
        }

        // POST: Candidates/Delete/5
        // Thực hiện xóa ứng cử viên khỏi CSDL sau khi xác nhận lại quyền và trạng thái khóa
        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Organizer")]
        public async Task<IActionResult> DeleteConfirmed(int id)
        {
            var currentUser = await _userManager.GetUserAsync(User);
            if (currentUser == null) return Challenge();

            var candidate = await _context.Candidates
                .Include(c => c.Election)
                .FirstOrDefaultAsync(c => c.Id == id);
            if (candidate == null || candidate.Election == null)
            {
                return RedirectToAction(nameof(Index));
            }

            if (candidate.Election.OrganizerId != currentUser.Id)
            {
                return Forbid();
            }

            var (isLocked, reason) = await _lifecycleService.CheckCandidateLockAsync(candidate.ElectionId);
            if (isLocked)
            {
                TempData["ErrorMessage"] = reason;
                return RedirectToAction(nameof(Details), new { id = candidate.Id });
            }

            var electionId = candidate.ElectionId;
            _context.Candidates.Remove(candidate);
            await _context.SaveChangesAsync();
            TempData["SuccessMessage"] = $"Đã xóa ứng cử viên \"{candidate.FullName}\" thành công!";

            return RedirectToAction("Details", "Elections", new { id = electionId });
        }

        // Lấy danh sách các kỳ bầu cử do Organizer này tạo mà chưa bị khóa chỉnh sửa ứng viên
        private async Task<List<Election>> GetUnlockedElectionsForOrganizerAsync(string organizerId)
        {
            var elections = await _context.Elections
                .Include(e => e.VoterTurnouts)
                .Include(e => e.AnonymousVotes)
                .Where(e => e.OrganizerId == organizerId)
                .OrderByDescending(e => e.StartDate)
                .ToListAsync();

            return elections.Where(e => !e.IsCandidateLocked).ToList();
        }

        // Lưu file ảnh ứng viên vào wwwroot/uploads/candidates (tối đa 5MB, kiểm tra phần mở rộng + chữ ký file thật)
        private async Task<(string? FileUrl, string? Error)> SaveAvatarFileAsync(IFormFile file)
        {
            const long maxBytes = 5 * 1024 * 1024;
            if (file.Length > maxBytes)
            {
                return (null, "Dung lượng ảnh không được vượt quá 5MB.");
            }

            var allowedExtensions = new[] { ".jpg", ".jpeg", ".png", ".gif", ".webp" };
            var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (string.IsNullOrEmpty(ext) || !allowedExtensions.Contains(ext))
            {
                return (null, "Chỉ chấp nhận tệp ảnh định dạng JPG, JPEG, PNG, GIF hoặc WEBP.");
            }

            await using var readStream = file.OpenReadStream();
            var header = new byte[12];
            var bytesRead = await readStream.ReadAsync(header.AsMemory(0, header.Length));
            if (!HasValidImageSignature(header, bytesRead))
            {
                return (null, "Nội dung tệp tải lên không phải định dạng ảnh hợp lệ.");
            }
            readStream.Position = 0;

            var uploadFolder = Path.Combine(_environment.WebRootPath, "uploads", "candidates");
            Directory.CreateDirectory(uploadFolder);

            var uniqueFileName = $"{Guid.NewGuid():N}{ext}";
            var filePath = Path.Combine(uploadFolder, uniqueFileName);

            await using var stream = new FileStream(filePath, FileMode.Create);
            await readStream.CopyToAsync(stream);

            return ($"/uploads/candidates/{uniqueFileName}", null);
        }

        // Kiểm tra URL ảnh đại diện chỉ cho phép đường dẫn nội bộ hợp lệ hoặc http/https (chống javascript: URL / XSS)
        public static bool IsSafeAvatarUrl(string? url)
        {
            if (string.IsNullOrWhiteSpace(url)) return true;
            var trimmed = url.Trim();
            if (trimmed.StartsWith('/') && !trimmed.StartsWith("//"))
            {
                return !trimmed.Contains('<') && !trimmed.Contains('>') && !trimmed.Contains('"');
            }
            return Uri.TryCreate(trimmed, UriKind.Absolute, out var parsed)
                   && (parsed.Scheme == Uri.UriSchemeHttp || parsed.Scheme == Uri.UriSchemeHttps);
        }

        // Kiểm tra 4-12 byte đầu (Magic Bytes) để đảm bảo tệp tải lên thực sự là ảnh JPEG/PNG/GIF/WEBP
        public static bool HasValidImageSignature(byte[] header, int length)
        {
            if (length < 4) return false;
            // JPEG: FF D8 FF
            if (header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF) return true;
            // PNG: 89 50 4E 47
            if (header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47) return true;
            // GIF: GIF8
            if (header[0] == 0x47 && header[1] == 0x49 && header[2] == 0x46 && header[3] == 0x38) return true;
            // WEBP: RIFF....WEBP
            if (length >= 12 && header[0] == 0x52 && header[1] == 0x49 && header[2] == 0x46 && header[3] == 0x46
                && header[8] == 0x57 && header[9] == 0x45 && header[10] == 0x42 && header[11] == 0x50) return true;
            return false;
        }

        // Kiểm tra không cho 2 ứng cử viên dùng chung số thứ tự tranh cử (#) trong cùng một kỳ bầu cử
        private async Task ValidateUniqueDisplayOrderAsync(Candidate candidate, int? excludeCandidateId = null)
        {
            var duplicateCandidate = await _context.Candidates
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.ElectionId == candidate.ElectionId
                    && c.DisplayOrder == candidate.DisplayOrder
                    && (!excludeCandidateId.HasValue || c.Id != excludeCandidateId.Value));

            if (duplicateCandidate != null)
            {
                var maxOrder = await _context.Candidates
                    .Where(c => c.ElectionId == candidate.ElectionId)
                    .MaxAsync(c => (int?)c.DisplayOrder) ?? 0;

                ModelState.AddModelError(
                    nameof(Candidate.DisplayOrder),
                    $"Số thứ tự #{candidate.DisplayOrder} đã có ứng cử viên \"{duplicateCandidate.FullName}\" sử dụng trong kỳ này. Gợi ý số tiếp theo: #{maxOrder + 1}.");
            }
        }

        private bool CandidateExists(int id)
        {
            return _context.Candidates.Any(e => e.Id == id);
        }
    }
}

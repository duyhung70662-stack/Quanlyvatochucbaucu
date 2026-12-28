using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Quanlyvatochucbaucu.Data;
using Quanlyvatochucbaucu.Models;

namespace Quanlyvatochucbaucu.Services
{
    public interface IElectionLifecycleService
    {
        Task SyncStatusesAsync();
        Task<(bool IsLocked, string Reason)> CheckCandidateLockAsync(int electionId);
        Task<(bool CanVote, string Reason, Election? Election)> ValidateVotingEligibilityAsync(int electionId, string userId);
        bool IsUserInvitedToPrivateElection(Election election, ApplicationUser user);
        Task<bool> CanUserAccessElectionAsync(Election election, ApplicationUser? user, bool isAdmin);
        bool IsPrivateRoomUnlocked(Election election, ApplicationUser? user, bool isAdmin);
        void MarkPrivateRoomUnlocked(int electionId, string userId);
    }

    public class ElectionLifecycleService : IElectionLifecycleService
    {
        private readonly ApplicationDbContext _context;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly IHttpContextAccessor _httpContextAccessor;

        public ElectionLifecycleService(
            ApplicationDbContext context,
            UserManager<ApplicationUser> userManager,
            IHttpContextAccessor httpContextAccessor)
        {
            _context = context;
            _userManager = userManager;
            _httpContextAccessor = httpContextAccessor;
        }

        /// <summary>
        /// Đồng bộ hóa trạng thái vòng đời các kỳ bầu cử đã được Admin duyệt (Approved) theo ngày giờ hệ thống:
        /// Chưa bắt đầu (Draft) -> Đang diễn ra (Active) -> Kết thúc (Closed).
        /// </summary>
        public async Task SyncStatusesAsync()
        {
            // Lấy giờ Việt Nam hiện tại và tìm các kỳ chưa đóng hoặc vẫn chưa hết hạn
            var now = VietnamTime.Now;
            var elections = await _context.Elections
                .Where(e => e.Status != ElectionStatus.Closed || e.EndDate > now)
                .ToListAsync();

            // Tính lại trạng thái thực tế (Draft/Active/Closed) cho từng kỳ và lưu nếu có thay đổi
            bool hasChanges = false;
            foreach (var election in elections)
            {
                var targetStatus = election.ComputeLifecycleStatus(now);
                if (election.Status != targetStatus)
                {
                    election.Status = targetStatus;
                    hasChanges = true;
                }
            }

            if (hasChanges)
            {
                await _context.SaveChangesAsync();
            }
        }

        /// <summary>
        /// Kiểm tra luật chặn cứng: Khóa toàn bộ quyền Sửa/Xóa (và Thêm mới) ứng viên
        /// khi kỳ bầu cử đang Chờ duyệt, Đã duyệt, Đang diễn ra, Đã kết thúc hoặc đã có phiếu bầu.
        /// </summary>
        public async Task<(bool IsLocked, string Reason)> CheckCandidateLockAsync(int electionId)
        {
            // Bước 1: Đồng bộ lại trạng thái kỳ bầu cử trước khi kiểm tra khóa ứng viên
            await SyncStatusesAsync();

            var election = await _context.Elections.FindAsync(electionId);
            if (election == null)
            {
                return (true, "Không tìm thấy kỳ bầu cử tương ứng.");
            }

            // Bước 2: Chặn chỉnh sửa ứng viên nếu kỳ bầu cử đang chờ Admin duyệt hoặc đã được duyệt
            if (election.ApprovalStatus == ElectionApprovalStatus.PendingApproval)
            {
                return (true, $"Kỳ bầu cử \"{election.Title}\" đang chờ Admin phê duyệt. Đã khóa chỉnh sửa để đảm bảo tính minh bạch.");
            }

            if (election.ApprovalStatus == ElectionApprovalStatus.Approved)
            {
                return (true, $"Kỳ bầu cử \"{election.Title}\" đã được Admin phê duyệt. Không thể thay đổi danh sách ứng cử viên.");
            }

            // Bước 3: Chặn chỉnh sửa ứng viên khi kỳ bầu cử đang mở bỏ phiếu hoặc đã đóng
            var effectiveStatus = election.ComputeLifecycleStatus();
            if (effectiveStatus == ElectionStatus.Active)
            {
                return (true, $"Kỳ bầu cử \"{election.Title}\" đang diễn ra (Active). Hệ thống đã khóa quyền thay đổi ứng cử viên.");
            }

            if (effectiveStatus == ElectionStatus.Closed)
            {
                return (true, $"Kỳ bầu cử \"{election.Title}\" đã kết thúc (Closed). Không thể chỉnh sửa hoặc xóa ứng cử viên.");
            }

            // Bước 4: Chặn chỉnh sửa ứng viên nếu đã phát sinh bất kỳ lượt điểm danh hoặc lá phiếu ẩn danh nào
            var hasVotes = await _context.VoterTurnouts.AnyAsync(vt => vt.ElectionId == electionId)
                           || await _context.AnonymousVotes.AnyAsync(v => v.ElectionId == electionId);
            if (hasVotes)
            {
                return (true, $"Kỳ bầu cử \"{election.Title}\" đã phát sinh phiếu bầu. Không thể chỉnh sửa hoặc xóa ứng cử viên.");
            }

            return (false, string.Empty);
        }

        /// <summary>
        /// Kiểm tra người dùng có nằm trong danh sách cử tri được mời của cuộc bầu cử Private không (khớp theo Email hoặc CitizenId).
        /// </summary>
        public bool IsUserInvitedToPrivateElection(Election election, ApplicationUser user)
        {
            // Bầu cử công khai -> ai cũng hợp lệ về mặt danh sách mời
            if (!election.IsPrivate)
            {
                return true;
            }

            if (election.AllowedVoters == null || !election.AllowedVoters.Any())
            {
                return false;
            }

            // Chuẩn hóa Email và CCCD sang chữ in hoa để đối chiếu với bảng ElectionAllowedVoters
            var emailNorm = (user.Email ?? string.Empty).Trim().ToUpperInvariant();
            var citizenNorm = (user.CitizenId ?? string.Empty).Trim().ToUpperInvariant();

            return election.AllowedVoters.Any(av =>
                (!string.IsNullOrEmpty(emailNorm) && av.Identifier == emailNorm) ||
                (!string.IsNullOrEmpty(citizenNorm) && av.Identifier == citizenNorm));
        }

        /// <summary>
        /// Kiểm tra quyền nhìn thấy / truy cập cuộc bầu cử (biệt lập hoàn toàn phòng phiếu Private).
        /// </summary>
        public Task<bool> CanUserAccessElectionAsync(Election election, ApplicationUser? user, bool isAdmin)
        {
            if (isAdmin)
            {
                return Task.FromResult(true);
            }

            if (user != null && !string.IsNullOrEmpty(election.OrganizerId) && election.OrganizerId == user.Id)
            {
                return Task.FromResult(true);
            }

            // Các cuộc bầu cử chưa được Admin phê duyệt -> Chỉ Admin & chính Organizer tạo ra mới thấy
            if (election.ApprovalStatus != ElectionApprovalStatus.Approved)
            {
                return Task.FromResult(false);
            }

            if (!election.IsPrivate)
            {
                return Task.FromResult(true);
            }

            // Cuộc bầu cử Private: Bắt buộc phải đăng nhập VÀ nằm trong danh sách được mời
            if (user == null)
            {
                return Task.FromResult(false);
            }

            return Task.FromResult(IsUserInvitedToPrivateElection(election, user));
        }

        // Sinh khóa Session riêng cho từng cặp (kỳ bầu cử Private, người dùng)
        private static string GetUnlockSessionKey(int electionId, string userId)
            => $"UnlockedPrivateElection_{electionId}_{userId}";

        // Kiểm tra phòng phiếu Private đã được mở khóa bằng Mật khẩu phòng phiếu (Passcode) trong Session chưa
        public bool IsPrivateRoomUnlocked(Election election, ApplicationUser? user, bool isAdmin)
        {
            // Kỳ bầu cử công khai hoặc không đặt Passcode thì cho phép vào thẳng
            if (!election.IsPrivate || string.IsNullOrEmpty(election.RoomPasscode))
            {
                return true;
            }

            // Admin và chính Organizer tạo ra kỳ bầu cử được miễn nhập Passcode để quản lý/kiểm duyệt
            if (isAdmin || (user != null && !string.IsNullOrEmpty(election.OrganizerId) && election.OrganizerId == user.Id))
            {
                return true;
            }

            if (user == null)
            {
                return false;
            }

            // Cử tri phải có cờ "1" trong Session (chỉ được ghi sau khi nhập đúng Passcode)
            var session = _httpContextAccessor.HttpContext?.Session;
            return session?.GetString(GetUnlockSessionKey(election.Id, user.Id)) == "1";
        }

        // Lưu trạng thái đã mở khóa phòng phiếu Private vào Session hiện tại của cử tri
        public void MarkPrivateRoomUnlocked(int electionId, string userId)
        {
            var session = _httpContextAccessor.HttpContext?.Session;
            session?.SetString(GetUnlockSessionKey(electionId, userId), "1");
        }

        /// <summary>
        /// Kiểm tra tính hợp lệ bỏ phiếu ở tầng Backend (khóa ngay khi hết giờ / chưa duyệt / không thuộc danh sách Private / đã bầu).
        /// </summary>
        public async Task<(bool CanVote, string Reason, Election? Election)> ValidateVotingEligibilityAsync(int electionId, string userId)
        {
            // Bước 1: Đồng bộ lại trạng thái vòng đời và tải thông tin kỳ bầu cử + danh sách được mời
            await SyncStatusesAsync();

            var election = await _context.Elections
                .Include(e => e.AllowedVoters)
                .FirstOrDefaultAsync(e => e.Id == electionId);

            if (election == null)
            {
                return (false, "Kỳ bầu cử không tồn tại.", null);
            }

            // Bước 2: Chỉ cho phép bỏ phiếu khi kỳ bầu cử đã được Admin phê duyệt (Approved)
            if (election.ApprovalStatus != ElectionApprovalStatus.Approved)
            {
                return (false, "Cuộc bầu cử này chưa được Quản trị viên phê duyệt.", election);
            }

            // Bước 3: Kiểm tra tài khoản cử tri còn hoạt động (không bị khóa)
            var user = await _context.Users.FindAsync(userId);
            if (user == null || !user.IsActive)
            {
                return (false, "Tài khoản cử tri của bạn đang bị khóa hoặc không hợp lệ.", election);
            }

            bool isAdmin = await _userManager.IsInRoleAsync(user, "Admin");

            // Bước 4: Kiểm tra quyền tham gia theo loại hình bầu cử (Private vs Công khai)
            if (election.IsPrivate)
            {
                // Phòng phiếu Private: Bất kỳ ai (kể cả Organizer/Admin) chỉ được bầu nếu có tên trong danh sách được mời
                if (!IsUserInvitedToPrivateElection(election, user))
                {
                    return (false, "Đây là cuộc bầu cử nội bộ (Private). Bạn không nằm trong danh sách cử tri được phép tham gia.", election);
                }

                // Kiểm tra đã nhập Mật khẩu Phòng phiếu (Passcode) hay chưa (nhất quán với IsPrivateRoomUnlocked để tránh kẹt Admin/Owner)
                if (!IsPrivateRoomUnlocked(election, user, isAdmin))
                {
                    return (false, "Vui lòng nhập đúng Mật khẩu Phòng phiếu (Passcode) để mở khóa trước khi bỏ phiếu.", election);
                }
            }
            else
            {
                // Cuộc bầu cử công khai: Admin & Organizer thuần không tham gia bỏ phiếu
                if (isAdmin || !await _userManager.IsInRoleAsync(user, "Voter"))
                {
                    return (false, "Tài khoản Quản trị / Tổ chức chỉ có quyền điều hành & giám sát, không tham gia bỏ phiếu công khai.", election);
                }
            }

            // Bước 5: Tài khoản cử tri bắt buộc phải được Admin xác minh danh tính (CCCD)
            if (!user.IsVerified)
            {
                return (false, "Tài khoản của bạn đang ở trạng thái CHỜ DUYỆT. Vui lòng đợi Quản trị viên xác minh danh tính trước khi bỏ phiếu.", election);
            }

            // Bước 6: Kiểm tra khung giờ mở/đóng và trạng thái tạm dừng theo giờ Việt Nam
            var now = VietnamTime.Now;
            var effectiveStatus = election.ComputeLifecycleStatus(now);

            if (now < election.StartDate || effectiveStatus == ElectionStatus.Draft)
            {
                return (false, $"Kỳ bầu cử chưa bắt đầu (mở vào lúc {election.StartDate:dd/MM/yyyy HH:mm}).", election);
            }

            if (now >= election.EndDate || effectiveStatus == ElectionStatus.Closed)
            {
                return (false, "Đã hết thời gian bỏ phiếu! Chức năng bỏ phiếu đã được khóa tự động.", election);
            }

            if (effectiveStatus == ElectionStatus.Paused)
            {
                return (false, "Kỳ bầu cử hiện đang tạm dừng bởi Ban Quản trị.", election);
            }

            // Bước 7: Chống bỏ phiếu trùng (mỗi cử tri chỉ có tối đa 1 bản ghi VoterTurnout trong 1 kỳ)
            var alreadyVoted = await _context.VoterTurnouts.AnyAsync(vt => vt.ElectionId == electionId && vt.UserId == userId);
            if (alreadyVoted)
            {
                return (false, "Bạn đã thực hiện quyền bỏ phiếu cho kỳ bầu cử này rồi.", election);
            }

            return (true, string.Empty, election);
        }
    }

    /// <summary>
    /// Background service định kỳ đồng bộ trạng thái vòng đời cuộc bầu cử theo thời gian thực.
    /// </summary>
    public class ElectionLifecycleBackgroundService : BackgroundService
    {
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<ElectionLifecycleBackgroundService> _logger;

        public ElectionLifecycleBackgroundService(
            IServiceScopeFactory scopeFactory,
            ILogger<ElectionLifecycleBackgroundService> logger)
        {
            _scopeFactory = scopeFactory;
            _logger = logger;
        }

        // Vòng lặp chạy ngầm suốt thời gian web hoạt động: cứ 15 giây đồng bộ trạng thái bầu cử 1 lần
        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    using var scope = _scopeFactory.CreateScope();
                    var lifecycleService = scope.ServiceProvider.GetRequiredService<IElectionLifecycleService>();
                    await lifecycleService.SyncStatusesAsync();
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Lỗi khi đồng bộ tự động vòng đời kỳ bầu cử.");
                }

                await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);
            }
        }
    }
}

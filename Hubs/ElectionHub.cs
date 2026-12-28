using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Quanlyvatochucbaucu.Data;
using Quanlyvatochucbaucu.Models;
using Quanlyvatochucbaucu.Services;

namespace Quanlyvatochucbaucu.Hubs
{
    // Hub SignalR quản lý kênh nhận cập nhật số phiếu & trạng thái bầu cử theo thời gian thực (Realtime)
    public class ElectionHub : Hub
    {
        private readonly ApplicationDbContext _context;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly IElectionLifecycleService _lifecycleService;

        public ElectionHub(
            ApplicationDbContext context,
            UserManager<ApplicationUser> userManager,
            IElectionLifecycleService lifecycleService)
        {
            _context = context;
            _userManager = userManager;
            _lifecycleService = lifecycleService;
        }

        // Cho phép trình duyệt tham gia nhóm nhận cập nhật realtime của một kỳ bầu cử cụ thể
        public async Task JoinElectionGroup(int electionId)
        {
            // Lấy thông tin kỳ bầu cử kèm danh sách cử tri được mời (nếu là phòng Private)
            var election = await _context.Elections
                .AsNoTracking()
                .Include(e => e.AllowedVoters)
                .FirstOrDefaultAsync(e => e.Id == electionId);

            if (election == null)
            {
                return;
            }

            // Xác định người dùng hiện tại và kiểm tra có phải Admin hay không
            ApplicationUser? currentUser = null;
            var principal = Context.User;
            bool isAdmin = principal?.IsInRole("Admin") ?? false;
            if (principal?.Identity != null && principal.Identity.IsAuthenticated)
            {
                currentUser = await _userManager.GetUserAsync(principal);
            }

            // Chặn nghe lén realtime: phải có quyền truy cập kỳ bầu cử VÀ đã mở khóa Passcode (nếu Private)
            if (!await _lifecycleService.CanUserAccessElectionAsync(election, currentUser, isAdmin)
                || !_lifecycleService.IsPrivateRoomUnlocked(election, currentUser, isAdmin))
            {
                return;
            }

            // Đưa kết nối vào nhóm "election-{id}" để nhận dữ liệu phát sóng khi có phiếu mới
            await Groups.AddToGroupAsync(Context.ConnectionId, $"election-{electionId}");
        }

        // Gỡ kết nối khỏi nhóm nhận cập nhật realtime khi rời trang chi tiết bầu cử
        public async Task LeaveElectionGroup(int electionId)
        {
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"election-{electionId}");
        }
    }
}

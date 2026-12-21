using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Quanlyvatochucbaucu.Data;
using Quanlyvatochucbaucu.Models;
using Quanlyvatochucbaucu.Services;

namespace Quanlyvatochucbaucu.Hubs
{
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

        public async Task JoinElectionGroup(int electionId)
        {
            var election = await _context.Elections
                .AsNoTracking()
                .Include(e => e.AllowedVoters)
                .FirstOrDefaultAsync(e => e.Id == electionId);

            if (election == null)
            {
                return;
            }

            ApplicationUser? currentUser = null;
            var principal = Context.User;
            bool isAdmin = principal?.IsInRole("Admin") ?? false;
            if (principal?.Identity != null && principal.Identity.IsAuthenticated)
            {
                currentUser = await _userManager.GetUserAsync(principal);
            }

            if (!await _lifecycleService.CanUserAccessElectionAsync(election, currentUser, isAdmin)
                || !_lifecycleService.IsPrivateRoomUnlocked(election, currentUser, isAdmin))
            {
                return;
            }

            await Groups.AddToGroupAsync(Context.ConnectionId, $"election-{electionId}");
        }

        public async Task LeaveElectionGroup(int electionId)
        {
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"election-{electionId}");
        }
    }
}

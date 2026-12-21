using Quanlyvatochucbaucu.Models;

namespace Quanlyvatochucbaucu.Models.ViewModels
{
    public class DashboardViewModel
    {
        public int TotalElections { get; set; }
        public int ActiveElectionsCount { get; set; }
        public int TotalCandidates { get; set; }
        public int TotalVoterTurnout { get; set; }
        public List<Election> ActiveElections { get; set; } = new();
        public List<Election> UpcomingElections { get; set; } = new();

        // Thông báo nhắc nhở các kỳ bầu cử đang diễn ra / sắp hết hạn mà cử tri chưa bỏ phiếu
        public List<ElectionReminderItem> UnvotedActiveReminders { get; set; } = new();
        public bool IsCurrentUserVerified { get; set; }
        public bool IsCurrentUserActive { get; set; } = true;

        // Kỳ bầu cử nổi bật & Bảng xếp hạng Real-time (Top ứng cử viên nhiều phiếu nhất)
        public Election? FeaturedElection { get; set; }
        public List<CandidateStandingItem> FeaturedLeaderboard { get; set; } = new();
        public int FeaturedTotalVotes { get; set; }
    }

    public class ElectionReminderItem
    {
        public int ElectionId { get; set; }
        public string Title { get; set; } = string.Empty;
        public DateTime EndDate { get; set; }
        public TimeSpan TimeRemaining { get; set; }
        public bool IsUrgent => TimeRemaining.TotalHours <= 24;
    }

    public class CandidateStandingItem
    {
        public int CandidateId { get; set; }
        public string FullName { get; set; } = string.Empty;
        public string? Organization { get; set; }
        public string? AvatarUrl { get; set; }
        public int DisplayOrder { get; set; }
        public int VoteCount { get; set; }
        public double Percentage { get; set; }
    }
}

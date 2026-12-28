using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Quanlyvatochucbaucu.Services;

namespace Quanlyvatochucbaucu.Models
{
    [Table("Elections")]
    public class Election
    {
        [Key]
        [Display(Name = "Mã kỳ bầu cử")]
        public int Id { get; set; }

        [Required(ErrorMessage = "Tiêu đề kỳ bầu cử không được để trống")]
        [StringLength(200, ErrorMessage = "Tiêu đề không được vượt quá 200 ký tự")]
        [Display(Name = "Tên kỳ bầu cử")]
        public string Title { get; set; } = string.Empty;

        [Display(Name = "Mô tả chi tiết")]
        [DataType(DataType.MultilineText)]
        public string? Description { get; set; }

        [Required(ErrorMessage = "Vui lòng chọn thời gian bắt đầu")]
        [Display(Name = "Thời gian bắt đầu")]
        [DataType(DataType.DateTime)]
        public DateTime StartDate { get; set; } = VietnamTime.Now;

        [Required(ErrorMessage = "Vui lòng chọn thời gian kết thúc")]
        [Display(Name = "Thời gian kết thúc")]
        [DataType(DataType.DateTime)]
        public DateTime EndDate { get; set; } = VietnamTime.Now.AddDays(7);

        [Display(Name = "Trạng thái")]
        public ElectionStatus Status { get; set; } = ElectionStatus.Draft;

        [Display(Name = "Chế độ phòng phiếu kín (Private)")]
        public bool IsPrivate { get; set; } = false;

        [Display(Name = "Mật khẩu phòng phiếu (Passcode)")]
        [StringLength(100, ErrorMessage = "Mật khẩu phòng phiếu không vượt quá 100 ký tự")]
        public string? RoomPasscode { get; set; }

        [Display(Name = "Ẩn số phiếu chi tiết cho đến khi kết thúc")]
        public bool HideLiveResultsUntilClosed { get; set; } = false;

        [Display(Name = "Người tổ chức (Organizer)")]
        public string? OrganizerId { get; set; }

        [ForeignKey("OrganizerId")]
        public virtual ApplicationUser? Organizer { get; set; }

        [Display(Name = "Trạng thái phê duyệt")]
        public ElectionApprovalStatus ApprovalStatus { get; set; } = ElectionApprovalStatus.Draft;

        [Display(Name = "Lý do từ chối")]
        [StringLength(500)]
        public string? RejectionReason { get; set; }

        [Display(Name = "Thời điểm gửi duyệt")]
        public DateTime? SubmittedForApprovalAt { get; set; }

        [Display(Name = "Thời điểm duyệt")]
        public DateTime? ApprovedAt { get; set; }

        [Display(Name = "Admin phê duyệt")]
        [StringLength(100)]
        public string? ApprovedBy { get; set; }

        [Display(Name = "Ngày tạo")]
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        [Display(Name = "Người tạo")]
        [StringLength(100)]
        public string? CreatedBy { get; set; }

        // Navigation properties
        [Display(Name = "Danh sách ứng cử viên")]
        public virtual ICollection<Candidate> Candidates { get; set; } = new List<Candidate>();

        [Display(Name = "Danh sách cử tri được mời (Private)")]
        public virtual ICollection<ElectionAllowedVoter> AllowedVoters { get; set; } = new List<ElectionAllowedVoter>();

        [Display(Name = "Danh sách cử tri đã bỏ phiếu")]
        public virtual ICollection<VoterTurnout> VoterTurnouts { get; set; } = new List<VoterTurnout>();

        [Display(Name = "Hòm phiếu ẩn danh")]
        public virtual ICollection<AnonymousVote> AnonymousVotes { get; set; } = new List<AnonymousVote>();

        /// <summary>
        /// Tính toán trạng thái vòng đời thực tế dựa theo ngày giờ hệ thống.
        /// Chỉ kích hoạt sang Đang diễn ra / Kết thúc khi cuộc bầu cử ĐÃ ĐƯỢC ADMIN PHÊ DUYỆT (Approved).
        /// </summary>
        public ElectionStatus ComputeLifecycleStatus(DateTime? referenceTime = null)
        {
            // Chưa được Admin duyệt (Draft / PendingApproval / Rejected) -> luôn ở trạng thái nháp
            if (ApprovalStatus != ElectionApprovalStatus.Approved)
            {
                return ElectionStatus.Draft;
            }

            var now = referenceTime ?? VietnamTime.Now;

            // Quá thời gian kết thúc -> tự động đóng kỳ bầu cử
            if (now >= EndDate)
            {
                return ElectionStatus.Closed;
            }

            // Giữ nguyên trạng thái Tạm dừng nếu Admin chủ động bấm tạm dừng trước giờ kết thúc
            if (Status == ElectionStatus.Paused)
            {
                return ElectionStatus.Paused;
            }

            // Chưa tới giờ bắt đầu -> vẫn coi là Chưa bắt đầu (Draft)
            if (now < StartDate)
            {
                return ElectionStatus.Draft;
            }

            // Trong khung giờ StartDate..EndDate và đã duyệt -> Đang mở bỏ phiếu (Active)
            return ElectionStatus.Active;
        }

        // Thuộc tính chỉ đọc (không lưu thành cột DB): trạng thái thực tế tính theo giờ Việt Nam hiện tại
        [NotMapped]
        public ElectionStatus EffectiveStatus => ComputeLifecycleStatus();

        // Ẩn số phiếu chi tiết khỏi cử tri nếu bật cờ ẩn kết quả và kỳ bầu cử chưa kết thúc
        [NotMapped]
        public bool ShouldHideResultsFromVoters => HideLiveResultsUntilClosed && EffectiveStatus != ElectionStatus.Closed;

        // Cờ xác định hòm phiếu hiện có đang mở để tiếp nhận lá phiếu hay không
        [NotMapped]
        public bool IsVotingOpen
        {
            get
            {
                var now = VietnamTime.Now;
                return ApprovalStatus == ElectionApprovalStatus.Approved
                       && ComputeLifecycleStatus(now) == ElectionStatus.Active
                       && now >= StartDate
                       && now < EndDate;
            }
        }

        /// <summary>
        /// Organizer chỉ được phép sửa cuộc bầu cử, ứng viên và danh sách cử tri Private khi ở trạng thái Draft hoặc Rejected (và chưa có phiếu).
        /// </summary>
        [NotMapped]
        public bool IsEditableByOrganizer
        {
            get
            {
                if (ApprovalStatus != ElectionApprovalStatus.Draft && ApprovalStatus != ElectionApprovalStatus.Rejected)
                {
                    return false;
                }

                return !((VoterTurnouts != null && VoterTurnouts.Any())
                         || (AnonymousVotes != null && AnonymousVotes.Any()));
            }
        }

        /// <summary>
        /// Khóa quyền Thêm/Sửa/Xóa ứng cử viên khi cuộc bầu cử đang Chờ duyệt, Đã duyệt, Đang diễn ra, Đã kết thúc hoặc đã phát sinh phiếu.
        /// </summary>
        [NotMapped]
        public bool IsCandidateLocked
        {
            get
            {
                if (ApprovalStatus == ElectionApprovalStatus.PendingApproval || ApprovalStatus == ElectionApprovalStatus.Approved)
                {
                    return true;
                }

                var effective = ComputeLifecycleStatus();
                if (effective == ElectionStatus.Active || effective == ElectionStatus.Closed)
                {
                    return true;
                }

                return (VoterTurnouts != null && VoterTurnouts.Any())
                       || (AnonymousVotes != null && AnonymousVotes.Any());
            }
        }
    }
}

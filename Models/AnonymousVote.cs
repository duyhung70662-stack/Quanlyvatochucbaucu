using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Quanlyvatochucbaucu.Models
{
    /// <summary>
    /// Bảng hòm phiếu ẩn danh (Secret Ballot Box).
    /// THIẾT KẾ ĐẶC BIỆT: Bảng này tách biệt hoàn toàn, TUYỆT ĐỐI KHÔNG chứa UserId hoặc bất kỳ liên kết
    /// nào trỏ tới bảng Người dùng (User). Ngay cả Quản trị viên hay DBA truy vấn trực tiếp CSDL
    /// cũng không thể biết lá phiếu này do cử tri cụ thể nào bầu.
    /// </summary>
    [Table("AnonymousVotes")]
    public class AnonymousVote
    {
        [Key]
        [Display(Name = "Mã phiếu ẩn danh")]
        public Guid Id { get; set; } = Guid.NewGuid();

        [Required]
        [Display(Name = "Kỳ bầu cử")]
        public int ElectionId { get; set; }

        [ForeignKey("ElectionId")]
        [Display(Name = "Kỳ bầu cử")]
        public virtual Election? Election { get; set; }

        [Required]
        [Display(Name = "Ứng cử viên")]
        public int CandidateId { get; set; }

        [ForeignKey("CandidateId")]
        [Display(Name = "Ứng cử viên")]
        public virtual Candidate? Candidate { get; set; }

        [Display(Name = "Thời gian bỏ vào hòm phiếu")]
        public DateTime VotedAt { get; set; } = DateTime.UtcNow;

        [Display(Name = "Mã băm phiếu (Cryptographic Hash)")]
        [StringLength(128)]
        public string? BallotHash { get; set; }
    }
}

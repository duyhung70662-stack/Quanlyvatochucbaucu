using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Quanlyvatochucbaucu.Models
{
    /// <summary>
    /// Bảng điểm danh / ghi nhận cử tri đã thực hiện bỏ phiếu (Anti-double voting).
    /// THIẾT KẾ ĐẶC BIỆT: Bảng này chỉ lưu ai đã bỏ phiếu vào lúc nào, KHÔNG LƯU ứng viên được bầu,
    /// nhằm bảo đảm 100% nguyên tắc Bầu cử kín (Secret Ballot).
    /// </summary>
    [Table("VoterTurnouts")]
    public class VoterTurnout
    {
        [Key]
        [Display(Name = "Mã lượt bỏ phiếu")]
        public int Id { get; set; }

        [Required]
        [Display(Name = "Kỳ bầu cử")]
        public int ElectionId { get; set; }

        [ForeignKey("ElectionId")]
        [Display(Name = "Kỳ bầu cử")]
        public virtual Election? Election { get; set; }

        [Required]
        [Display(Name = "Cử tri")]
        public string UserId { get; set; } = string.Empty;

        [ForeignKey("UserId")]
        [Display(Name = "Cử tri")]
        public virtual ApplicationUser? User { get; set; }

        [Display(Name = "Thời gian ghi nhận")]
        public DateTime VotedAt { get; set; } = DateTime.UtcNow;

        [Required]
        [Display(Name = "Mã biên nhận cử tri (Mật mã ẩn danh)")]
        [StringLength(100)]
        public string ReceiptCode { get; set; } = Guid.NewGuid().ToString("N");
    }
}

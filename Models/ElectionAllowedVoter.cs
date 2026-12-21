using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Quanlyvatochucbaucu.Models
{
    /// <summary>
    /// Danh sách cử tri được phép truy cập & bỏ phiếu cho cuộc bầu cử nội bộ (Private).
    /// Khớp theo Email hoặc Số CCCD / Mã sinh viên.
    /// </summary>
    [Table("ElectionAllowedVoters")]
    public class ElectionAllowedVoter
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int ElectionId { get; set; }

        [ForeignKey("ElectionId")]
        public virtual Election? Election { get; set; }

        [Required(ErrorMessage = "Vui lòng nhập Email hoặc CCCD / Mã sinh viên")]
        [StringLength(150, ErrorMessage = "Độ dài không vượt quá 150 ký tự")]
        [Display(Name = "Email / CCCD / Mã sinh viên")]
        public string Identifier { get; set; } = string.Empty;

        [StringLength(100)]
        [Display(Name = "Họ tên / Ghi chú")]
        public string? Note { get; set; }

        public DateTime AddedAt { get; set; } = DateTime.UtcNow;

        [StringLength(100)]
        public string? AddedBy { get; set; }
    }
}

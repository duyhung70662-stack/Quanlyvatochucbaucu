using Microsoft.AspNetCore.Identity;
using System.ComponentModel.DataAnnotations;

namespace Quanlyvatochucbaucu.Models
{
    public class ApplicationUser : IdentityUser
    {
        [Required(ErrorMessage = "Họ và tên không được để trống")]
        [Display(Name = "Họ và tên")]
        [StringLength(100, ErrorMessage = "Họ và tên không được vượt quá 100 ký tự")]
        public string FullName { get; set; } = string.Empty;

        [Required(ErrorMessage = "Số CCCD / Mã định danh không được để trống")]
        [Display(Name = "Số CCCD / Mã định danh cử tri")]
        [StringLength(20, ErrorMessage = "Số CCCD / Mã định danh không vượt quá 20 ký tự")]
        public string CitizenId { get; set; } = string.Empty;

        [Display(Name = "Ngày sinh")]
        [DataType(DataType.Date)]
        public DateTime? DateOfBirth { get; set; }

        [Display(Name = "Đơn vị / Địa phương công tác")]
        [StringLength(200)]
        public string? Address { get; set; }

        [Display(Name = "Ngày tạo tài khoản")]
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        [Display(Name = "Trạng thái kích hoạt")]
        public bool IsActive { get; set; } = true;

        [Display(Name = "Đã xác minh cử tri")]
        public bool IsVerified { get; set; } = false;

        [Display(Name = "Thời điểm xác minh")]
        public DateTime? VerifiedAt { get; set; }

        [Display(Name = "Người duyệt")]
        [StringLength(100)]
        public string? VerifiedBy { get; set; }

        // Quan hệ điều hướng: Danh sách các kỳ cử tri đã điểm danh bỏ phiếu (Anti-double voting)
        public virtual ICollection<VoterTurnout> VoterTurnouts { get; set; } = new List<VoterTurnout>();
    }
}

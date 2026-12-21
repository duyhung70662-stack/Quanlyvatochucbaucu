using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Quanlyvatochucbaucu.Models
{
    [Table("Candidates")]
    public class Candidate
    {
        [Key]
        [Display(Name = "Mã ứng viên")]
        public int Id { get; set; }

        [Required(ErrorMessage = "Vui lòng chọn kỳ bầu cử")]
        [Display(Name = "Kỳ bầu cử")]
        public int ElectionId { get; set; }

        [ForeignKey("ElectionId")]
        [Display(Name = "Kỳ bầu cử")]
        public virtual Election? Election { get; set; }

        [Required(ErrorMessage = "Họ và tên ứng cử viên không được để trống")]
        [StringLength(100, ErrorMessage = "Họ tên không vượt quá 100 ký tự")]
        [Display(Name = "Họ và tên")]
        public string FullName { get; set; } = string.Empty;

        [Display(Name = "Tổ chức / Đơn vị công tác")]
        [StringLength(150, ErrorMessage = "Tổ chức không vượt quá 150 ký tự")]
        public string? Organization { get; set; }

        [Display(Name = "Tiểu sử & Quá trình công tác")]
        [DataType(DataType.MultilineText)]
        public string? Biography { get; set; }

        [Display(Name = "Tóm tắt trung lập bằng AI (hiển thị cho Cử tri)")]
        [DataType(DataType.MultilineText)]
        public string? AiSummary { get; set; }

        [Display(Name = "Thời điểm tạo tóm tắt AI")]
        public DateTime? AiSummaryUpdatedAt { get; set; }

        [Display(Name = "Chương trình hành động")]
        [DataType(DataType.MultilineText)]
        public string? CampaignMessage { get; set; }

        [Display(Name = "Đường dẫn ảnh đại diện (URL)")]
        [StringLength(500)]
        public string? AvatarUrl { get; set; }

        [Display(Name = "Số thứ tự tranh cử")]
        [Range(1, 999, ErrorMessage = "Số thứ tự tranh cử phải từ 1 trở lên")]
        public int DisplayOrder { get; set; } = 1;

        [Display(Name = "Ngày thêm")]
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        // Navigation property to anonymous votes
        public virtual ICollection<AnonymousVote> AnonymousVotes { get; set; } = new List<AnonymousVote>();
    }
}

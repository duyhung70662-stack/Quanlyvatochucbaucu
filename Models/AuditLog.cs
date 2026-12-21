using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Quanlyvatochucbaucu.Models
{
    [Table("AuditLogs")]
    public class AuditLog
    {
        [Key]
        public int Id { get; set; }

        [StringLength(450)]
        public string? ActorId { get; set; }

        [StringLength(150)]
        [Display(Name = "Người thực hiện")]
        public string ActorEmail { get; set; } = "System";

        [Required]
        [StringLength(80)]
        [Display(Name = "Hành động")]
        public string Action { get; set; } = string.Empty;

        [Required]
        [StringLength(80)]
        [Display(Name = "Đối tượng")]
        public string EntityType { get; set; } = string.Empty;

        [StringLength(100)]
        public string? EntityId { get; set; }

        [StringLength(600)]
        [Display(Name = "Chi tiết")]
        public string? Details { get; set; }

        [StringLength(64)]
        [Display(Name = "Địa chỉ IP")]
        public string? IpAddress { get; set; }

        [Display(Name = "Thời điểm")]
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}

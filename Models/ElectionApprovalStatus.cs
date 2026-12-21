using System.ComponentModel.DataAnnotations;

namespace Quanlyvatochucbaucu.Models
{
    public enum ElectionApprovalStatus
    {
        [Display(Name = "Bản nháp (Đang thiết lập)")]
        Draft = 0,

        [Display(Name = "Chờ Admin phê duyệt")]
        PendingApproval = 1,

        [Display(Name = "Đã được duyệt")]
        Approved = 2,

        [Display(Name = "Bị từ chối")]
        Rejected = 3
    }
}

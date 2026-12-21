using System.ComponentModel.DataAnnotations;

namespace Quanlyvatochucbaucu.Models
{
    public enum ElectionStatus
    {
        [Display(Name = "Chưa bắt đầu")]
        Draft = 0,

        [Display(Name = "Đang diễn ra")]
        Active = 1,

        [Display(Name = "Tạm dừng")]
        Paused = 2,

        [Display(Name = "Đã kết thúc")]
        Closed = 3
    }
}

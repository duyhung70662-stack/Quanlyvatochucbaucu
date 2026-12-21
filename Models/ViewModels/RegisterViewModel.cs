using System.ComponentModel.DataAnnotations;

namespace Quanlyvatochucbaucu.Models.ViewModels
{
    public class RegisterViewModel
    {
        [Required(ErrorMessage = "Họ và tên không được để trống")]
        [Display(Name = "Họ và tên cử tri")]
        [StringLength(100, ErrorMessage = "Họ và tên không được vượt quá 100 ký tự")]
        public string FullName { get; set; } = string.Empty;

        [Required(ErrorMessage = "Email không được để trống")]
        [EmailAddress(ErrorMessage = "Địa chỉ email không đúng định dạng")]
        [Display(Name = "Địa chỉ Email")]
        public string Email { get; set; } = string.Empty;

        [Required(ErrorMessage = "Số CCCD / Mã định danh cử tri không được để trống")]
        [Display(Name = "Số CCCD / Mã định danh")]
        [StringLength(20, MinimumLength = 6, ErrorMessage = "Số CCCD / Mã định danh phải có từ 6 đến 20 ký tự")]
        [RegularExpression(@"^[a-zA-Z0-9]+$", ErrorMessage = "Số CCCD / Mã định danh chỉ gồm chữ số hoặc chữ cái, không chứa khoảng trắng hay ký tự đặc biệt")]
        public string CitizenId { get; set; } = string.Empty;

        [Display(Name = "Địa bàn / Đơn vị công tác")]
        [StringLength(200, ErrorMessage = "Địa chỉ không vượt quá 200 ký tự")]
        public string? Address { get; set; }

        [Required(ErrorMessage = "Mật khẩu không được để trống")]
        [StringLength(100, ErrorMessage = "Mật khẩu phải có tối thiểu {2} ký tự", MinimumLength = 6)]
        [DataType(DataType.Password)]
        [Display(Name = "Mật khẩu")]
        public string Password { get; set; } = string.Empty;

        [DataType(DataType.Password)]
        [Display(Name = "Xác nhận mật khẩu")]
        [Compare("Password", ErrorMessage = "Mật khẩu xác nhận không khớp.")]
        public string ConfirmPassword { get; set; } = string.Empty;

        public string? ReturnUrl { get; set; }
    }
}

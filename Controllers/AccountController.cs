using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Quanlyvatochucbaucu.Models;
using Quanlyvatochucbaucu.Models.ViewModels;

namespace Quanlyvatochucbaucu.Controllers
{
    public class AccountController : Controller
    {
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly SignInManager<ApplicationUser> _signInManager;
        private readonly ILogger<AccountController> _logger;

        public AccountController(
            UserManager<ApplicationUser> userManager,
            SignInManager<ApplicationUser> signInManager,
            ILogger<AccountController> logger)
        {
            _userManager = userManager;
            _signInManager = signInManager;
            _logger = logger;
        }

        // GET: /Account/Login hoặc /login
        [HttpGet]
        [Route("Account/Login")]
        [Route("login")]
        [AllowAnonymous]
        public IActionResult Login(string? returnUrl = null)
        {
            if (User.Identity != null && User.Identity.IsAuthenticated)
            {
                return RedirectToAction("Index", "Home");
            }

            ViewData["ReturnUrl"] = returnUrl;
            return View(new LoginViewModel { ReturnUrl = returnUrl });
        }

        // POST: /Account/Login
        [HttpPost]
        [Route("Account/Login")]
        [Route("login")]
        [AllowAnonymous]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Login(LoginViewModel model, string? returnUrl = null)
        {
            ViewData["ReturnUrl"] = returnUrl;
            returnUrl ??= Url.Content("~/");

            if (ModelState.IsValid)
            {
                // Tìm kiếm theo Email hoặc UserName
                var user = await _userManager.FindByEmailAsync(model.UserNameOrEmail) 
                           ?? await _userManager.FindByNameAsync(model.UserNameOrEmail);

                // Nếu nhập tắt "admin" / "organizer" / "voter1" / "voter2"
                if (user == null && model.UserNameOrEmail.Equals("admin", StringComparison.OrdinalIgnoreCase))
                {
                    user = await _userManager.FindByEmailAsync("admin@voting.local");
                }
                if (user == null && model.UserNameOrEmail.Equals("organizer", StringComparison.OrdinalIgnoreCase))
                {
                    user = await _userManager.FindByEmailAsync("organizer@voting.local");
                }
                if (user == null && model.UserNameOrEmail.Equals("voter1", StringComparison.OrdinalIgnoreCase))
                {
                    user = await _userManager.FindByEmailAsync("voter1@voting.local");
                }
                if (user == null && model.UserNameOrEmail.Equals("voter2", StringComparison.OrdinalIgnoreCase))
                {
                    user = await _userManager.FindByEmailAsync("voter2@voting.local");
                }

                if (user != null)
                {
                    if (!user.IsActive)
                    {
                        ModelState.AddModelError(string.Empty, "Tài khoản của bạn đã bị Quản trị viên tạm khóa.");
                        return View(model);
                    }

                    var result = await _signInManager.PasswordSignInAsync(
                        user.UserName!, 
                        model.Password, 
                        model.RememberMe, 
                        lockoutOnFailure: false);

                    if (result.Succeeded)
                    {
                        var roles = await _userManager.GetRolesAsync(user);
                        var roleName = roles.Contains("Admin") ? "Quản trị viên"
                                     : roles.Contains("Organizer") ? "Người tổ chức (Organizer)"
                                     : "Cử tri";
                        TempData["SuccessMessage"] = $"Đăng nhập thành công! Chào mừng {roleName} {user.FullName}.";

                        if (Url.IsLocalUrl(returnUrl))
                        {
                            return Redirect(returnUrl);
                        }
                        return RedirectToAction("Index", "Home");
                    }
                    else
                    {
                        ModelState.AddModelError(string.Empty, "Mật khẩu không chính xác. Vui lòng kiểm tra lại.");
                    }
                }
                else
                {
                    ModelState.AddModelError(string.Empty, "Không tìm thấy tài khoản hoặc Email trong hệ thống.");
                }
            }

            return View(model);
        }

        // Quick Login tiện ích hỗ trợ thử nghiệm nhanh 1-Click
        [HttpGet]
        [AllowAnonymous]
        public async Task<IActionResult> QuickLogin(string role, string? returnUrl = null)
        {
            string email = role.ToLower() switch
            {
                "admin" => "admin@voting.local",
                "organizer" => "organizer@voting.local",
                "voter2" => "voter2@voting.local",
                _ => "voter1@voting.local"
            };

            var user = await _userManager.FindByEmailAsync(email);
            if (user != null)
            {
                if (!user.IsActive)
                {
                    TempData["ErrorMessage"] = "Tài khoản này hiện đang bị khóa.";
                    return RedirectToAction("Login");
                }
                HttpContext.Session.Clear();
                await _signInManager.SignInAsync(user, isPersistent: false);
                TempData["SuccessMessage"] = $"Đã đăng nhập nhanh với tài khoản {user.FullName} ({email})!";
            }

            if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
            {
                return Redirect(returnUrl);
            }
            return RedirectToAction("Index", "Home");
        }

        // GET: /Account/Register hoặc /register
        [HttpGet]
        [Route("Account/Register")]
        [Route("register")]
        [AllowAnonymous]
        public IActionResult Register(string? returnUrl = null)
        {
            if (User.Identity != null && User.Identity.IsAuthenticated)
            {
                return RedirectToAction("Index", "Home");
            }

            ViewData["ReturnUrl"] = returnUrl;
            return View(new RegisterViewModel { ReturnUrl = returnUrl });
        }

        // POST: /Account/Register
        [HttpPost]
        [Route("Account/Register")]
        [Route("register")]
        [AllowAnonymous]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Register(RegisterViewModel model, string? returnUrl = null)
        {
            returnUrl ??= Url.Content("~/");
            ViewData["ReturnUrl"] = returnUrl;

            if (ModelState.IsValid)
            {
                var normalizedEmail = model.Email.Trim();
                var existingUser = await _userManager.FindByEmailAsync(normalizedEmail);
                if (existingUser != null)
                {
                    ModelState.AddModelError("Email", "Địa chỉ Email này đã được đăng ký cử tri trong hệ thống.");
                    return View(model);
                }

                var normalizedCitizenId = model.CitizenId.Trim().ToUpperInvariant();
                var duplicateCitizenId = await _userManager.Users.AnyAsync(u => u.CitizenId == normalizedCitizenId);
                if (duplicateCitizenId)
                {
                    ModelState.AddModelError("CitizenId", "Số CCCD / Mã định danh này đã được đăng ký trong hệ thống. Mỗi cử tri chỉ được sử dụng 1 tài khoản duy nhất.");
                    return View(model);
                }

                var user = new ApplicationUser
                {
                    UserName = normalizedEmail,
                    Email = normalizedEmail,
                    FullName = model.FullName.Trim(),
                    CitizenId = normalizedCitizenId,
                    Address = model.Address?.Trim(),
                    EmailConfirmed = true,
                    CreatedAt = DateTime.UtcNow,
                    IsActive = true,
                    IsVerified = false // Tài khoản tự đăng ký mới phải chờ Admin duyệt trước khi được bỏ phiếu
                };

                try
                {
                    var result = await _userManager.CreateAsync(user, model.Password);
                    if (result.Succeeded)
                    {
                        // Tự động gán quyền Cử tri
                        await _userManager.AddToRoleAsync(user, "Voter");

                        // Đăng nhập vào hệ thống với trạng thái Chờ duyệt (chỉ được xem, chưa được bỏ phiếu)
                        await _signInManager.SignInAsync(user, isPersistent: false);
                        TempData["SuccessMessage"] = $"Đăng ký thành công! Tài khoản {user.FullName} đang ở trạng thái CHỜ DUYỆT — vui lòng chờ Quản trị viên xác minh danh tính trước khi bỏ phiếu.";

                        if (Url.IsLocalUrl(returnUrl))
                        {
                            return Redirect(returnUrl);
                        }
                        return RedirectToAction("Index", "Home");
                    }

                    foreach (var error in result.Errors)
                    {
                        ModelState.AddModelError(string.Empty, error.Description);
                    }
                }
                catch (DbUpdateException)
                {
                    ModelState.AddModelError("CitizenId", "Số CCCD / Mã định danh này đã tồn tại trong hệ thống.");
                }
            }

            return View(model);
        }

        // POST & GET: /Account/Logout
        [HttpPost]
        [HttpGet]
        [Route("Account/Logout")]
        [Route("logout")]
        public async Task<IActionResult> Logout()
        {
            HttpContext.Session.Clear();
            await _signInManager.SignOutAsync();
            TempData["SuccessMessage"] = "Bạn đã đăng xuất khỏi hệ thống thành công.";
            return RedirectToAction("Index", "Home");
        }

        [HttpGet]
        [Authorize]
        [Route("Account/Profile")]
        public async Task<IActionResult> Profile()
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Challenge();

            var model = await BuildProfileViewModelAsync(user);
            return View(model);
        }

        [HttpPost]
        [Authorize]
        [ValidateAntiForgeryToken]
        [Route("Account/ChangePassword")]
        public async Task<IActionResult> ChangePassword(ChangePasswordViewModel form)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Challenge();

            if (!ModelState.IsValid)
            {
                ViewBag.PasswordModel = form;
                return View("Profile", await BuildProfileViewModelAsync(user));
            }

            var result = await _userManager.ChangePasswordAsync(user, form.CurrentPassword, form.NewPassword);
            if (!result.Succeeded)
            {
                foreach (var err in result.Errors)
                {
                    ModelState.AddModelError(string.Empty, err.Description);
                }
                ViewBag.PasswordModel = form;
                return View("Profile", await BuildProfileViewModelAsync(user));
            }

            await _signInManager.RefreshSignInAsync(user);
            TempData["SuccessMessage"] = "Đổi mật khẩu cá nhân thành công!";
            return RedirectToAction(nameof(Profile));
        }

        private async Task<ProfileViewModel> BuildProfileViewModelAsync(ApplicationUser user)
        {
            var roles = await _userManager.GetRolesAsync(user);
            var turnouts = await _userManager.Users
                .Where(u => u.Id == user.Id)
                .SelectMany(u => u.VoterTurnouts)
                .Include(vt => vt.Election)
                .OrderByDescending(vt => vt.VotedAt)
                .ToListAsync();

            return new ProfileViewModel
            {
                FullName = user.FullName,
                Email = user.Email ?? user.UserName ?? string.Empty,
                CitizenId = user.CitizenId,
                Address = user.Address,
                IsVerified = user.IsVerified,
                IsActive = user.IsActive,
                CreatedAt = Quanlyvatochucbaucu.Services.VietnamTime.ToVietnamTime(user.CreatedAt),
                Roles = roles,
                VoteHistory = turnouts.Select(vt => new UserVoteReceiptItem
                {
                    ElectionId = vt.ElectionId,
                    ElectionTitle = vt.Election?.Title ?? $"Kỳ bầu cử #{vt.ElectionId}",
                    IsPrivate = vt.Election?.IsPrivate ?? false,
                    VotedAtVietnam = Quanlyvatochucbaucu.Services.VietnamTime.ToVietnamTime(vt.VotedAt),
                    ReceiptCode = vt.ReceiptCode,
                    EffectiveStatus = vt.Election?.EffectiveStatus ?? ElectionStatus.Closed
                }).ToList()
            };
        }

        [HttpGet]
        [Route("Account/AccessDenied")]
        public IActionResult AccessDenied()
        {
            return View();
        }
    }
}

using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Quanlyvatochucbaucu.Data;
using Quanlyvatochucbaucu.Hubs;
using Quanlyvatochucbaucu.Models;
using Quanlyvatochucbaucu.Services;

namespace Quanlyvatochucbaucu
{
    public class Program
    {
        public static async Task Main(string[] args)
        {
            var builder = WebApplication.CreateBuilder(args);

            // Cấu hình Database Connection (SQL Server)
            var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");

            // Khai báo dịch vụ DbContext dùng SQL Server
            builder.Services.AddDbContext<ApplicationDbContext>(options =>
                options.UseSqlServer(connectionString));

            builder.Services.AddDatabaseDeveloperPageExceptionFilter();

            // Cấu hình ASP.NET Core Identity cho tài khoản (ApplicationUser) và vai trò (Admin, Organizer, Voter)
            builder.Services.AddIdentity<ApplicationUser, IdentityRole>(options =>
            {
                // Không bắt xác thực email khi đăng ký (Admin duyệt CCCD thủ công)
                options.SignIn.RequireConfirmedAccount = false;
                // Quy tắc mật khẩu tối thiểu 6 ký tự, không bắt buộc ký tự đặc biệt
                options.Password.RequireDigit = false;
                options.Password.RequireLowercase = false;
                options.Password.RequireNonAlphanumeric = false;
                options.Password.RequireUppercase = false;
                options.Password.RequiredLength = 6;
                // Mỗi email chỉ đăng ký được 1 tài khoản duy nhất
                options.User.RequireUniqueEmail = true;
            })
            .AddEntityFrameworkStores<ApplicationDbContext>()
            .AddDefaultTokenProviders();

            // Kiểm tra lại quyền/khóa tài khoản định kỳ mỗi 1 phút (thu hồi phiên nếu Admin khóa tài khoản hoặc đổi Role)
            builder.Services.Configure<SecurityStampValidatorOptions>(options =>
            {
                options.ValidationInterval = TimeSpan.FromMinutes(1);
            });

            // Khai báo đường dẫn điều hướng khi chưa đăng nhập, đăng xuất hoặc không đủ quyền
            builder.Services.ConfigureApplicationCookie(options =>
            {
                options.LoginPath = "/Account/Login";
                options.LogoutPath = "/Account/Logout";
                options.AccessDeniedPath = "/Account/AccessDenied";
            });

            // Đăng ký các dịch vụ nghiệp vụ:
            // - IElectionLifecycleService: đồng bộ vòng đời bầu cử, kiểm tra điều kiện bỏ phiếu & phòng Private
            // - IAuditLogService: ghi nhật ký kiểm toán thao tác quan trọng
            // - ElectionLifecycleBackgroundService: tác vụ nền tự động mở/đóng kỳ bầu cử theo giờ
            // - IAiBiographyService: gọi Gemini AI tóm tắt/so sánh ứng viên và chatbot hỗ trợ
            builder.Services.AddScoped<IElectionLifecycleService, ElectionLifecycleService>();
            builder.Services.AddScoped<IAuditLogService, AuditLogService>();
            builder.Services.AddHostedService<ElectionLifecycleBackgroundService>();
            builder.Services.AddMemoryCache();
            builder.Services.AddHttpClient<IAiBiographyService, AiBiographyService>();

            // Cấu hình Session để lưu trạng thái đã nhập đúng Passcode phòng phiếu Private (hết hạn sau 2 giờ)
            builder.Services.AddDistributedMemoryCache();
            builder.Services.AddSession(options =>
            {
                options.IdleTimeout = TimeSpan.FromHours(2);
                options.Cookie.HttpOnly = true;
                options.Cookie.IsEssential = true;
            });
            builder.Services.AddHttpContextAccessor();

            // Hỗ trợ đọc đúng IP thật & giao thức HTTPS khi web chạy sau Reverse Proxy (trên VPS / Cloud)
            builder.Services.Configure<ForwardedHeadersOptions>(options =>
            {
                options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
                options.KnownNetworks.Clear();
                options.KnownProxies.Clear();
            });

            // Giới hạn tốc độ gọi API (Rate Limiting): tối đa 20 lượt/phút/IP cho các API nhạy cảm (chống spam/brute-force)
            builder.Services.AddRateLimiter(options =>
            {
                options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
                options.OnRejected = async (ctx, token) =>
                {
                    ctx.HttpContext.Response.ContentType = "application/json; charset=utf-8";
                    await ctx.HttpContext.Response.WriteAsync(
                        "{\"success\":false,\"message\":\"Bạn thao tác quá nhanh. Vui lòng đợi ít giây rồi thử lại.\"}",
                        token);
                };
                options.AddPolicy("StrictEndpointPolicy", httpContext =>
                    RateLimitPartition.GetFixedWindowLimiter(
                        partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                        factory: _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = 20,
                            Window = TimeSpan.FromMinutes(1),
                            QueueLimit = 0
                        }));
            });

            // Đăng ký MVC (Controllers + Views) và SignalR (cập nhật kết quả bầu cử realtime)
            builder.Services.AddControllersWithViews();
            builder.Services.AddSignalR();

            var app = builder.Build();

            // Khởi tạo & Seed Database (Roles, Admin, Voter, Dữ liệu mẫu)
            using (var scope = app.Services.CreateScope())
            {
                var services = scope.ServiceProvider;
                try
                {
                    var context = services.GetRequiredService<ApplicationDbContext>();
                    // Tự động chạy Migration để tạo / cập nhật bảng SQL Server và nạp dữ liệu mẫu
                    await context.Database.MigrateAsync();
                    await DbInitializer.InitializeAsync(services);
                }
                catch (Exception ex)
                {
                    var logger = services.GetRequiredService<ILogger<Program>>();
                    logger.LogError(ex, "Lỗi xảy ra trong quá trình khởi tạo dữ liệu mẫu CSDL.");
                }
            }

            // Áp dụng header proxy trước các middleware xử lý HTTP
            app.UseForwardedHeaders();

            // Cấu hình trang báo lỗi theo môi trường (Development / Production)
            if (app.Environment.IsDevelopment())
            {
                app.UseMigrationsEndPoint();
            }
            else
            {
                app.UseExceptionHandler("/Home/Error");
                app.UseHsts();
            }

            // Chỉ chuyển hướng HTTPS khi không chạy sau proxy nội bộ HTTP (Docker trên VPS đặt DISABLE_HTTPS_REDIRECT=true)
            if (!string.Equals(Environment.GetEnvironmentVariable("DISABLE_HTTPS_REDIRECT"), "true", StringComparison.OrdinalIgnoreCase))
            {
                app.UseHttpsRedirection();
            }
            // Thứ tự middleware xử lý mỗi request: Định tuyến -> Giới hạn tốc độ -> Session -> Xác thực -> Phân quyền
            app.UseRouting();
            app.UseRateLimiter();
            app.UseSession();

            app.UseAuthentication();
            app.UseAuthorization();

            // Ánh xạ file tĩnh (CSS/JS/ảnh), route MVC mặc định và kênh SignalR realtime
            app.MapStaticAssets();
            app.MapControllerRoute(
                name: "default",
                pattern: "{controller=Home}/{action=Index}/{id?}")
                .WithStaticAssets();
            app.MapHub<ElectionHub>("/electionHub");

            await app.RunAsync();
        }
    }
}

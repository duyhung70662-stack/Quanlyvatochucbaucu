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

            // Cấu hình Database Connection (Mặc định SQL Server LocalDB trên máy, hỗ trợ SQLite siêu nhẹ trên Docker/VPS)
            var dbProvider = builder.Configuration["DatabaseProvider"] ?? "SqlServer";
            var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");

            builder.Services.AddDbContext<ApplicationDbContext>(options =>
            {
                if (string.Equals(dbProvider, "Sqlite", StringComparison.OrdinalIgnoreCase))
                {
                    options.UseSqlite(connectionString);
                }
                else
                {
                    options.UseSqlServer(connectionString);
                }
            });

            builder.Services.AddDatabaseDeveloperPageExceptionFilter();

            // Cấu hình ASP.NET Core Identity với ApplicationUser và IdentityRole
            builder.Services.AddIdentity<ApplicationUser, IdentityRole>(options =>
            {
                options.SignIn.RequireConfirmedAccount = false;
                options.Password.RequireDigit = false;
                options.Password.RequireLowercase = false;
                options.Password.RequireNonAlphanumeric = false;
                options.Password.RequireUppercase = false;
                options.Password.RequiredLength = 6;
                options.User.RequireUniqueEmail = true;
            })
            .AddEntityFrameworkStores<ApplicationDbContext>()
            .AddDefaultTokenProviders();

            builder.Services.Configure<SecurityStampValidatorOptions>(options =>
            {
                options.ValidationInterval = TimeSpan.FromMinutes(1);
            });

            builder.Services.ConfigureApplicationCookie(options =>
            {
                options.LoginPath = "/Account/Login";
                options.LogoutPath = "/Account/Logout";
                options.AccessDeniedPath = "/Account/AccessDenied";
            });

            // Dịch vụ quản lý vòng đời bầu cử (Auto status & Hard lock)
            builder.Services.AddScoped<IElectionLifecycleService, ElectionLifecycleService>();
            builder.Services.AddScoped<IAuditLogService, AuditLogService>();
            builder.Services.AddHostedService<ElectionLifecycleBackgroundService>();
            builder.Services.AddMemoryCache();
            builder.Services.AddHttpClient<IAiBiographyService, AiBiographyService>();

            builder.Services.AddDistributedMemoryCache();
            builder.Services.AddSession(options =>
            {
                options.IdleTimeout = TimeSpan.FromHours(2);
                options.Cookie.HttpOnly = true;
                options.Cookie.IsEssential = true;
            });
            builder.Services.AddHttpContextAccessor();

            builder.Services.Configure<ForwardedHeadersOptions>(options =>
            {
                options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
                options.KnownNetworks.Clear();
                options.KnownProxies.Clear();
            });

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
                    // Tự động tạo / cập nhật database phù hợp theo Provider
                    if (context.Database.IsSqlite())
                    {
                        await context.Database.EnsureCreatedAsync();
                    }
                    else
                    {
                        await context.Database.MigrateAsync();
                    }
                    await DbInitializer.InitializeAsync(services);
                }
                catch (Exception ex)
                {
                    var logger = services.GetRequiredService<ILogger<Program>>();
                    logger.LogError(ex, "Lỗi xảy ra trong quá trình khởi tạo dữ liệu mẫu CSDL.");
                }
            }

            app.UseForwardedHeaders();

            // Configure the HTTP request pipeline.
            if (app.Environment.IsDevelopment())
            {
                app.UseMigrationsEndPoint();
            }
            else
            {
                app.UseExceptionHandler("/Home/Error");
                app.UseHsts();
            }

            if (!string.Equals(Environment.GetEnvironmentVariable("DISABLE_HTTPS_REDIRECT"), "true", StringComparison.OrdinalIgnoreCase))
            {
                app.UseHttpsRedirection();
            }
            app.UseRouting();
            app.UseRateLimiter();
            app.UseSession();

            app.UseAuthentication();
            app.UseAuthorization();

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

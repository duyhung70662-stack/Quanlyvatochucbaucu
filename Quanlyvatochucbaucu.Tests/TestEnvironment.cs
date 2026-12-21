using System.Diagnostics.CodeAnalysis;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Quanlyvatochucbaucu.Data;
using Quanlyvatochucbaucu.Models;

namespace Quanlyvatochucbaucu.Tests
{
    public sealed class TestEnvironment : IDisposable
    {
        public SqliteConnection Connection { get; }
        public ApplicationDbContext Context { get; }
        public UserManager<ApplicationUser> UserManager { get; }
        public RoleManager<IdentityRole> RoleManager { get; }
        public DefaultHttpContext HttpContext { get; }
        public IHttpContextAccessor HttpContextAccessor { get; }
        public InMemoryTestSession Session { get; }

        private TestEnvironment(
            SqliteConnection connection,
            ApplicationDbContext context,
            UserManager<ApplicationUser> userManager,
            RoleManager<IdentityRole> roleManager,
            DefaultHttpContext httpContext,
            IHttpContextAccessor accessor,
            InMemoryTestSession session)
        {
            Connection = connection;
            Context = context;
            UserManager = userManager;
            RoleManager = roleManager;
            HttpContext = httpContext;
            HttpContextAccessor = accessor;
            Session = session;
        }

        public static async Task<TestEnvironment> CreateAsync()
        {
            var connection = new SqliteConnection("DataSource=:memory:");
            await connection.OpenAsync();

            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseSqlite(connection)
                .Options;

            var context = new ApplicationDbContext(options);
            await context.Database.EnsureCreatedAsync();

            var roleStore = new RoleStore<IdentityRole>(context);
            var roleManager = new RoleManager<IdentityRole>(
                roleStore,
                new[] { new RoleValidator<IdentityRole>() },
                new UpperInvariantLookupNormalizer(),
                new IdentityErrorDescriber(),
                NullLogger<RoleManager<IdentityRole>>.Instance);

            foreach (var role in new[] { "Admin", "Organizer", "Voter" })
            {
                await roleManager.CreateAsync(new IdentityRole(role));
            }

            var userStore = new UserStore<ApplicationUser>(context);
            var services = new ServiceCollection().BuildServiceProvider();
            var userManager = new UserManager<ApplicationUser>(
                userStore,
                Options.Create(new IdentityOptions()),
                new PasswordHasher<ApplicationUser>(),
                new[] { new UserValidator<ApplicationUser>() },
                Array.Empty<IPasswordValidator<ApplicationUser>>(),
                new UpperInvariantLookupNormalizer(),
                new IdentityErrorDescriber(),
                services,
                NullLogger<UserManager<ApplicationUser>>.Instance);

            var session = new InMemoryTestSession();
            var httpContext = new DefaultHttpContext { Session = session };
            httpContext.Connection.RemoteIpAddress = System.Net.IPAddress.Loopback;
            var accessor = new DirectHttpContextAccessor { HttpContext = httpContext };

            return new TestEnvironment(connection, context, userManager, roleManager, httpContext, accessor, session);
        }

        public async Task<ApplicationUser> CreateUserAsync(
            string email,
            string citizenId,
            string role,
            bool isVerified = true,
            bool isActive = true)
        {
            var user = new ApplicationUser
            {
                UserName = email,
                Email = email,
                FullName = $"Test {email}",
                CitizenId = citizenId,
                IsVerified = isVerified,
                IsActive = isActive,
                EmailConfirmed = true
            };

            var res = await UserManager.CreateAsync(user, "Test@123456");
            if (!res.Succeeded)
            {
                throw new InvalidOperationException(string.Join("; ", res.Errors.Select(e => e.Description)));
            }
            await UserManager.AddToRoleAsync(user, role);
            return user;
        }

        public void SetAuthenticatedPrincipal(ApplicationUser user, params string[] roles)
        {
            var claims = new List<Claim>
            {
                new(ClaimTypes.NameIdentifier, user.Id),
                new(ClaimTypes.Name, user.Email ?? user.UserName ?? user.Id),
                new(ClaimTypes.Email, user.Email ?? "")
            };
            claims.AddRange(roles.Select(r => new Claim(ClaimTypes.Role, r)));

            HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth"));
        }

        public void AttachControllerContext(Controller controller)
        {
            controller.ControllerContext = new ControllerContext
            {
                HttpContext = HttpContext
            };
            controller.TempData = new TempDataDictionary(HttpContext, new DummyTempDataProvider());
        }

        public void Dispose()
        {
            Context.Dispose();
            Connection.Dispose();
        }
    }

    public sealed class DirectHttpContextAccessor : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; }
    }

    public sealed class InMemoryTestSession : ISession
    {
        private readonly Dictionary<string, byte[]> _store = new();
        public bool IsAvailable => true;
        public string Id { get; } = Guid.NewGuid().ToString("N");
        public IEnumerable<string> Keys => _store.Keys;
        public void Clear() => _store.Clear();
        public Task CommitAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task LoadAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void Remove(string key) => _store.Remove(key);
        public void Set(string key, byte[] value) => _store[key] = value;
        public bool TryGetValue(string key, [NotNullWhen(true)] out byte[]? value) => _store.TryGetValue(key, out value);
    }

    public sealed class DummyTempDataProvider : ITempDataProvider
    {
        private readonly Dictionary<string, object> _data = new();
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>(_data);
        public void SaveTempData(HttpContext context, IDictionary<string, object> values)
        {
            _data.Clear();
            foreach (var kv in values) _data[kv.Key] = kv.Value;
        }
    }
}

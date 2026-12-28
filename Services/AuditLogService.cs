using Quanlyvatochucbaucu.Data;
using Quanlyvatochucbaucu.Models;

namespace Quanlyvatochucbaucu.Services
{
    public interface IAuditLogService
    {
        Task LogAsync(
            string action,
            string entityType,
            string? entityId,
            string? details,
            string? actorId = null,
            string? actorEmail = null);
    }

    // Dịch vụ ghi nhận Nhật ký kiểm toán (Audit Log) cho mọi thao tác quản trị, duyệt phiếu và bầu cử
    public class AuditLogService : IAuditLogService
    {
        private readonly ApplicationDbContext _context;
        private readonly IHttpContextAccessor _httpContextAccessor;

        public AuditLogService(ApplicationDbContext context, IHttpContextAccessor httpContextAccessor)
        {
            _context = context;
            _httpContextAccessor = httpContextAccessor;
        }

        public async Task LogAsync(
            string action,
            string entityType,
            string? entityId,
            string? details,
            string? actorId = null,
            string? actorEmail = null)
        {
            // Tự động lấy email người thao tác và địa chỉ IP từ HTTP request hiện tại (nếu có)
            var httpCtx = _httpContextAccessor.HttpContext;
            var resolvedEmail = actorEmail ?? httpCtx?.User?.Identity?.Name ?? "System";
            var ip = httpCtx?.Connection?.RemoteIpAddress?.ToString();

            // Tạo bản ghi nhật ký và cắt ngắn chuỗi để không vượt giới hạn cột trong CSDL
            var entry = new AuditLog
            {
                ActorId = actorId,
                ActorEmail = resolvedEmail.Length > 150 ? resolvedEmail[..150] : resolvedEmail,
                Action = action.Length > 80 ? action[..80] : action,
                EntityType = entityType.Length > 80 ? entityType[..80] : entityType,
                EntityId = entityId,
                Details = details != null && details.Length > 600 ? details[..600] : details,
                IpAddress = ip != null && ip.Length > 64 ? ip[..64] : ip,
                CreatedAt = DateTime.UtcNow
            };

            // Lưu nhật ký vào bảng AuditLogs
            _context.AuditLogs.Add(entry);
            await _context.SaveChangesAsync();
        }
    }
}

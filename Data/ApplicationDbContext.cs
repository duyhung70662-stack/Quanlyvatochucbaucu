using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Quanlyvatochucbaucu.Models;

namespace Quanlyvatochucbaucu.Data
{
    // DbContext trung tâm kết nối Entity Framework Core với SQL Server (bao gồm cả các bảng ASP.NET Identity)
    public class ApplicationDbContext : IdentityDbContext<ApplicationUser>
    {
        public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
            : base(options)
        {
        }

        // Các bảng dữ liệu nghiệp vụ chính của hệ thống bầu cử
        public DbSet<Election> Elections { get; set; } = null!;
        public DbSet<Candidate> Candidates { get; set; } = null!;
        public DbSet<ElectionAllowedVoter> ElectionAllowedVoters { get; set; } = null!;
        public DbSet<VoterTurnout> VoterTurnouts { get; set; } = null!;
        public DbSet<AnonymousVote> AnonymousVotes { get; set; } = null!;
        public DbSet<AuditLog> AuditLogs { get; set; } = null!;

        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);

            // Ràng buộc duy nhất: Mỗi số CCCD / Mã định danh chỉ được đăng ký 1 tài khoản cử tri duy nhất (Chống buff phiếu / Sybil Attack)
            builder.Entity<ApplicationUser>()
                .HasIndex(u => u.CitizenId)
                .IsUnique();

            // Ràng buộc duy nhất: Một cử tri chỉ được bỏ phiếu tối đa 1 lần trong 1 kỳ bầu cử
            builder.Entity<VoterTurnout>()
                .HasIndex(vt => new { vt.ElectionId, vt.UserId })
                .IsUnique();

            // Ràng buộc duy nhất: Mã biên nhận cử tri là duy nhất để tra cứu xác thực phiếu
            builder.Entity<VoterTurnout>()
                .HasIndex(vt => vt.ReceiptCode)
                .IsUnique();

            // Ràng buộc duy nhất: Mỗi số thứ tự tranh cử (#1, #2...) là duy nhất trong 1 kỳ bầu cử
            builder.Entity<Candidate>()
                .HasIndex(c => new { c.ElectionId, c.DisplayOrder })
                .IsUnique();

            // Chỉ mục tra cứu nhanh Nhật ký kiểm toán theo thời gian
            builder.Entity<AuditLog>()
                .HasIndex(a => a.CreatedAt);

            // Ràng buộc duy nhất: Mỗi định danh (Email/CCCD/MSSV) chỉ xuất hiện 1 lần trong danh sách cử tri của 1 phòng phiếu Private
            builder.Entity<ElectionAllowedVoter>()
                .HasIndex(av => new { av.ElectionId, av.Identifier })
                .IsUnique();

            // Quan hệ Election -> ElectionAllowedVoter (xóa kỳ bầu cử thì xóa luôn danh sách được mời)
            builder.Entity<ElectionAllowedVoter>()
                .HasOne(av => av.Election)
                .WithMany(e => e.AllowedVoters)
                .HasForeignKey(av => av.ElectionId)
                .OnDelete(DeleteBehavior.Cascade);

            // Quan hệ Election -> Organizer (nếu tài khoản Organizer bị xóa, giữ lại kỳ bầu cử và đặt OrganizerId = NULL)
            builder.Entity<Election>()
                .HasOne(e => e.Organizer)
                .WithMany()
                .HasForeignKey(e => e.OrganizerId)
                .OnDelete(DeleteBehavior.SetNull);

            // Cấu hình quan hệ Election -> Candidates (Xóa Election sẽ xóa Candidates thuộc kỳ)
            builder.Entity<Candidate>()
                .HasOne(c => c.Election)
                .WithMany(e => e.Candidates)
                .HasForeignKey(c => c.ElectionId)
                .OnDelete(DeleteBehavior.Cascade);

            // Cấu hình quan hệ VoterTurnout -> Election
            builder.Entity<VoterTurnout>()
                .HasOne(vt => vt.Election)
                .WithMany(e => e.VoterTurnouts)
                .HasForeignKey(vt => vt.ElectionId)
                .OnDelete(DeleteBehavior.Cascade);

            // Cấu hình quan hệ VoterTurnout -> User (Nếu xóa User thì không cascade xóa phiếu điểm danh cũ)
            builder.Entity<VoterTurnout>()
                .HasOne(vt => vt.User)
                .WithMany(u => u.VoterTurnouts)
                .HasForeignKey(vt => vt.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            // Cấu hình quan hệ AnonymousVote -> Election
            builder.Entity<AnonymousVote>()
                .HasOne(v => v.Election)
                .WithMany(e => e.AnonymousVotes)
                .HasForeignKey(v => v.ElectionId)
                .OnDelete(DeleteBehavior.Cascade);

            // Cấu hình quan hệ AnonymousVote -> Candidate (Không cho phép xóa Candidate nếu đã có phiếu)
            builder.Entity<AnonymousVote>()
                .HasOne(v => v.Candidate)
                .WithMany(c => c.AnonymousVotes)
                .HasForeignKey(v => v.CandidateId)
                .OnDelete(DeleteBehavior.Restrict);
        }
    }
}

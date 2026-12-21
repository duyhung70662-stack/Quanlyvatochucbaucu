using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Quanlyvatochucbaucu.Controllers;
using Quanlyvatochucbaucu.Hubs;
using Quanlyvatochucbaucu.Models;
using Quanlyvatochucbaucu.Models.ViewModels;
using Quanlyvatochucbaucu.Services;
using Xunit;

namespace Quanlyvatochucbaucu.Tests
{
    public class ControllersAndServicesValidationTests
    {
        [Theory]
        [InlineData(null, true)]
        [InlineData("", true)]
        [InlineData("/uploads/candidates/abc.png", true)]
        [InlineData("https://images.unsplash.com/photo-1.jpg", true)]
        [InlineData("http://example.com/a.webp", true)]
        [InlineData("javascript:alert(1)", false)]
        [InlineData("data:text/html,<script>alert(1)</script>", false)]
        [InlineData("//evil.example.com/x.png", false)]
        public void CandidatesController_IsSafeAvatarUrl_ValidatesSchemesProperly(string? url, bool expected)
        {
            Assert.Equal(expected, CandidatesController.IsSafeAvatarUrl(url));
        }

        [Fact]
        public void CandidatesController_HasValidImageSignature_DetectsRealFormats_RejectsSpoofedFiles()
        {
            var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
            var jpg = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10 };
            var gif = Encoding.ASCII.GetBytes("GIF89a");
            var webp = Encoding.ASCII.GetBytes("RIFFxxxxWEBP");
            var fakeHtml = Encoding.ASCII.GetBytes("<html><script>alert(1)</script></html>");

            Assert.True(CandidatesController.HasValidImageSignature(png, png.Length));
            Assert.True(CandidatesController.HasValidImageSignature(jpg, jpg.Length));
            Assert.True(CandidatesController.HasValidImageSignature(gif, gif.Length));
            Assert.True(CandidatesController.HasValidImageSignature(webp, webp.Length));
            Assert.False(CandidatesController.HasValidImageSignature(fakeHtml, fakeHtml.Length));
        }

        [Fact]
        public void AiBiographyService_ExtractTextFromPdf_ExtractsValidPdfAndRejectsCorruptStream()
        {
            var config = new ConfigurationBuilder().Build();
            using var cache = new MemoryCache(new MemoryCacheOptions());
            var service = new AiBiographyService(new HttpClient(), config, cache, NullLogger<AiBiographyService>.Instance);

            var validPdfBytes = BuildMinimalPdf("Ho so ung cu vien Nguyen Van Test - Thac si CNTT");
            using var validStream = new MemoryStream(validPdfBytes);
            var (extracted, err) = service.ExtractTextFromPdf(validStream);

            Assert.Null(err);
            Assert.NotNull(extracted);
            Assert.Contains("Nguyen Van Test", extracted);

            using var corruptStream = new MemoryStream(Encoding.UTF8.GetBytes("NOT_A_PDF_FILE"));
            var (badText, badErr) = service.ExtractTextFromPdf(corruptStream);
            Assert.Null(badText);
            Assert.NotNull(badErr);
        }

        [Fact]
        public void PaginatedList_SlicesItemsAndComputesBoundsAccurately()
        {
            var source = Enumerable.Range(1, 23).ToList();
            var page1 = PaginatedList<int>.CreateFromList(source, pageIndex: 1, pageSize: 10);
            var page3 = PaginatedList<int>.CreateFromList(source, pageIndex: 3, pageSize: 10);

            Assert.Equal(3, page1.TotalPages);
            Assert.Equal(23, page1.TotalCount);
            Assert.Equal(10, page1.Count);
            Assert.False(page1.HasPreviousPage);
            Assert.True(page1.HasNextPage);

            Assert.Equal(3, page3.Count);
            Assert.True(page3.HasPreviousPage);
            Assert.False(page3.HasNextPage);
        }

        [Fact]
        public async Task ElectionsController_VerifyReceipt_VerifiesValidCodeWithMaskedIdentity_AndHandlesUnknownCode()
        {
            using var env = await TestEnvironment.CreateAsync();
            var voter = await env.CreateUserAsync("nguyenvana@voting.local", "CCCD500", "Voter");
            var election = new Election
            {
                Title = "Kỳ bầu cử Kiểm chứng QR",
                ApprovalStatus = ElectionApprovalStatus.Approved,
                Status = ElectionStatus.Active,
                StartDate = VietnamTime.Now.AddHours(-1),
                EndDate = VietnamTime.Now.AddHours(2)
            };
            env.Context.Elections.Add(election);
            await env.Context.SaveChangesAsync();

            env.Context.VoterTurnouts.Add(new VoterTurnout
            {
                ElectionId = election.Id,
                UserId = voter.Id,
                VotedAt = DateTime.UtcNow,
                ReceiptCode = "ABC123DEF4567890"
            });
            await env.Context.SaveChangesAsync();

            var controller = CreateElectionsController(env);

            // Lowercase input should still match
            var okRes = await controller.VerifyReceipt("abc123def4567890") as ViewResult;
            Assert.NotNull(okRes);
            var okModel = Assert.IsType<VerifyReceiptViewModel>(okRes!.Model);
            Assert.True(okModel.Searched);
            Assert.True(okModel.Found);
            Assert.Equal("Kỳ bầu cử Kiểm chứng QR", okModel.ElectionTitle);
            Assert.Equal("ng***@voting.local", okModel.MaskedVoterHint);

            // Unknown receipt code
            var missRes = await controller.VerifyReceipt("NON_EXISTENT_999") as ViewResult;
            var missModel = Assert.IsType<VerifyReceiptViewModel>(missRes!.Model);
            Assert.True(missModel.Searched);
            Assert.False(missModel.Found);
        }

        [Fact]
        public async Task ElectionsController_DeleteConfirmed_BlocksDeletingElectionWithVotes()
        {
            using var env = await TestEnvironment.CreateAsync();
            var admin = await env.CreateUserAsync("admin.del@voting.local", "CCCD600", "Admin");
            var voter = await env.CreateUserAsync("voter.del@voting.local", "CCCD601", "Voter");
            env.SetAuthenticatedPrincipal(admin, "Admin");

            var election = new Election
            {
                Title = "Kỳ đã có phiếu",
                ApprovalStatus = ElectionApprovalStatus.Approved,
                Status = ElectionStatus.Closed,
                StartDate = VietnamTime.Now.AddDays(-2),
                EndDate = VietnamTime.Now.AddDays(-1)
            };
            env.Context.Elections.Add(election);
            await env.Context.SaveChangesAsync();

            var cand = new Candidate { ElectionId = election.Id, FullName = "Ứng viên 1", DisplayOrder = 1 };
            env.Context.Candidates.Add(cand);
            await env.Context.SaveChangesAsync();

            env.Context.VoterTurnouts.Add(new VoterTurnout
            {
                ElectionId = election.Id,
                UserId = voter.Id,
                ReceiptCode = "RECEIPT_KEEP_SAFE"
            });
            env.Context.AnonymousVotes.Add(new AnonymousVote
            {
                ElectionId = election.Id,
                CandidateId = cand.Id,
                BallotHash = "hash"
            });
            await env.Context.SaveChangesAsync();

            var controller = CreateElectionsController(env);
            var result = await controller.DeleteConfirmed(election.Id) as RedirectToActionResult;

            Assert.NotNull(result);
            Assert.Equal("Details", result!.ActionName);
            // Election and votes must still exist intact!
            Assert.True(await env.Context.Elections.AnyAsync(e => e.Id == election.Id));
            Assert.True(await env.Context.VoterTurnouts.AnyAsync(vt => vt.ReceiptCode == "RECEIPT_KEEP_SAFE"));
        }

        [Fact]
        public async Task ElectionsController_ApproveAndTogglePause_EnforcesPendingStateAndLogsAudit()
        {
            using var env = await TestEnvironment.CreateAsync();
            var admin = await env.CreateUserAsync("admin.mod@voting.local", "CCCD700", "Admin");
            env.SetAuthenticatedPrincipal(admin, "Admin");

            var election = new Election
            {
                Title = "Kỳ thử nghiệm Duyệt & Tạm dừng",
                ApprovalStatus = ElectionApprovalStatus.Draft,
                Status = ElectionStatus.Draft,
                StartDate = VietnamTime.Now.AddHours(-1),
                EndDate = VietnamTime.Now.AddHours(4)
            };
            env.Context.Elections.Add(election);
            await env.Context.SaveChangesAsync();

            var controller = CreateElectionsController(env);

            // Cannot approve while still Draft (must be PendingApproval)
            await controller.ApproveElection(election.Id);
            Assert.Equal(ElectionApprovalStatus.Draft, (await env.Context.Elections.FindAsync(election.Id))!.ApprovalStatus);

            // Move to PendingApproval -> Approve succeeds
            election.ApprovalStatus = ElectionApprovalStatus.PendingApproval;
            await env.Context.SaveChangesAsync();

            await controller.ApproveElection(election.Id);
            var afterApprove = (await env.Context.Elections.FindAsync(election.Id))!;
            Assert.Equal(ElectionApprovalStatus.Approved, afterApprove.ApprovalStatus);
            Assert.Equal(ElectionStatus.Active, afterApprove.Status);

            // Toggle Pause -> Paused, then Toggle Pause again -> Active
            await controller.TogglePauseElection(election.Id);
            Assert.Equal(ElectionStatus.Paused, (await env.Context.Elections.FindAsync(election.Id))!.Status);

            await controller.TogglePauseElection(election.Id);
            Assert.Equal(ElectionStatus.Active, (await env.Context.Elections.FindAsync(election.Id))!.Status);

            var logs = await env.Context.AuditLogs.Select(a => a.Action).ToListAsync();
            Assert.Contains("APPROVE_ELECTION", logs);
            Assert.Contains("PAUSE_ELECTION", logs);
            Assert.Contains("RESUME_ELECTION", logs);
        }

        private static ElectionsController CreateElectionsController(TestEnvironment env)
        {
            var lifecycle = new ElectionLifecycleService(env.Context, env.UserManager, env.HttpContextAccessor);
            var cache = new MemoryCache(new MemoryCacheOptions());
            var ai = new AiBiographyService(new HttpClient(), new ConfigurationBuilder().Build(), cache, NullLogger<AiBiographyService>.Instance);
            var audit = new AuditLogService(env.Context, env.HttpContextAccessor);
            var controller = new ElectionsController(
                env.Context,
                env.UserManager,
                lifecycle,
                new NoOpHubContext(),
                ai,
                audit,
                cache);
            env.AttachControllerContext(controller);
            return controller;
        }

        private static byte[] BuildMinimalPdf(string contentText)
        {
            var obj1 = "1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n";
            var obj2 = "2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj\n";
            var stream = $"BT /F1 12 Tf 72 720 Td ({contentText}) Tj ET";
            var obj4 = $"4 0 obj\n<< /Length {stream.Length} >>\nstream\n{stream}\nendstream\nendobj\n";
            var obj3 = "3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>\nendobj\n";
            var obj5 = "5 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>\nendobj\n";
            var header = "%PDF-1.4\n";

            int o1 = header.Length;
            int o2 = o1 + obj1.Length;
            int o3 = o2 + obj2.Length;
            int o4 = o3 + obj3.Length;
            int o5 = o4 + obj4.Length;
            var body = header + obj1 + obj2 + obj3 + obj4 + obj5;
            int xrefPos = body.Length;

            var sb = new StringBuilder(body);
            sb.Append("xref\n0 6\n0000000000 65535 f \n");
            foreach (var offset in new[] { o1, o2, o3, o4, o5 })
            {
                sb.AppendFormat("{0:D10} 00000 n \n", offset);
            }
            sb.Append($"trailer\n<< /Size 6 /Root 1 0 R >>\nstartxref\n{xrefPos}\n%%EOF");
            return Encoding.ASCII.GetBytes(sb.ToString());
        }

        private sealed class NoOpHubContext : IHubContext<ElectionHub>
        {
            public IHubClients Clients { get; } = new NoOpHubClients();
            public IGroupManager Groups => throw new NotImplementedException();

            private sealed class NoOpHubClients : IHubClients
            {
                private static readonly IClientProxy Proxy = new NoOpClientProxy();
                public IClientProxy All => Proxy;
                public IClientProxy AllExcept(IReadOnlyList<string> excludedConnectionIds) => Proxy;
                public IClientProxy Client(string connectionId) => Proxy;
                public IClientProxy Clients(IReadOnlyList<string> connectionIds) => Proxy;
                public IClientProxy Group(string groupName) => Proxy;
                public IClientProxy GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => Proxy;
                public IClientProxy Groups(IReadOnlyList<string> groupNames) => Proxy;
                public IClientProxy User(string userId) => Proxy;
                public IClientProxy Users(IReadOnlyList<string> userIds) => Proxy;
            }

            private sealed class NoOpClientProxy : IClientProxy
            {
                public Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default)
                    => Task.CompletedTask;
            }
        }
    }
}

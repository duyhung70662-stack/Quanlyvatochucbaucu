using Microsoft.EntityFrameworkCore;
using Quanlyvatochucbaucu.Models;
using Quanlyvatochucbaucu.Services;
using Xunit;

namespace Quanlyvatochucbaucu.Tests
{
    public class DatabaseConstraintsAndAuditTests
    {
        [Fact]
        public void AnonymousVote_UsesRandomGuidPrimaryKey_AndContainsNoUserProperties()
        {
            var vote1 = new AnonymousVote { ElectionId = 1, CandidateId = 1 };
            var vote2 = new AnonymousVote { ElectionId = 1, CandidateId = 1 };

            Assert.NotEqual(Guid.Empty, vote1.Id);
            Assert.NotEqual(vote1.Id, vote2.Id);

            // Architectural invariant: AnonymousVote must NEVER contain UserId or User navigation
            var props = typeof(AnonymousVote).GetProperties().Select(p => p.Name).ToList();
            Assert.DoesNotContain("UserId", props, StringComparer.OrdinalIgnoreCase);
            Assert.DoesNotContain("User", props, StringComparer.OrdinalIgnoreCase);
        }

        [Fact]
        public async Task VoterTurnout_EnforcesUniqueElectionAndUser_AtDatabaseLevel()
        {
            using var env = await TestEnvironment.CreateAsync();
            var voter = await env.CreateUserAsync("uniquevoter@test.local", "CCCD100", "Voter");
            var election = new Election
            {
                Title = "Anti Double Vote DB Test",
                StartDate = VietnamTime.Now,
                EndDate = VietnamTime.Now.AddDays(1)
            };
            env.Context.Elections.Add(election);
            await env.Context.SaveChangesAsync();

            env.Context.VoterTurnouts.Add(new VoterTurnout
            {
                ElectionId = election.Id,
                UserId = voter.Id,
                ReceiptCode = "RECEIPT_ONE"
            });
            await env.Context.SaveChangesAsync();

            env.Context.VoterTurnouts.Add(new VoterTurnout
            {
                ElectionId = election.Id,
                UserId = voter.Id,
                ReceiptCode = "RECEIPT_TWO"
            });

            await Assert.ThrowsAsync<DbUpdateException>(() => env.Context.SaveChangesAsync());
        }

        [Fact]
        public async Task VoterTurnout_EnforcesUniqueReceiptCode_AtDatabaseLevel()
        {
            using var env = await TestEnvironment.CreateAsync();
            var voter1 = await env.CreateUserAsync("v1@test.local", "CCCD101", "Voter");
            var voter2 = await env.CreateUserAsync("v2@test.local", "CCCD102", "Voter");
            var election = new Election { Title = "Receipt Unique Test" };
            env.Context.Elections.Add(election);
            await env.Context.SaveChangesAsync();

            env.Context.VoterTurnouts.Add(new VoterTurnout
            {
                ElectionId = election.Id,
                UserId = voter1.Id,
                ReceiptCode = "SAME_RECEIPT_CODE"
            });
            await env.Context.SaveChangesAsync();

            env.Context.VoterTurnouts.Add(new VoterTurnout
            {
                ElectionId = election.Id,
                UserId = voter2.Id,
                ReceiptCode = "SAME_RECEIPT_CODE"
            });

            await Assert.ThrowsAsync<DbUpdateException>(() => env.Context.SaveChangesAsync());
        }

        [Fact]
        public async Task Candidate_EnforcesUniqueDisplayOrderPerElection()
        {
            using var env = await TestEnvironment.CreateAsync();
            var election = new Election { Title = "Order Unique Test" };
            env.Context.Elections.Add(election);
            await env.Context.SaveChangesAsync();

            env.Context.Candidates.Add(new Candidate
            {
                ElectionId = election.Id,
                FullName = "Candidate A",
                DisplayOrder = 1
            });
            await env.Context.SaveChangesAsync();

            env.Context.Candidates.Add(new Candidate
            {
                ElectionId = election.Id,
                FullName = "Candidate B",
                DisplayOrder = 1
            });

            await Assert.ThrowsAsync<DbUpdateException>(() => env.Context.SaveChangesAsync());
        }

        [Fact]
        public async Task ApplicationUser_EnforcesUniqueCitizenId()
        {
            using var env = await TestEnvironment.CreateAsync();
            await env.CreateUserAsync("first@test.local", "001200012345", "Voter");

            await Assert.ThrowsAsync<DbUpdateException>(async () =>
            {
                await env.CreateUserAsync("second@test.local", "001200012345", "Voter");
            });
        }

        [Fact]
        public async Task AuditLogService_RecordsActorIpActionAndDetails()
        {
            using var env = await TestEnvironment.CreateAsync();
            var admin = await env.CreateUserAsync("audit.admin@test.local", "CCCD199", "Admin");
            env.SetAuthenticatedPrincipal(admin, "Admin");

            var auditService = new AuditLogService(env.Context, env.HttpContextAccessor);
            await auditService.LogAsync("APPROVE_ELECTION", "Election", "42", "Phê duyệt kỳ bầu cử mẫu", admin.Id);

            var saved = await env.Context.AuditLogs.SingleAsync();
            Assert.Equal("APPROVE_ELECTION", saved.Action);
            Assert.Equal("Election", saved.EntityType);
            Assert.Equal("42", saved.EntityId);
            Assert.Equal("audit.admin@test.local", saved.ActorEmail);
            Assert.NotNull(saved.IpAddress);
        }
    }
}

using Quanlyvatochucbaucu.Models;
using Quanlyvatochucbaucu.Services;
using Xunit;

namespace Quanlyvatochucbaucu.Tests
{
    public class ElectionLifecycleAndSecurityTests
    {
        [Fact]
        public void VietnamTime_ToVietnamTime_ConvertsUtcAndSqlUnspecifiedUtcToPlus7()
        {
            var utc = new DateTime(2026, 12, 16, 10, 0, 0, DateTimeKind.Utc);
            var sqlUnspecifiedUtc = new DateTime(2026, 12, 16, 10, 0, 0, DateTimeKind.Unspecified);

            Assert.Equal(new DateTime(2026, 12, 16, 17, 0, 0), VietnamTime.ToVietnamTime(utc));
            Assert.Equal(new DateTime(2026, 12, 16, 17, 0, 0), VietnamTime.ToVietnamTime(sqlUnspecifiedUtc));
        }

        [Fact]
        public void VietnamTime_ToUnixTimeMilliseconds_MatchesUtcEpochWithoutHtmlEncodingBug()
        {
            // 2026-12-16 17:00:00 in UTC+7 == 2026-12-16 10:00:00 UTC
            var vnDate = new DateTime(2026, 12, 16, 17, 0, 0, DateTimeKind.Unspecified);
            var expectedMs = new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();

            Assert.Equal(expectedMs, VietnamTime.ToUnixTimeMilliseconds(vnDate));
        }

        [Fact]
        public void ComputeLifecycleStatus_UnapprovedElection_AlwaysRemainsDraft()
        {
            var now = VietnamTime.Now;
            var election = new Election
            {
                Title = "Pending Election",
                StartDate = now.AddHours(-2),
                EndDate = now.AddHours(2),
                ApprovalStatus = ElectionApprovalStatus.PendingApproval
            };

            Assert.Equal(ElectionStatus.Draft, election.ComputeLifecycleStatus(now));
            Assert.False(election.IsVotingOpen);
        }

        [Fact]
        public void ComputeLifecycleStatus_ApprovedElection_TransitionsCorrectly()
        {
            var baseTime = new DateTime(2026, 12, 16, 12, 0, 0);
            var election = new Election
            {
                Title = "Approved Lifecycle",
                StartDate = baseTime.AddHours(1),
                EndDate = baseTime.AddHours(5),
                ApprovalStatus = ElectionApprovalStatus.Approved,
                Status = ElectionStatus.Draft
            };

            // Before StartDate -> Draft
            Assert.Equal(ElectionStatus.Draft, election.ComputeLifecycleStatus(baseTime));

            // During window -> Active
            Assert.Equal(ElectionStatus.Active, election.ComputeLifecycleStatus(baseTime.AddHours(2)));

            // When explicitly Paused -> Paused
            election.Status = ElectionStatus.Paused;
            Assert.Equal(ElectionStatus.Paused, election.ComputeLifecycleStatus(baseTime.AddHours(2)));

            // Past EndDate -> Closed (even if previously Paused)
            Assert.Equal(ElectionStatus.Closed, election.ComputeLifecycleStatus(baseTime.AddHours(6)));
        }

        [Fact]
        public void ShouldHideResultsFromVoters_RespectsFlagAndClosedState()
        {
            var now = VietnamTime.Now;
            var election = new Election
            {
                Title = "Sealed Election",
                ApprovalStatus = ElectionApprovalStatus.Approved,
                HideLiveResultsUntilClosed = true,
                StartDate = now.AddHours(-1),
                EndDate = now.AddHours(2)
            };

            Assert.True(election.ShouldHideResultsFromVoters);

            election.EndDate = now.AddMinutes(-1);
            Assert.False(election.ShouldHideResultsFromVoters);
        }

        [Fact]
        public async Task CanUserAccessElection_PrivateElection_EnforcesStrictIsolation()
        {
            using var env = await TestEnvironment.CreateAsync();
            var service = new ElectionLifecycleService(env.Context, env.UserManager, env.HttpContextAccessor);

            var admin = await env.CreateUserAsync("admin@test.local", "CCCD001", "Admin");
            var owner = await env.CreateUserAsync("owner@test.local", "CCCD002", "Organizer");
            var invited = await env.CreateUserAsync("invited@test.local", "CCCD003", "Voter");
            var outsider = await env.CreateUserAsync("outsider@test.local", "CCCD004", "Voter");

            var privateElection = new Election
            {
                Title = "Private CNTT",
                IsPrivate = true,
                RoomPasscode = "PASS2026",
                OrganizerId = owner.Id,
                ApprovalStatus = ElectionApprovalStatus.Approved,
                StartDate = VietnamTime.Now.AddHours(-1),
                EndDate = VietnamTime.Now.AddHours(2),
                AllowedVoters = new List<ElectionAllowedVoter>
                {
                    new() { Identifier = "INVITED@TEST.LOCAL" }
                }
            };
            env.Context.Elections.Add(privateElection);
            await env.Context.SaveChangesAsync();

            Assert.False(await service.CanUserAccessElectionAsync(privateElection, null, isAdmin: false));
            Assert.False(await service.CanUserAccessElectionAsync(privateElection, outsider, isAdmin: false));
            Assert.True(await service.CanUserAccessElectionAsync(privateElection, invited, isAdmin: false));
            Assert.True(await service.CanUserAccessElectionAsync(privateElection, owner, isAdmin: false));
            Assert.True(await service.CanUserAccessElectionAsync(privateElection, admin, isAdmin: true));
        }

        [Fact]
        public async Task IsPrivateRoomUnlocked_RequiresPasscodeInSession_AndUnlocksCorrectly()
        {
            using var env = await TestEnvironment.CreateAsync();
            var service = new ElectionLifecycleService(env.Context, env.UserManager, env.HttpContextAccessor);

            var owner = await env.CreateUserAsync("owner2@test.local", "CCCD010", "Organizer");
            var voter = await env.CreateUserAsync("voter2@test.local", "CCCD011", "Voter");

            var election = new Election
            {
                Id = 99,
                Title = "Room With Passcode",
                IsPrivate = true,
                RoomPasscode = "SECRET99",
                OrganizerId = owner.Id,
                ApprovalStatus = ElectionApprovalStatus.Approved
            };

            // Owner & Admin bypass passcode
            Assert.True(service.IsPrivateRoomUnlocked(election, owner, isAdmin: false));
            Assert.True(service.IsPrivateRoomUnlocked(election, voter, isAdmin: true));

            // Voter initially locked
            Assert.False(service.IsPrivateRoomUnlocked(election, voter, isAdmin: false));

            // Mark unlocked in session
            service.MarkPrivateRoomUnlocked(election.Id, voter.Id);
            Assert.True(service.IsPrivateRoomUnlocked(election, voter, isAdmin: false));
        }

        [Fact]
        public async Task ValidateVotingEligibility_InvitedAdminInPrivateRoom_IsNotDeadlockedByPasscode()
        {
            using var env = await TestEnvironment.CreateAsync();
            var service = new ElectionLifecycleService(env.Context, env.UserManager, env.HttpContextAccessor);

            var admin = await env.CreateUserAsync("admin.invited@test.local", "CCCD020", "Admin");
            var owner = await env.CreateUserAsync("org20@test.local", "CCCD021", "Organizer");

            var election = new Election
            {
                Title = "Board Private Vote",
                IsPrivate = true,
                RoomPasscode = "BOARD2026",
                OrganizerId = owner.Id,
                ApprovalStatus = ElectionApprovalStatus.Approved,
                Status = ElectionStatus.Active,
                StartDate = VietnamTime.Now.AddHours(-1),
                EndDate = VietnamTime.Now.AddHours(3),
                AllowedVoters = new List<ElectionAllowedVoter>
                {
                    new() { Identifier = "CCCD020" }
                }
            };
            env.Context.Elections.Add(election);
            await env.Context.SaveChangesAsync();

            var (canVote, reason, _) = await service.ValidateVotingEligibilityAsync(election.Id, admin.Id);
            Assert.True(canVote, $"Expected invited Admin to vote without passcode deadlock, got: {reason}");
        }

        [Fact]
        public async Task ValidateVotingEligibility_PublicElection_EnforcesRolesVerificationAndSingleVote()
        {
            using var env = await TestEnvironment.CreateAsync();
            var service = new ElectionLifecycleService(env.Context, env.UserManager, env.HttpContextAccessor);

            var admin = await env.CreateUserAsync("adm@test.local", "CCCD030", "Admin");
            var unverified = await env.CreateUserAsync("pending@test.local", "CCCD031", "Voter", isVerified: false);
            var verified = await env.CreateUserAsync("ok@test.local", "CCCD032", "Voter", isVerified: true);

            var election = new Election
            {
                Title = "Public Election",
                IsPrivate = false,
                ApprovalStatus = ElectionApprovalStatus.Approved,
                Status = ElectionStatus.Active,
                StartDate = VietnamTime.Now.AddHours(-1),
                EndDate = VietnamTime.Now.AddHours(3)
            };
            env.Context.Elections.Add(election);
            await env.Context.SaveChangesAsync();

            // Admin cannot vote in public election
            var rAdmin = await service.ValidateVotingEligibilityAsync(election.Id, admin.Id);
            Assert.False(rAdmin.CanVote);

            // Unverified voter blocked
            var rUnverified = await service.ValidateVotingEligibilityAsync(election.Id, unverified.Id);
            Assert.False(rUnverified.CanVote);

            // Verified voter allowed
            var rVerified = await service.ValidateVotingEligibilityAsync(election.Id, verified.Id);
            Assert.True(rVerified.CanVote);

            // Record turnout -> second attempt blocked
            env.Context.VoterTurnouts.Add(new VoterTurnout
            {
                ElectionId = election.Id,
                UserId = verified.Id,
                ReceiptCode = Guid.NewGuid().ToString("N").ToUpperInvariant()
            });
            await env.Context.SaveChangesAsync();

            var rSecond = await service.ValidateVotingEligibilityAsync(election.Id, verified.Id);
            Assert.False(rSecond.CanVote);
        }

        [Fact]
        public async Task CheckCandidateLock_UnlocksOnlyDraftOrRejectedWithoutVotes()
        {
            using var env = await TestEnvironment.CreateAsync();
            var service = new ElectionLifecycleService(env.Context, env.UserManager, env.HttpContextAccessor);

            var election = new Election
            {
                Title = "Draft Election",
                ApprovalStatus = ElectionApprovalStatus.Draft,
                StartDate = VietnamTime.Now.AddHours(2),
                EndDate = VietnamTime.Now.AddHours(5)
            };
            env.Context.Elections.Add(election);
            await env.Context.SaveChangesAsync();

            var draftLock = await service.CheckCandidateLockAsync(election.Id);
            Assert.False(draftLock.IsLocked);

            election.ApprovalStatus = ElectionApprovalStatus.PendingApproval;
            await env.Context.SaveChangesAsync();

            var pendingLock = await service.CheckCandidateLockAsync(election.Id);
            Assert.True(pendingLock.IsLocked);
        }
    }
}

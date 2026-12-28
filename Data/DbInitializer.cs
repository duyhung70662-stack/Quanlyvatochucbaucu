using Microsoft.AspNetCore.Identity;
using Quanlyvatochucbaucu.Models;
using System.Security.Cryptography;
using System.Text;

namespace Quanlyvatochucbaucu.Data
{
    public static class DbInitializer
    {
        // Chạy tự động mỗi lần khởi động ứng dụng để đảm bảo có đủ Role, tài khoản mẫu và dữ liệu minh họa
        public static async Task InitializeAsync(IServiceProvider serviceProvider)
        {
            var context = serviceProvider.GetRequiredService<ApplicationDbContext>();
            var userManager = serviceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var roleManager = serviceProvider.GetRequiredService<RoleManager<IdentityRole>>();

            // 1. Tạo các vai trò (Roles)
            string[] roles = { "Admin", "Organizer", "Voter" };
            foreach (var role in roles)
            {
                if (!await roleManager.RoleExistsAsync(role))
                {
                    await roleManager.CreateAsync(new IdentityRole(role));
                }
            }

            // 2. Tạo tài khoản Quản trị viên (Admin)
            var adminEmail = "admin@voting.local";
            var adminUser = await userManager.FindByEmailAsync(adminEmail);
            if (adminUser == null)
            {
                adminUser = new ApplicationUser
                {
                    UserName = adminEmail,
                    Email = adminEmail,
                    EmailConfirmed = true,
                    FullName = "Ban Quản trị Hệ thống Bầu cử",
                    CitizenId = "001099000001",
                    Address = "Trung tâm Điều hành Bầu cử Quốc gia",
                    CreatedAt = DateTime.UtcNow,
                    IsActive = true,
                    IsVerified = true,
                    VerifiedAt = DateTime.UtcNow,
                    VerifiedBy = "Hệ thống"
                };
                var result = await userManager.CreateAsync(adminUser, "Admin@123456");
                if (result.Succeeded)
                {
                    await userManager.AddToRoleAsync(adminUser, "Admin");
                }
            }
            else if (!adminUser.IsVerified)
            {
                adminUser.IsVerified = true;
                adminUser.VerifiedAt ??= DateTime.UtcNow;
                adminUser.VerifiedBy ??= "Hệ thống";
                await userManager.UpdateAsync(adminUser);
            }

            // 3. Tạo các tài khoản Cử tri mẫu (Voter)
            var voter1Email = "voter1@voting.local";
            var voter1 = await userManager.FindByEmailAsync(voter1Email);
            if (voter1 == null)
            {
                voter1 = new ApplicationUser
                {
                    UserName = voter1Email,
                    Email = voter1Email,
                    EmailConfirmed = true,
                    FullName = "Nguyễn Văn Cử Tri",
                    CitizenId = "001099000002",
                    Address = "Phường Bến Nghé, Quận 1, TP. Hồ Chí Minh",
                    CreatedAt = DateTime.UtcNow,
                    IsActive = true,
                    IsVerified = true,
                    VerifiedAt = DateTime.UtcNow,
                    VerifiedBy = "Hệ thống"
                };
                var result = await userManager.CreateAsync(voter1, "Voter@123456");
                if (result.Succeeded)
                {
                    await userManager.AddToRoleAsync(voter1, "Voter");
                }
            }
            else if (!voter1.IsVerified)
            {
                voter1.IsVerified = true;
                voter1.VerifiedAt ??= DateTime.UtcNow;
                voter1.VerifiedBy ??= "Hệ thống";
                await userManager.UpdateAsync(voter1);
            }

            var voter2Email = "voter2@voting.local";
            var voter2 = await userManager.FindByEmailAsync(voter2Email);
            if (voter2 == null)
            {
                voter2 = new ApplicationUser
                {
                    UserName = voter2Email,
                    Email = voter2Email,
                    EmailConfirmed = true,
                    FullName = "Trần Thị Cử Tri",
                    CitizenId = "001099000003",
                    Address = "Phường Giảng Võ, Quận Ba Đình, Hà Nội",
                    CreatedAt = DateTime.UtcNow,
                    IsActive = true,
                    IsVerified = true,
                    VerifiedAt = DateTime.UtcNow,
                    VerifiedBy = "Hệ thống"
                };
                var result = await userManager.CreateAsync(voter2, "Voter@123456");
                if (result.Succeeded)
                {
                    await userManager.AddToRoleAsync(voter2, "Voter");
                }
            }
            else if (!voter2.IsVerified)
            {
                voter2.IsVerified = true;
                voter2.VerifiedAt ??= DateTime.UtcNow;
                voter2.VerifiedBy ??= "Hệ thống";
                await userManager.UpdateAsync(voter2);
            }

            // 3.5. Tạo tài khoản Ban Tổ chức đơn vị (Organizer) mẫu
            var organizerEmail = "organizer@voting.local";
            var organizerUser = await userManager.FindByEmailAsync(organizerEmail);
            if (organizerUser == null)
            {
                organizerUser = new ApplicationUser
                {
                    UserName = organizerEmail,
                    Email = organizerEmail,
                    EmailConfirmed = true,
                    FullName = "Bí thư Chi đoàn CNTT-K21",
                    CitizenId = "001099000010",
                    Address = "Lớp CNTT-K21 - Khoa Công nghệ Thông tin",
                    CreatedAt = DateTime.UtcNow,
                    IsActive = true,
                    IsVerified = true,
                    VerifiedAt = DateTime.UtcNow,
                    VerifiedBy = "Hệ thống"
                };
                var result = await userManager.CreateAsync(organizerUser, "Organizer@123456");
                if (result.Succeeded)
                {
                    await userManager.AddToRoleAsync(organizerUser, "Organizer");
                    await userManager.AddToRoleAsync(organizerUser, "Voter");
                }
            }
            else if (!await userManager.IsInRoleAsync(organizerUser, "Voter"))
            {
                await userManager.AddToRoleAsync(organizerUser, "Voter");
            }

            // Đảm bảo các kỳ bầu cử công khai cũ (trước khi có tính năng duyệt) đều ở trạng thái Approved
            var legacyPublicElections = context.Elections
                .Where(e => !e.IsPrivate && e.OrganizerId == null && e.ApprovalStatus == ElectionApprovalStatus.Draft)
                .ToList();
            if (legacyPublicElections.Any())
            {
                foreach (var e in legacyPublicElections)
                {
                    e.ApprovalStatus = ElectionApprovalStatus.Approved;
                    e.ApprovedAt ??= DateTime.UtcNow;
                    e.ApprovedBy ??= "Hệ thống";
                }
                await context.SaveChangesAsync();
            }

            // 4. Khởi tạo dữ liệu Kỳ bầu cử và Ứng cử viên mẫu nếu bảng còn trống
            if (!context.Elections.Any())
            {
                var election1 = new Election
                {
                    Title = "Bầu cử Đại biểu Hội đồng Nhân dân Khóa 2026 - 2031",
                    Description = "Cuộc bầu cử nhằm phát huy quyền làm chủ của nhân dân, lựa chọn những đại biểu tiêu biểu về đức, tài, xứng đáng đại diện cho ý chí và nguyện vọng của cử tri tại địa phương.",
                    StartDate = Services.VietnamTime.Now.AddDays(-2),
                    EndDate = Services.VietnamTime.Now.AddDays(7),
                    Status = ElectionStatus.Active,
                    ApprovalStatus = ElectionApprovalStatus.Approved,
                    ApprovedAt = DateTime.UtcNow,
                    ApprovedBy = "Hệ thống",
                    CreatedBy = "Ban Quản trị",
                    CreatedAt = DateTime.UtcNow
                };

                var election2 = new Election
                {
                    Title = "Bầu cử Ban Chấp hành Đoàn Thanh niên Nhiệm kỳ 2026",
                    Description = "Đại hội đại biểu đoàn viên thanh niên trí thức, bầu chọn những cán bộ Đoàn bản lĩnh, năng động, dám nghĩ dám làm vì thế hệ trẻ và công nghệ số.",
                    StartDate = Services.VietnamTime.Now.AddDays(-1),
                    EndDate = Services.VietnamTime.Now.AddDays(5),
                    Status = ElectionStatus.Active,
                    ApprovalStatus = ElectionApprovalStatus.Approved,
                    ApprovedAt = DateTime.UtcNow,
                    ApprovedBy = "Hệ thống",
                    CreatedBy = "Ban Quản trị",
                    CreatedAt = DateTime.UtcNow
                };

                var election3 = new Election
                {
                    Title = "Bầu chọn Doanh nghiệp Đổi mới Sáng tạo & Công nghệ Tiêu biểu 2026",
                    Description = "Chương trình vinh danh các doanh nghiệp tiên phong nghiên cứu, phát triển và thương mại hóa các giải pháp chuyển đổi số.",
                    StartDate = Services.VietnamTime.Now.AddDays(5),
                    EndDate = Services.VietnamTime.Now.AddDays(15),
                    Status = ElectionStatus.Draft,
                    ApprovalStatus = ElectionApprovalStatus.Approved,
                    ApprovedAt = DateTime.UtcNow,
                    ApprovedBy = "Hệ thống",
                    CreatedBy = "Ban Quản trị",
                    CreatedAt = DateTime.UtcNow
                };

                context.Elections.AddRange(election1, election2, election3);
                await context.SaveChangesAsync();

                var seedProfiles = GetEnrichedSeedProfiles();

                // Thêm ứng viên cho Kỳ bầu cử 1
                var candidate1 = new Candidate
                {
                    ElectionId = election1.Id,
                    FullName = "Nguyễn Hoàng Nam",
                    Organization = "Ủy ban Nhân dân Thành phố",
                    Biography = seedProfiles["Nguyễn Hoàng Nam"].Bio,
                    AiSummary = seedProfiles["Nguyễn Hoàng Nam"].Summary,
                    AiSummaryUpdatedAt = DateTime.UtcNow,
                    CampaignMessage = "Kiến tạo môi trường sống an lành, nâng cao chất lượng dịch vụ công và bảo vệ tối đa quyền lợi chính đáng của nhân dân.",
                    AvatarUrl = "https://images.unsplash.com/photo-1560250097-0b93528c311a?auto=format&fit=crop&w=400&q=80",
                    DisplayOrder = 1,
                    CreatedAt = DateTime.UtcNow
                };

                var candidate2 = new Candidate
                {
                    ElectionId = election1.Id,
                    FullName = "Trần Thị Bích Ngọc",
                    Organization = "Sở Giáo dục và Đào tạo",
                    Biography = seedProfiles["Trần Thị Bích Ngọc"].Bio,
                    AiSummary = seedProfiles["Trần Thị Bích Ngọc"].Summary,
                    AiSummaryUpdatedAt = DateTime.UtcNow,
                    CampaignMessage = "Đổi mới giáo dục là chìa khóa mở ra tương lai thịnh vượng cho con em và đất nước.",
                    AvatarUrl = "https://images.unsplash.com/photo-1573496359142-b8d87734a5a2?auto=format&fit=crop&w=400&q=80",
                    DisplayOrder = 2,
                    CreatedAt = DateTime.UtcNow
                };

                var candidate3 = new Candidate
                {
                    ElectionId = election1.Id,
                    FullName = "Lê Văn Hùng",
                    Organization = "Hiệp hội Doanh nghiệp Công nghệ Cao",
                    Biography = seedProfiles["Lê Văn Hùng"].Bio,
                    AiSummary = seedProfiles["Lê Văn Hùng"].Summary,
                    AiSummaryUpdatedAt = DateTime.UtcNow,
                    CampaignMessage = "Thúc đẩy hạ tầng công nghệ và kinh tế số để tạo hàng ngàn việc làm chất lượng cao cho người lao động.",
                    AvatarUrl = "https://images.unsplash.com/photo-1507003211169-0a1dd7228f2d?auto=format&fit=crop&w=400&q=80",
                    DisplayOrder = 3,
                    CreatedAt = DateTime.UtcNow
                };

                // Thêm ứng viên cho Kỳ bầu cử 2
                var candidate4 = new Candidate
                {
                    ElectionId = election2.Id,
                    FullName = "Phạm Minh Tuấn",
                    Organization = "Khoa Công nghệ Thông tin",
                    Biography = seedProfiles["Phạm Minh Tuấn"].Bio,
                    AiSummary = seedProfiles["Phạm Minh Tuấn"].Summary,
                    AiSummaryUpdatedAt = DateTime.UtcNow,
                    CampaignMessage = "Tuổi trẻ nhiệt huyết, xung kích chuyển đổi số và phụng sự cộng đồng.",
                    AvatarUrl = "https://images.unsplash.com/photo-1500648767791-00dcc994a43e?auto=format&fit=crop&w=400&q=80",
                    DisplayOrder = 1,
                    CreatedAt = DateTime.UtcNow
                };

                var candidate5 = new Candidate
                {
                    ElectionId = election2.Id,
                    FullName = "Hoàng Mai Chi",
                    Organization = "Khoa Kinh tế & Đối ngoại",
                    Biography = seedProfiles["Hoàng Mai Chi"].Bio,
                    AiSummary = seedProfiles["Hoàng Mai Chi"].Summary,
                    AiSummaryUpdatedAt = DateTime.UtcNow,
                    CampaignMessage = "Kết nối sức mạnh tập thể, tự tin hội nhập và vươn mình ra thế giới.",
                    AvatarUrl = "https://images.unsplash.com/photo-1580489944761-15a19d654956?auto=format&fit=crop&w=400&q=80",
                    DisplayOrder = 2,
                    CreatedAt = DateTime.UtcNow
                };

                context.Candidates.AddRange(candidate1, candidate2, candidate3, candidate4, candidate5);
                await context.SaveChangesAsync();

                // 5. Thử nghiệm mẫu: 1 cử tri đã bỏ phiếu (Anti-double vote + Secret Ballot)
                // Cử tri voter1 bỏ phiếu cho kỳ bầu cử 1
                if (voter1 != null)
                {
                    // A. Bảng ghi nhận lượt bầu cử (Anti-double vote) -> CHỈ LƯU voter1 + election1, KHÔNG LƯU ứng viên
                    var turnout = new VoterTurnout
                    {
                        ElectionId = election1.Id,
                        UserId = voter1.Id,
                        VotedAt = DateTime.UtcNow.AddHours(-1),
                        ReceiptCode = Guid.NewGuid().ToString("N").ToUpper()
                    };
                    context.VoterTurnouts.Add(turnout);

                    // B. Bảng phiếu bầu ẩn danh (Secret Ballot) -> LƯU kỳ bầu cử + ứng viên được chọn, TUYỆT ĐỐI KHÔNG LƯU UserId
                    using var sha = SHA256.Create();
                    var hashBytes = sha.ComputeHash(Encoding.UTF8.GetBytes(Guid.NewGuid().ToString()));
                    var hashString = BitConverter.ToString(hashBytes).Replace("-", "").ToLower();

                    var anonVote = new AnonymousVote
                    {
                        ElectionId = election1.Id,
                        CandidateId = candidate1.Id,
                        VotedAt = DateTime.UtcNow.AddHours(-1),
                        BallotHash = hashString
                    };
                    context.AnonymousVotes.Add(anonVote);

                    await context.SaveChangesAsync();
                }
            }

            // 6. Khởi tạo 1 cuộc bầu cử Private mẫu (Chờ Admin duyệt) để minh họa quy trình Ủy quyền
            if (organizerUser != null && !context.Elections.Any(e => e.IsPrivate))
            {
                var privateElection = new Election
                {
                    Title = "Bầu Ban cán sự lớp CNTT-K21 (Private)",
                    Description = "Cuộc bầu cử nội bộ dành riêng cho sinh viên lớp CNTT-K21 bầu chọn Lớp trưởng và Lớp phó nhiệm kỳ 2026 - 2027.",
                    StartDate = Services.VietnamTime.Now.AddMinutes(-10),
                    EndDate = Services.VietnamTime.Now.AddDays(3),
                    Status = ElectionStatus.Draft,
                    IsPrivate = true,
                    RoomPasscode = "CNTTK21@2026",
                    OrganizerId = organizerUser.Id,
                    ApprovalStatus = ElectionApprovalStatus.PendingApproval,
                    SubmittedForApprovalAt = DateTime.UtcNow,
                    CreatedBy = organizerUser.FullName,
                    CreatedAt = DateTime.UtcNow
                };

                context.Elections.Add(privateElection);
                await context.SaveChangesAsync();

                var privProfiles = GetEnrichedSeedProfiles();
                context.Candidates.AddRange(
                    new Candidate
                    {
                        ElectionId = privateElection.Id,
                        FullName = "Nguyễn Minh Khôi",
                        Organization = "Tổ 1 - CNTT-K21",
                        Biography = privProfiles["Nguyễn Minh Khôi"].Bio,
                        AiSummary = privProfiles["Nguyễn Minh Khôi"].Summary,
                        AiSummaryUpdatedAt = DateTime.UtcNow,
                        CampaignMessage = "Xây dựng tập thể CNTT-K21 đoàn kết, hỗ trợ nhau trong học tập và thực tập.",
                        DisplayOrder = 1,
                        CreatedAt = DateTime.UtcNow
                    },
                    new Candidate
                    {
                        ElectionId = privateElection.Id,
                        FullName = "Lê Thảo Vy",
                        Organization = "Tổ 2 - CNTT-K21",
                        Biography = privProfiles["Lê Thảo Vy"].Bio,
                        AiSummary = privProfiles["Lê Thảo Vy"].Summary,
                        AiSummaryUpdatedAt = DateTime.UtcNow,
                        CampaignMessage = "Kết nối thông tin nhanh chóng, tổ chức nhiều hoạt động học thuật thiết thực.",
                        DisplayOrder = 2,
                        CreatedAt = DateTime.UtcNow
                    }
                );

                // Chỉ thêm voter1@voting.local vào danh sách cử tri lớp CNTT-K21 (voter2 sẽ không thấy)
                context.ElectionAllowedVoters.Add(new ElectionAllowedVoter
                {
                    ElectionId = privateElection.Id,
                    Identifier = "VOTER1@VOTING.LOCAL",
                    Note = "Nguyễn Văn Cử Tri (Thành viên lớp CNTT-K21)",
                    AddedBy = organizerUser.Email,
                    AddedAt = DateTime.UtcNow
                });

                await context.SaveChangesAsync();
            }

            // Đảm bảo các cuộc bầu cử Private có sẵn trước đó đều có Mật khẩu phòng mặc định
            var privateWithoutPasscode = context.Elections
                .Where(e => e.IsPrivate && string.IsNullOrEmpty(e.RoomPasscode))
                .ToList();
            if (privateWithoutPasscode.Any())
            {
                foreach (var pe in privateWithoutPasscode)
                {
                    pe.RoomPasscode = "CNTTK21@2026";
                }
                await context.SaveChangesAsync();
            }

            // Nâng cấp tiểu sử dài chi tiết & điền sẵn AiSummary cho các ứng cử viên mẫu hiện có trong DB
            var enrichedProfiles = GetEnrichedSeedProfiles();

            var existingSeededCandidates = context.Candidates
                .Where(c => enrichedProfiles.Keys.Contains(c.FullName))
                .ToList();
            bool updatedAnyCandidate = false;
            foreach (var cand in existingSeededCandidates)
            {
                if (enrichedProfiles.TryGetValue(cand.FullName, out var profile))
                {
                    if (string.IsNullOrWhiteSpace(cand.Biography) || cand.Biography.Length < 300)
                    {
                        cand.Biography = profile.Bio;
                        updatedAnyCandidate = true;
                    }
                    if (string.IsNullOrWhiteSpace(cand.AiSummary))
                    {
                        cand.AiSummary = profile.Summary;
                        cand.AiSummaryUpdatedAt = DateTime.UtcNow;
                        updatedAnyCandidate = true;
                    }
                }
            }
            if (updatedAnyCandidate)
            {
                await context.SaveChangesAsync();
            }

            // Sửa dữ liệu mẫu cũ đã lưu sẵn trong DB (ảnh đại diện ứng viên nam & lỗi chính tả mô tả kỳ Đoàn Thanh niên)
            bool repairedSeedData = false;
            var namCandidate = context.Candidates.FirstOrDefault(c =>
                c.FullName == "Nguyễn Hoàng Nam" &&
                c.AvatarUrl != null &&
                c.AvatarUrl.Contains("photo-1534528741775-53994a69daeb"));
            if (namCandidate != null)
            {
                namCandidate.AvatarUrl = "https://images.unsplash.com/photo-1560250097-0b93528c311a?auto=format&fit=crop&w=400&q=80";
                repairedSeedData = true;
            }

            var typoElections = context.Elections
                .Where(e => e.Description != null && e.Description.Contains("đoàn tụ thanh niên trí thức"))
                .ToList();
            foreach (var te in typoElections)
            {
                te.Description = te.Description!.Replace("đoàn tụ thanh niên trí thức", "đoàn viên thanh niên trí thức");
                repairedSeedData = true;
            }

            if (repairedSeedData)
            {
                await context.SaveChangesAsync();
            }
        }

        // Tập dữ liệu tiểu sử đầy đủ + bản tóm tắt AI mẫu cho các ứng cử viên khởi tạo ban đầu
        private static Dictionary<string, (string Bio, string Summary)> GetEnrichedSeedProfiles()
        {
            return new Dictionary<string, (string Bio, string Summary)>(StringComparer.OrdinalIgnoreCase)
            {
                ["Nguyễn Hoàng Nam"] = (
                    "Học vấn & Đào tạo: Tốt nghiệp Cử nhân Luật Hành chính tại Trường Đại học Luật Hà Nội (2008), nhận bằng Thạc sĩ Quản lý Hành chính Công tại Học viện Hành chính Quốc gia (2013), hoàn thành chương trình Cao cấp Lý luận Chính trị và chứng chỉ Quản trị Đô thị Thông minh.\n\nQuá trình công tác: Từ năm 2009 đến 2015 công tác tại Phòng Tư pháp Quận với vai trò Chuyên viên pháp chế và tiếp công dân. Từ 2015 đến 2020 giữ chức Phó Trưởng phòng Quản lý Đô thị, trực tiếp tham mưu quy hoạch hạ tầng dân sinh và cải cách thủ tục hành chính một cửa. Từ 2020 đến nay là Ủy viên chuyên trách phụ trách mảng Pháp chế - An sinh cộng đồng tại Ủy ban Nhân dân Thành phố.\n\nThành tích nổi bật: Chủ trì số hóa 42 nhóm thủ tục hành chính cấp phường giúp rút ngắn 35% thời gian giải quyết hồ sơ cho người dân; đồng chủ nhiệm đề án mở rộng mạng lưới nhà sinh hoạt cộng đồng và điểm hỗ trợ pháp lý miễn phí cho người lao động thu nhập thấp.",
                    "- Học vấn & chuyên môn: Cử nhân Luật Hành chính (ĐH Luật Hà Nội), Thạc sĩ Quản lý Hành chính Công.\n- Kinh nghiệm & thành tích: Hơn 15 năm làm pháp chế và quản lý đô thị; chủ trì số hóa 42 nhóm thủ tục hành chính, giảm 35% thời gian xử lý hồ sơ.\n- Định hướng hành động: Nâng cao chất lượng dịch vụ công, cải thiện an sinh đô thị và bảo vệ quyền lợi hợp pháp của cử tri."
                ),
                ["Trần Thị Bích Ngọc"] = (
                    "Học vấn & Đào tạo: Cử nhân Sư phạm Toán (loại Giỏi, 2007), Thạc sĩ Lý luận và Phương pháp Dạy học (2011), Tiến sĩ Giáo dục học tại Trường Đại học Sư phạm Hà Nội (2017); đạt chứng chỉ Quản trị Chuyển đổi số trong Giáo dục.\n\nQuá trình công tác: Có 8 năm trực tiếp giảng dạy bậc THPT và bồi dưỡng học sinh giỏi trước khi chuyển sang công tác nghiên cứu và quản lý chuyên môn từ năm 2016. Hiện giữ cương vị Trưởng phòng Đổi mới Giáo dục & Học liệu Số tại Sở Giáo dục và Đào tạo.\n\nThành tích nổi bật: Chủ nhiệm 03 đề tài nghiên cứu khoa học cấp Thành phố về đánh giá năng lực học sinh và xây dựng kho học liệu mở; điều phối triển khai nền tảng học bạ số và lớp học kết nối tại hơn 120 trường phổ thông, đồng thời vận động quỹ học bổng thường niên hỗ trợ học sinh vùng ven.",
                    "- Học vấn & chuyên môn: Tiến sĩ Giáo dục học, chuyên ngành phương pháp giảng dạy và chuyển đổi số giáo dục.\n- Kinh nghiệm & thành tích: 8 năm giảng dạy THPT, hiện phụ trách Đổi mới Giáo dục; triển khai học bạ số và kho học liệu mở tại hơn 120 trường.\n- Định hướng hành động: Đẩy mạnh đổi mới phương pháp dạy học, thu hẹp khoảng cách số và mở rộng cơ hội tiếp cận giáo dục bình đẳng."
                ),
                ["Lê Văn Hùng"] = (
                    "Học vấn & Đào tạo: Kỹ sư Khoa học Máy tính tại Trường Đại học Bách khoa Hà Nội (2010), hoàn thành chương trình Thạc sĩ Quản trị Kinh doanh Công nghệ (EMBA) năm 2018.\n\nQuá trình công tác: Từ năm 2010 đến 2016 làm Kỹ sư trưởng phát triển hệ thống phần mềm doanh nghiệp. Năm 2016 đồng sáng lập công ty giải pháp điện toán đám mây và quản trị sản xuất cho doanh nghiệp vừa và nhỏ (SMEs). Từ năm 2021 đến nay là Phó Chủ tịch Hiệp hội Doanh nghiệp Công nghệ Cao phụ trách Kết nối Hệ sinh thái Khởi nghiệp.\n\nThành tích nổi bật: Trực tiếp tư vấn chuyển đổi số cho hơn 85 doanh nghiệp sản xuất và dịch vụ địa phương; tham gia tổ chuyên gia góp ý chính sách ưu đãi thuế, sandbox công nghệ tài chính và đào tạo nguồn nhân lực kỹ thuật số cho khu công nghiệp.",
                    "- Học vấn & chuyên môn: Kỹ sư Khoa học Máy tính (ĐH Bách khoa Hà Nội), Thạc sĩ Quản trị Kinh doanh Công nghệ.\n- Kinh nghiệm & thành tích: Phó Chủ tịch Hiệp hội Doanh nghiệp Công nghệ Cao; tư vấn chuyển đổi số cho hơn 85 doanh nghiệp vừa và nhỏ.\n- Định hướng hành động: Phát triển hạ tầng công nghệ, hỗ trợ doanh nghiệp đổi mới sáng tạo và mở rộng việc làm chất lượng cao."
                ),
                ["Phạm Minh Tuấn"] = (
                    "Học vấn & Đào tạo: Sinh viên năm 3 ngành Kỹ thuật Phần mềm, Khoa Công nghệ Thông tin; điểm trung bình tích lũy đạt 3.68/4.0, sở hữu chứng chỉ TOEIC 820 và hai chứng chỉ chuyên ngành về Phát triển Web & An toàn Thông tin.\n\nQuá trình hoạt động Đoàn - Hội: Tham gia Ban Chấp hành Liên Chi đoàn Khoa từ năm nhất, hiện là Phó Bí thư Chi đoàn phụ trách mảng Học thuật & Chuyển đổi số. Đồng thời là Chủ nhiệm Câu lạc bộ Lập trình Ứng dụng với hơn 180 thành viên sinh hoạt định kỳ.\n\nThành tích nổi bật: Đạt danh hiệu Sinh viên 5 Tốt cấp Trường hai năm liên tiếp; Trưởng ban Tổ chức 03 mùa Hackathon sinh viên và chuỗi workshop hướng dẫn kỹ năng số, tình nguyện hỗ trợ chuyển đổi số cho phường địa phương.",
                    "- Học vấn & chuyên môn: Sinh viên năm 3 Kỹ thuật Phần mềm (GPA 3.68/4.0), có nền tảng phát triển web và an toàn thông tin.\n- Kinh nghiệm & thành tích: Phó Bí thư Chi đoàn Khoa CNTT, Sinh viên 5 Tốt cấp Trường; tổ chức 3 mùa Hackathon và hoạt động hỗ trợ số.\n- Định hướng hành động: Thúc đẩy phong trào học thuật, ứng dụng công nghệ vào công tác Đoàn và kết nối tình nguyện cộng đồng."
                ),
                ["Hoàng Mai Chi"] = (
                    "Học vấn & Đào tạo: Sinh viên năm 3 chuyên ngành Kinh tế Quốc tế, Khoa Kinh tế & Đối ngoại; điểm tích lũy 3.74/4.0, thành thạo tiếng Anh (IELTS 7.5) và giao tiếp cơ bản tiếng Nhật (N4).\n\nQuá trình hoạt động Đoàn - Hội: Hiện là Ủy viên Ban Chấp hành Đoàn Trường phụ trách Ban Đối ngoại & Tình nguyện Xanh. Tham gia điều phối mạng lưới cộng tác viên sinh viên hỗ trợ tiếp đón các đoàn giao lưu học thuật quốc tế.\n\nThành tích nổi bật: Là đại biểu Thanh niên Việt Nam tham dự Diễn đàn Giao lưu Thanh niên ASEAN - Nhật Bản năm 2025; tác giả dự án 'Khuôn viên Xanh - Không Rác Thải Nhựa' giúp thu gom và tái chế hơn 1,2 tấn rác nhựa trong trường học, đồng thời tổ chức nhiều buổi tọa đàm kỹ năng hội nhập nghề nghiệp.",
                    "- Học vấn & chuyên môn: Sinh viên năm 3 Kinh tế Quốc tế (GPA 3.74/4.0), đạt IELTS 7.5 và chứng chỉ tiếng Nhật N4.\n- Kinh nghiệm & thành tích: Ủy viên BCH Đoàn Trường, đại biểu Diễn đàn ASEAN - Nhật Bản 2025; khởi xướng dự án tái chế thu gom 1,2 tấn nhựa.\n- Định hướng hành động: Tăng cường giao lưu đối ngoại thanh niên, phát triển hoạt động bảo vệ môi trường và kỹ năng hội nhập."
                ),
                ["Nguyễn Minh Khôi"] = (
                    "Học vấn & Chuyên môn: Sinh viên năm 3 lớp CNTT-K21, điểm trung bình tích lũy 3.70/4.0, đạt học bổng khuyến khích học tập 4 học kỳ liên tiếp; hoàn thành các môn nền tảng Cấu trúc dữ liệu, Cơ sở dữ liệu và Lập trình Web.\n\nKinh nghiệm & Hoạt động lớp: Đảm nhiệm vai trò Tổ trưởng học tập Tổ 1 từ năm nhất, phụ trách nhóm ôn thi cuối kỳ cho sinh viên trong lớp và điều phối chia sẻ tài liệu bài giảng, bài tập lớn.\n\nThành tích & Định hướng: Giải Ba cuộc thi Lập trình Thuật toán cấp Khoa 2025; định hướng xây dựng kho tài liệu môn học chung của CNTT-K21, tổ chức các buổi chia sẻ kinh nghiệm thực tập doanh nghiệp cho thành viên lớp.",
                    "- Học vấn & chuyên môn: Sinh viên năm 3 CNTT-K21 (GPA 3.70/4.0), đạt học bổng 4 học kỳ liên tiếp.\n- Kinh nghiệm & thành tích: Tổ trưởng học tập Tổ 1, điều phối nhóm ôn thi và kho tài liệu; Giải Ba Lập trình Thuật toán cấp Khoa 2025.\n- Định hướng hành động: Chuẩn hóa kho tài liệu học tập chung và tăng cường chia sẻ cơ hội thực tập cho lớp."
                ),
                ["Lê Thảo Vy"] = (
                    "Học vấn & Chuyên môn: Sinh viên năm 3 lớp CNTT-K21, điểm trung bình tích lũy 3.64/4.0, chuyên sâu phân tích dữ liệu và phát triển ứng dụng web; chứng chỉ tiếng Anh B2.\n\nKinh nghiệm & Hoạt động lớp: Phó Bí thư Chi đoàn lớp CNTT-K21 từ năm hai và thành viên Câu lạc bộ Nghiên cứu Khoa học Khoa CNTT; phụ trách kênh thông báo học vụ, điểm rèn luyện và kết nối cố vấn học tập.\n\nThành tích & Định hướng: Đồng tác giả 01 báo cáo khoa học sinh viên cấp Khoa năm 2025 và điều phối thành công 04 hội thảo định hướng đồ án chuyên ngành; định hướng minh bạch thông tin lớp học và tổ chức nhiều sinh hoạt học thuật gắn kết.",
                    "- Học vấn & chuyên môn: Sinh viên năm 3 CNTT-K21 (GPA 3.64/4.0), định hướng phân tích dữ liệu và web, tiếng Anh B2.\n- Kinh nghiệm & thành tích: Phó Bí thư Chi đoàn lớp, thành viên CLB NCKH; đồng tác giả 1 báo cáo khoa học sinh viên 2025.\n- Định hướng hành động: Cập nhật thông tin học vụ kịp thời và tổ chức các buổi sinh hoạt học thuật, định hướng đồ án."
                )
            };
        }
    }
}

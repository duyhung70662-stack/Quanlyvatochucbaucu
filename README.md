# Vote Portal — Hệ Thống Quản Lý & Tổ Chức Bầu Cử Điện Tử

Nền tảng bầu cử trực tuyến xây dựng trên **ASP.NET Core MVC (.NET 9)**, **Entity Framework Core 9**, **MS SQL Server**, **SignalR Real-time** và **Gemini AI**.

## Tính năng nổi bật

- **Phân quyền lai 3 lớp (RBAC + Ownership + ABAC):**
  - `Admin`: Xác minh CCCD cử tri, cấp/thu hồi quyền `Organizer`, phê duyệt/từ chối/tạm dừng cuộc bầu cử, xem Nhật ký kiểm toán (`AuditLogs`).
  - `Organizer`: Tạo cuộc bầu cử công khai hoặc phòng phiếu kín nội bộ (`Private Election`), quản lý ứng cử viên, nạp danh sách cử tri được mời và đặt `RoomPasscode`.
  - `Voter`: Xem hồ sơ, so sánh ứng viên, bỏ phiếu ẩn danh và tra cứu biên nhận điện tử.
- **Bỏ phiếu kín tách bảng đôi (Dual-Table Secret Ballot):**
  - `VoterTurnouts`: Điểm danh chống bầu trùng (Unique `ElectionId + UserId`), cấp mã biên nhận duy nhất (`ReceiptCode`) kèm mã **QR** để tự kiểm chứng tại `/Elections/VerifyReceipt`.
  - `AnonymousVotes`: Hòm phiếu ẩn danh dùng khóa chính `Guid` ngẫu nhiên, làm mờ thời gian về khung giờ và mã băm `SHA-256`, **không lưu `UserId`**.
- **Phòng phiếu kín nội bộ (Private Election):** Cô lập tuyệt đối danh sách cử tri (`ElectionAllowedVoters`), yêu cầu mở khóa 2 lớp bằng `RoomPasscode` và giới hạn tốc độ (`Rate Limiting`) chống dò mật khẩu.
- **Real-time & Biểu đồ:** Cập nhật kết quả trực tiếp qua **SignalR** (`/electionHub`) + **Chart.js** (có tùy chọn *Niêm phong kết quả chi tiết cho đến khi đóng hòm phiếu*).
- **Trợ lý Gemini AI trung lập (Pre-generate & Cache):**
  - Tóm tắt hồ sơ ứng cử viên 3 ý trung lập, hỗ trợ đọc trực tiếp CV **PDF** bằng `UglyToad.PdfPig`.
  - Đối chiếu song song 2 ứng cử viên và **Chatbot AI nổi** giới hạn ngữ cảnh theo đúng quyền truy cập của người dùng.
- **Quản lý vận hành:** Chuẩn hóa giờ Việt Nam (`UTC+07:00`), xuất biên bản kiểm phiếu chuẩn in **PDF** và tải **CSV/Excel** (UTF-8 BOM), giao diện hỗ trợ **Light/Dark Mode**.
- **Kiểm thử tự động:** Project `Quanlyvatochucbaucu.Tests` (`xUnit` + SQLite In-Memory) kiểm thử toàn diện phân quyền, bỏ phiếu kín, ràng buộc DB, PDF/AI và nghiệp vụ vòng đời.

## Hướng dẫn chạy cục bộ

1. Mở `Quanlyvatochucbaucu.sln` bằng **Visual Studio 2022** (yêu cầu .NET 9 SDK & SQL Server LocalDB).
2. *(Tùy chọn cho tính năng Gemini AI)* Cấu hình API Key bằng User Secrets:
   ```powershell
   dotnet user-secrets set "GeminiAi:ApiKey" "YOUR_GEMINI_API_KEY" --project Quanlyvatochucbaucu.csproj
   ```
   Hoặc đặt biến môi trường `GEMINI_API_KEY`.
3. Bấm **F5** (hoặc `dotnet run`) — hệ thống sẽ tự động chạy EF Core Migrations và khởi tạo dữ liệu mẫu.
4. Chạy bộ kiểm thử tự động:
   ```powershell
   dotnet test Quanlyvatochucbaucu.sln
   ```

## Tài khoản mẫu (Development)

| Vai trò | Email | Mật khẩu |
| :--- | :--- | :--- |
| **Admin** | `admin@voting.local` | `Admin@123456` |
| **Organizer** | `organizer@voting.local` | `Organizer@123456` |
| **Cử tri 1** *(trong DS Private CNTT-K21)* | `voter1@voting.local` | `Voter@123456` |
| **Cử tri 2** *(ngoài DS Private CNTT-K21)* | `voter2@voting.local` | `Voter@123456` |

- **Passcode phòng Private mẫu (`CNTT-K21`):** `CNTTK21@2026`

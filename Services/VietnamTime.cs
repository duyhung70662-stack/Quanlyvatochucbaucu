namespace Quanlyvatochucbaucu.Services
{
    /// <summary>
    /// Chuẩn hóa giờ Việt Nam (UTC+07:00) độc lập với múi giờ hệ điều hành của Server Hosting (Châu Âu / Mỹ / UTC).
    /// </summary>
    public static class VietnamTime
    {
        // Độ lệch múi giờ Việt Nam (UTC+7)
        private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

        // Lấy thời điểm hiện tại theo giờ Việt Nam (không phụ thuộc múi giờ máy chủ VPS/hosting)
        public static DateTime Now => DateTime.SpecifyKind(DateTime.UtcNow.Add(VietnamOffset), DateTimeKind.Unspecified);

        /// <summary>
        /// Chuyển mốc giờ UTC (bao gồm cả cột datetime2 EF Core đọc từ SQL Server với Kind = Unspecified) sang giờ Việt Nam (UTC+07:00).
        /// </summary>
        public static DateTime ToVietnamTime(DateTime utcFromDbOrMemory)
        {
            // Quy đổi theo Kind: nếu là giờ Local của server thì chuyển về UTC trước rồi cộng 7 tiếng
            return utcFromDbOrMemory.Kind switch
            {
                DateTimeKind.Local => DateTime.SpecifyKind(utcFromDbOrMemory.ToUniversalTime().Add(VietnamOffset), DateTimeKind.Unspecified),
                _ => DateTime.SpecifyKind(utcFromDbOrMemory.Add(VietnamOffset), DateTimeKind.Unspecified)
            };
        }

        /// <summary>
        /// Chuyển mốc giờ Việt Nam (UTC+07:00) sang Unix Timestamp (milliseconds) thuần số nguyên cho JavaScript (tránh lỗi Razor mã hóa ký tự '+' thành '&#x2B;').
        /// </summary>
        public static long ToUnixTimeMilliseconds(DateTime vietnamDateTime)
        {
            // Trả về số mili-giây Unix để bộ đếm ngược JavaScript trên giao diện không bị lỗi NaN
            var unspecified = DateTime.SpecifyKind(vietnamDateTime, DateTimeKind.Unspecified);
            return new DateTimeOffset(unspecified, VietnamOffset).ToUnixTimeMilliseconds();
        }
    }
}

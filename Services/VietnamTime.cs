namespace Quanlyvatochucbaucu.Services
{
    /// <summary>
    /// Chuẩn hóa giờ Việt Nam (UTC+07:00) độc lập với múi giờ hệ điều hành của Server Hosting (Châu Âu / Mỹ / UTC).
    /// </summary>
    public static class VietnamTime
    {
        private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

        public static DateTime Now => DateTime.SpecifyKind(DateTime.UtcNow.Add(VietnamOffset), DateTimeKind.Unspecified);

        /// <summary>
        /// Chuyển mốc giờ UTC (bao gồm cả cột datetime2 EF Core đọc từ SQL Server với Kind = Unspecified) sang giờ Việt Nam (UTC+07:00).
        /// </summary>
        public static DateTime ToVietnamTime(DateTime utcFromDbOrMemory)
        {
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
            var unspecified = DateTime.SpecifyKind(vietnamDateTime, DateTimeKind.Unspecified);
            return new DateTimeOffset(unspecified, VietnamOffset).ToUnixTimeMilliseconds();
        }
    }
}

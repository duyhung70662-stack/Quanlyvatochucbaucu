using Microsoft.EntityFrameworkCore;

namespace Quanlyvatochucbaucu.Models.ViewModels
{
    public class PaginatedList<T> : List<T>
    {
        public int PageIndex { get; }
        public int TotalPages { get; }
        public int TotalCount { get; }
        public int PageSize { get; }

        public PaginatedList(IEnumerable<T> items, int count, int pageIndex, int pageSize)
        {
            TotalCount = count;
            PageSize = pageSize;
            TotalPages = Math.Max(1, (int)Math.Ceiling(count / (double)pageSize));
            PageIndex = Math.Clamp(pageIndex, 1, TotalPages);
            AddRange(items);
        }

        public bool HasPreviousPage => PageIndex > 1;
        public bool HasNextPage => PageIndex < TotalPages;

        public static PaginatedList<T> CreateFromList(IReadOnlyList<T> source, int pageIndex, int pageSize)
        {
            var count = source.Count;
            var totalPages = Math.Max(1, (int)Math.Ceiling(count / (double)pageSize));
            var safePage = Math.Clamp(pageIndex, 1, totalPages);
            var items = source.Skip((safePage - 1) * pageSize).Take(pageSize).ToList();
            return new PaginatedList<T>(items, count, safePage, pageSize);
        }

        public static async Task<PaginatedList<T>> CreateAsync(IQueryable<T> source, int pageIndex, int pageSize)
        {
            var count = await source.CountAsync();
            var totalPages = Math.Max(1, (int)Math.Ceiling(count / (double)pageSize));
            var safePage = Math.Clamp(pageIndex, 1, totalPages);
            var items = await source.Skip((safePage - 1) * pageSize).Take(pageSize).ToListAsync();
            return new PaginatedList<T>(items, count, safePage, pageSize);
        }
    }

    public class VerifyReceiptViewModel
    {
        public string? QueryCode { get; set; }
        public bool Searched { get; set; }
        public bool Found { get; set; }
        public string? ReceiptCode { get; set; }
        public int? ElectionId { get; set; }
        public string? ElectionTitle { get; set; }
        public bool IsPrivateElection { get; set; }
        public ElectionStatus? ElectionStatus { get; set; }
        public DateTime? VotedAtVietnam { get; set; }
        public string? MaskedVoterHint { get; set; }
    }

    public class ProfileViewModel
    {
        public string FullName { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string CitizenId { get; set; } = string.Empty;
        public string? Address { get; set; }
        public bool IsVerified { get; set; }
        public bool IsActive { get; set; }
        public DateTime CreatedAt { get; set; }
        public IList<string> Roles { get; set; } = new List<string>();
        public List<UserVoteReceiptItem> VoteHistory { get; set; } = new();
    }

    public class UserVoteReceiptItem
    {
        public int ElectionId { get; set; }
        public string ElectionTitle { get; set; } = string.Empty;
        public bool IsPrivate { get; set; }
        public DateTime VotedAtVietnam { get; set; }
        public string ReceiptCode { get; set; } = string.Empty;
        public ElectionStatus EffectiveStatus { get; set; }
    }

    public class ChangePasswordViewModel
    {
        [System.ComponentModel.DataAnnotations.Required(ErrorMessage = "Vui lòng nhập mật khẩu hiện tại")]
        [System.ComponentModel.DataAnnotations.DataType(System.ComponentModel.DataAnnotations.DataType.Password)]
        public string CurrentPassword { get; set; } = string.Empty;

        [System.ComponentModel.DataAnnotations.Required(ErrorMessage = "Vui lòng nhập mật khẩu mới")]
        [System.ComponentModel.DataAnnotations.StringLength(100, MinimumLength = 6, ErrorMessage = "Mật khẩu mới phải từ 6 ký tự trở lên")]
        [System.ComponentModel.DataAnnotations.DataType(System.ComponentModel.DataAnnotations.DataType.Password)]
        public string NewPassword { get; set; } = string.Empty;

        [System.ComponentModel.DataAnnotations.DataType(System.ComponentModel.DataAnnotations.DataType.Password)]
        [System.ComponentModel.DataAnnotations.Compare("NewPassword", ErrorMessage = "Mật khẩu xác nhận không trùng khớp")]
        public string ConfirmNewPassword { get; set; } = string.Empty;
    }
}

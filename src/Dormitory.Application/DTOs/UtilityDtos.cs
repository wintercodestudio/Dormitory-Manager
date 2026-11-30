using Dormitory.Core.Enums;

namespace Dormitory.Application.DTOs;

/// <summary>
/// Một dòng chi tiết tiền điện/nước theo một bậc giá
/// </summary>
/// <param name="TierNumber">Số thứ tự bậc</param>
/// <param name="FromUnit">Cận dưới của bậc (không bao gồm)</param>
/// <param name="ToUnit">Cận trên của bậc (bao gồm); null nếu không giới hạn</param>
/// <param name="Units">Số đơn vị tiêu thụ rơi vào bậc</param>
/// <param name="UnitPrice">Đơn giá của bậc (VND / đơn vị)</param>
/// <param name="Amount">Thành tiền của bậc, chưa làm tròn (VND)</param>
public record TierChargeLine(
    int TierNumber,
    decimal FromUnit,
    decimal? ToUnit,
    decimal Units,
    decimal UnitPrice,
    decimal Amount);

/// <summary>
/// Kết quả tính tiền một loại tiện ích theo biểu giá
/// </summary>
public class TariffCalculationResult
{
    /// <summary>
    /// Loại tiện ích (điện / nước)
    /// </summary>
    public UtilityType Type { get; init; }

    /// <summary>
    /// ID biểu giá đã áp dụng
    /// </summary>
    public int TariffId { get; init; }

    /// <summary>
    /// Tên biểu giá đã áp dụng
    /// </summary>
    public string TariffName { get; init; } = string.Empty;

    /// <summary>
    /// Số đơn vị tiêu thụ đầu vào
    /// </summary>
    public decimal Usage { get; init; }

    /// <summary>
    /// Tổng thành tiền, đã làm tròn tới đồng (VND)
    /// </summary>
    public decimal TotalAmount { get; init; }

    /// <summary>
    /// Chi tiết thành tiền theo từng bậc (bỏ các bậc không có tiêu thụ)
    /// </summary>
    public IReadOnlyList<TierChargeLine> Lines { get; init; } = Array.Empty<TierChargeLine>();
}

/// <summary>
/// DTO một bậc giá
/// </summary>
public class TariffTierDto
{
    public int TierNumber { get; set; }
    public decimal FromUnit { get; set; }
    public decimal? ToUnit { get; set; }
    public decimal UnitPrice { get; set; }
}

/// <summary>
/// DTO biểu giá điện nước hiển thị trên giao diện
/// </summary>
public class UtilityTariffDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public UtilityType Type { get; set; }
    public bool IsTiered { get; set; }
    public decimal FlatRate { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
    public List<TariffTierDto> Tiers { get; set; } = new();
}

/// <summary>
/// Yêu cầu tạo mới (Id = null) hoặc cập nhật biểu giá
/// </summary>
public class SaveUtilityTariffRequest
{
    public int? Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public UtilityType Type { get; set; }
    public bool IsTiered { get; set; }
    public decimal FlatRate { get; set; }
    public List<TariffTierDto> Tiers { get; set; } = new();
}

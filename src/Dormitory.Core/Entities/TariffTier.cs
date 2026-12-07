namespace Dormitory.Core.Entities;

/// <summary>
/// Một bậc giá trong biểu giá lũy tiến. Bậc bao phủ khoảng nửa mở (FromUnit, ToUnit]
/// </summary>
public class TariffTier
{
    /// <summary>
    /// Khóa chính bậc giá
    /// </summary>
    public int Id { get; set; }

    /// <summary>
    /// ID biểu giá chứa bậc này
    /// </summary>
    public int UtilityTariffId { get; set; }

    /// <summary>
    /// Biểu giá chứa bậc này
    /// </summary>
    public UtilityTariff? UtilityTariff { get; set; }

    /// <summary>
    /// Số thứ tự bậc (1, 2, 3...)
    /// </summary>
    public int TierNumber { get; set; }

    /// <summary>
    /// Cận dưới của bậc (không bao gồm), bằng cận trên của bậc liền trước; bậc 1 bắt đầu từ 0
    /// </summary>
    public decimal FromUnit { get; set; }

    /// <summary>
    /// Cận trên của bậc (bao gồm); null nếu là bậc cuối không giới hạn
    /// </summary>
    public decimal? ToUnit { get; set; }

    /// <summary>
    /// Đơn giá của bậc (VND / đơn vị)
    /// </summary>
    public decimal UnitPrice { get; set; }
}

using Dormitory.Core.Enums;

namespace Dormitory.Core.Entities;

/// <summary>
/// Thực thể biểu giá điện hoặc nước (đồng giá hoặc lũy tiến bậc thang)
/// </summary>
public class UtilityTariff
{
    /// <summary>
    /// Khóa chính biểu giá
    /// </summary>
    public int Id { get; set; }

    /// <summary>
    /// Tên biểu giá (Ví dụ: "Điện sinh hoạt bậc thang 2026")
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Loại tiện ích áp dụng biểu giá (điện / nước)
    /// </summary>
    public UtilityType Type { get; set; }

    /// <summary>
    /// true: tính lũy tiến theo các bậc trong <see cref="Tiers"/>; false: tính đồng giá theo <see cref="FlatRate"/>
    /// </summary>
    public bool IsTiered { get; set; } = true;

    /// <summary>
    /// Đơn giá đồng giá (VND / đơn vị) khi <see cref="IsTiered"/> = false
    /// </summary>
    public decimal FlatRate { get; set; }

    /// <summary>
    /// Biểu giá đang được áp dụng. Mỗi loại tiện ích chỉ có tối đa một biểu giá hoạt động
    /// </summary>
    public bool IsActive { get; set; } = true;

    /// <summary>
    /// Thời điểm tạo biểu giá (UTC)
    /// </summary>
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Danh sách các bậc giá lũy tiến
    /// </summary>
    public ICollection<TariffTier> Tiers { get; set; } = new List<TariffTier>();
}

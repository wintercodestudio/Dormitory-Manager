using Dormitory.Application.DTOs;
using Dormitory.Core.Entities;

namespace Dormitory.Application.Interfaces;

/// <summary>
/// Dịch vụ tính tiền điện nước theo biểu giá đồng giá hoặc lũy tiến bậc thang (thuần, không truy cập CSDL)
/// </summary>
public interface ITariffCalculationService
{
    /// <summary>
    /// Tính thành tiền cho số đơn vị tiêu thụ theo biểu giá.
    /// Ném <see cref="ArgumentOutOfRangeException"/> nếu <paramref name="usage"/> âm,
    /// <see cref="InvalidOperationException"/> nếu biểu giá không hợp lệ
    /// </summary>
    TariffCalculationResult Calculate(decimal usage, UtilityTariff tariff);

    /// <summary>
    /// Kiểm tra cấu hình biểu giá; trả về danh sách lỗi tiếng Việt (rỗng nếu hợp lệ)
    /// </summary>
    IReadOnlyList<string> ValidateTariff(UtilityTariff tariff);
}

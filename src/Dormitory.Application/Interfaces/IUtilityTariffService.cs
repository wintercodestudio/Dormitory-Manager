using Dormitory.Application.DTOs;
using Dormitory.Core.Enums;

namespace Dormitory.Application.Interfaces;

/// <summary>
/// Dịch vụ quản lý biểu giá điện nước
/// </summary>
public interface IUtilityTariffService
{
    /// <summary>
    /// Lấy danh sách biểu giá (lọc theo loại nếu có), biểu giá đang hoạt động đứng đầu mỗi loại
    /// </summary>
    Task<List<UtilityTariffDto>> GetTariffsAsync(UtilityType? type = null);

    /// <summary>
    /// Lấy biểu giá đang hoạt động của một loại tiện ích; null nếu chưa có
    /// </summary>
    Task<UtilityTariffDto?> GetActiveTariffAsync(UtilityType type);

    /// <summary>
    /// Tạo mới (Id = null) hoặc cập nhật biểu giá. Không tự kích hoạt biểu giá mới.
    /// Ném <see cref="ArgumentException"/> nếu dữ liệu không hợp lệ, <see cref="KeyNotFoundException"/> nếu không tìm thấy
    /// </summary>
    Task<UtilityTariffDto> SaveTariffAsync(SaveUtilityTariffRequest request);

    /// <summary>
    /// Kích hoạt biểu giá và tắt các biểu giá cùng loại khác trong một transaction
    /// </summary>
    Task ActivateTariffAsync(int tariffId);

    /// <summary>
    /// Xóa biểu giá; false nếu không tồn tại. Không cho xóa biểu giá đang hoạt động (<see cref="InvalidOperationException"/>)
    /// </summary>
    Task<bool> DeleteTariffAsync(int tariffId);
}

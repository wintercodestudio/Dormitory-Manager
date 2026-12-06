using Dormitory.Application.DTOs;

namespace Dormitory.Application.Interfaces;

/// <summary>
/// Quản lý bản ghi chỉ số công tơ điện nước theo kỳ (Phase 11)
/// </summary>
public interface IMeterReadingService
{
    /// <summary>
    /// Lấy danh sách bản ghi chỉ số của một kỳ, có thể lọc theo tòa và chỉ lấy dòng có cảnh báo đột biến
    /// </summary>
    Task<List<MeterReadingDto>> GetReadingsAsync(int month, int year, string? building = null, bool anomaliesOnly = false);

    /// <summary>
    /// Đề xuất chỉ số cũ (đầu kỳ) cho mọi phòng; khóa là RoomId
    /// </summary>
    Task<Dictionary<int, PreviousMeterIndex>> GetPreviousIndicesAsync(int month, int year);

    /// <summary>
    /// Ghi chỉ số một phòng (tạo mới hoặc ghi đè bản ghi chưa lập hóa đơn), tự tính cảnh báo đột biến.
    /// Dữ liệu sai → <see cref="ArgumentException"/>; phòng không tồn tại → <see cref="KeyNotFoundException"/>;
    /// bản ghi kỳ này đã lập hóa đơn → <see cref="InvalidOperationException"/>
    /// </summary>
    Task<MeterReadingDto> UpsertReadingAsync(UpsertMeterReadingRequest request);

    /// <summary>
    /// Xóa bản ghi chỉ số; không tồn tại → false; đã lập hóa đơn → <see cref="InvalidOperationException"/>
    /// </summary>
    Task<bool> DeleteReadingAsync(int id);
}

using Dormitory.Application.DTOs;

namespace Dormitory.Application.Interfaces;

/// <summary>
/// Xuất tệp Excel mẫu ghi chỉ số và nhập chỉ số hàng loạt từ tệp Excel (Phase 11)
/// </summary>
public interface IUtilityExcelService
{
    /// <summary>
    /// Xuất tệp mẫu .xlsx cho một kỳ, điền sẵn chỉ số cũ của từng phòng
    /// </summary>
    Task<byte[]> ExportMeterReadingTemplateAsync(int month, int year, string? building = null);

    /// <summary>
    /// Đọc và kiểm tra tệp Excel chỉ số; KHÔNG ghi CSDL
    /// </summary>
    Task<MeterReadingImportPreview> PreviewImportAsync(Stream fileStream, string fileName, int month, int year);

    /// <summary>
    /// Kiểm tra lại và lưu các dòng hợp lệ (không bỏ qua) của bản xem trước trong một transaction
    /// </summary>
    Task<MeterReadingImportResult> CommitImportAsync(MeterReadingImportPreview preview);
}

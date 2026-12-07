namespace Dormitory.Application.Common;

/// <summary>
/// Hằng số nghiệp vụ của phân hệ điện nước (Phase 11)
/// </summary>
public static class UtilityConstants
{
    /// <summary>
    /// Ngưỡng cảnh báo đột biến: tiêu thụ lớn hơn (nghiêm ngặt) trung bình các kỳ trước nhân hệ số này
    /// </summary>
    public const decimal AnomalyThresholdRatio = 1.5m;

    /// <summary>
    /// Số kỳ trước tối đa (có tiêu thụ &gt; 0) dùng để tính trung bình khi kiểm tra đột biến
    /// </summary>
    public const int AnomalyLookbackPeriods = 3;

    /// <summary>
    /// Dung lượng tối đa của tệp Excel chỉ số được phép nhập (5 MB)
    /// </summary>
    public const long MaxImportFileSizeBytes = 5L * 1024 * 1024;

    /// <summary>
    /// Tên sheet chứa dữ liệu chỉ số trong tệp Excel
    /// </summary>
    public const string MeterReadingSheetName = "ChiSo";

    /// <summary>
    /// Độ dài tối đa của ghi chú bản ghi chỉ số
    /// </summary>
    public const int MaxMeterReadingNoteLength = 500;

    /// <summary>
    /// Tiêu đề cột của sheet chỉ số, theo thứ tự cột A → H
    /// </summary>
    public static readonly IReadOnlyList<string> MeterReadingHeaders = new[]
    {
        "Mã phòng", "Tòa", "Phòng", "Điện cũ", "Điện mới", "Nước cũ", "Nước mới", "Ghi chú"
    };

    /// <summary>
    /// Tên tệp mẫu hiển thị cho người dùng, ví dụ <c>KTX_ChiSo_T11_2026.xlsx</c>
    /// </summary>
    public static string GetMeterReadingTemplateFileName(int month, int year) =>
        $"KTX_ChiSo_T{month:00}_{year}.xlsx";
}

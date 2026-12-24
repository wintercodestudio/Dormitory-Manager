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

// ===================== Chỉ số công tơ (Phase 11 — Task 4) =====================

/// <summary>
/// Nguồn của chỉ số cũ (đầu kỳ) được đề xuất cho một phòng
/// </summary>
public enum MeterIndexSource
{
    /// <summary>Chưa có dữ liệu chỉ số trước kỳ</summary>
    None = 0,

    /// <summary>Lấy từ bản ghi chỉ số công tơ gần nhất trước kỳ</summary>
    PreviousReading = 1,

    /// <summary>Lấy từ hóa đơn gần nhất trước kỳ (kỳ đầu sau khi nâng cấp)</summary>
    LastBill = 2
}

/// <summary>
/// Chỉ số cũ (đầu kỳ) đề xuất cho một phòng
/// </summary>
public class PreviousMeterIndex
{
    public int RoomId { get; set; }
    public decimal? ElectricIndex { get; set; }
    public decimal? WaterIndex { get; set; }
    public MeterIndexSource Source { get; set; }
}

/// <summary>
/// Yêu cầu ghi (tạo mới hoặc ghi đè) chỉ số công tơ của một phòng trong một kỳ
/// </summary>
public class UpsertMeterReadingRequest
{
    public int RoomId { get; set; }
    public int Month { get; set; }
    public int Year { get; set; }
    public decimal OldElectricIndex { get; set; }
    public decimal NewElectricIndex { get; set; }
    public decimal OldWaterIndex { get; set; }
    public decimal NewWaterIndex { get; set; }
    public string? Note { get; set; }
}

/// <summary>
/// DTO bản ghi chỉ số công tơ hiển thị trên giao diện
/// </summary>
public class MeterReadingDto
{
    public int Id { get; set; }
    public int RoomId { get; set; }
    public string Building { get; set; } = string.Empty;
    public string RoomNumber { get; set; } = string.Empty;
    public int Month { get; set; }
    public int Year { get; set; }
    public DateTime ReadingDate { get; set; }
    public decimal OldElectricIndex { get; set; }
    public decimal NewElectricIndex { get; set; }
    public decimal ElectricUsage { get; set; }
    public decimal OldWaterIndex { get; set; }
    public decimal NewWaterIndex { get; set; }
    public decimal WaterUsage { get; set; }
    public bool IsBilled { get; set; }
    public int? BillId { get; set; }
    public string? BillCode { get; set; }
    public bool HasElectricAnomaly { get; set; }
    public bool HasWaterAnomaly { get; set; }
    public string? AnomalyNotes { get; set; }
    public string? Note { get; set; }
}

/// <summary>
/// Một dòng dữ liệu đọc từ tệp Excel chỉ số, kèm lỗi / cảnh báo sau khi kiểm tra
/// </summary>
public class MeterReadingImportRow
{
    /// <summary>Số dòng trong sheet Excel (bắt đầu từ 2)</summary>
    public int RowNumber { get; set; }
    public int? RoomId { get; set; }
    public string Building { get; set; } = string.Empty;
    public string RoomNumber { get; set; } = string.Empty;
    public decimal? OldElectricIndex { get; set; }
    public decimal? NewElectricIndex { get; set; }
    public decimal? OldWaterIndex { get; set; }
    public decimal? NewWaterIndex { get; set; }
    public string? Note { get; set; }

    /// <summary>
    /// Nguồn chỉ số cũ lúc xem trước (hệ thống hay tệp). Khi lưu, nguồn / giá trị hệ thống khác đi → từ chối dòng
    /// </summary>
    public MeterIndexSource OldIndexSource { get; set; }
    /// <summary>Điện cũ của hệ thống lúc xem trước (null: chưa có dữ liệu, dùng giá trị trong tệp)</summary>
    public decimal? SystemOldElectricIndex { get; set; }
    /// <summary>Nước cũ của hệ thống lúc xem trước (null: chưa có dữ liệu, dùng giá trị trong tệp)</summary>
    public decimal? SystemOldWaterIndex { get; set; }
    public bool HasElectricAnomaly { get; set; }
    public bool HasWaterAnomaly { get; set; }
    public string? AnomalyNotes { get; set; }

    /// <summary>Cả hai ô chỉ số mới đều trống: phòng chưa ghi số kỳ này, bỏ qua khi lưu</summary>
    public bool IsSkipped { get; set; }
    public List<string> Errors { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
    public bool IsValid => Errors.Count == 0;
}

/// <summary>
/// Kết quả xem trước tệp Excel chỉ số (chưa ghi CSDL)
/// </summary>
public class MeterReadingImportPreview
{
    public int Month { get; set; }
    public int Year { get; set; }
    public string FileName { get; set; } = string.Empty;
    public List<string> FileErrors { get; set; } = new();
    public List<MeterReadingImportRow> Rows { get; set; } = new();
    public bool CanCommit => FileErrors.Count == 0 && Rows.Any(r => r.IsValid && !r.IsSkipped);
}

/// <summary>
/// Kết quả lưu chỉ số từ tệp Excel
/// </summary>
public class MeterReadingImportResult
{
    public int Inserted { get; set; }
    public int Updated { get; set; }
    public int Skipped { get; set; }
    public int Failed { get; set; }
    public List<string> Errors { get; set; } = new();
}

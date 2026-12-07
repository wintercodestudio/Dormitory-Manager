namespace Dormitory.Core.Entities;

/// <summary>
/// Bản ghi chỉ số công tơ điện nước của một phòng trong một kỳ (tháng/năm).
/// Đây là nguồn chân lý của chỉ số; hóa đơn chỉ sao chép lại khi được lập
/// </summary>
public class UtilityMeterReading
{
    /// <summary>
    /// Khóa chính bản ghi chỉ số
    /// </summary>
    public int Id { get; set; }

    /// <summary>
    /// ID phòng được ghi chỉ số
    /// </summary>
    public int RoomId { get; set; }

    /// <summary>
    /// Thông tin phòng
    /// </summary>
    public Room? Room { get; set; }

    /// <summary>
    /// Tháng của kỳ ghi số (1 - 12)
    /// </summary>
    public int Month { get; set; }

    /// <summary>
    /// Năm của kỳ ghi số
    /// </summary>
    public int Year { get; set; }

    /// <summary>
    /// Ngày ghi chỉ số (UTC)
    /// </summary>
    public DateTime ReadingDate { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Chỉ số công tơ điện đầu kỳ (kWh)
    /// </summary>
    public decimal OldElectricIndex { get; set; }

    /// <summary>
    /// Chỉ số công tơ điện cuối kỳ (kWh)
    /// </summary>
    public decimal NewElectricIndex { get; set; }

    /// <summary>
    /// Số kWh điện tiêu thụ trong kỳ
    /// </summary>
    public decimal ElectricUsage => Math.Max(0, NewElectricIndex - OldElectricIndex);

    /// <summary>
    /// Chỉ số đồng hồ nước đầu kỳ (m3)
    /// </summary>
    public decimal OldWaterIndex { get; set; }

    /// <summary>
    /// Chỉ số đồng hồ nước cuối kỳ (m3)
    /// </summary>
    public decimal NewWaterIndex { get; set; }

    /// <summary>
    /// Khối lượng nước tiêu thụ trong kỳ (m3)
    /// </summary>
    public decimal WaterUsage => Math.Max(0, NewWaterIndex - OldWaterIndex);

    /// <summary>
    /// ID hóa đơn đã lập từ bản ghi này; null nếu chưa lập hóa đơn
    /// </summary>
    public int? BillId { get; set; }

    /// <summary>
    /// Hóa đơn đã lập từ bản ghi này
    /// </summary>
    public Bill? Bill { get; set; }

    /// <summary>
    /// Bản ghi đã được lập hóa đơn hay chưa (suy ra từ <see cref="BillId"/>, không lưu cột riêng)
    /// </summary>
    public bool IsBilled => BillId.HasValue;

    /// <summary>
    /// Mức tiêu thụ điện tăng đột biến so với trung bình các kỳ trước
    /// </summary>
    public bool HasElectricAnomaly { get; set; }

    /// <summary>
    /// Mức tiêu thụ nước tăng đột biến so với trung bình các kỳ trước
    /// </summary>
    public bool HasWaterAnomaly { get; set; }

    /// <summary>
    /// Mô tả chi tiết cảnh báo bất thường
    /// </summary>
    public string? AnomalyNotes { get; set; }

    /// <summary>
    /// Ghi chú của nhân viên ghi số
    /// </summary>
    public string? Note { get; set; }

    /// <summary>
    /// Thời điểm tạo bản ghi (UTC)
    /// </summary>
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Thời điểm cập nhật gần nhất (UTC)
    /// </summary>
    public DateTime? UpdatedAt { get; set; }
}

using System.Globalization;
using Dormitory.Application.Common;
using Dormitory.Application.DTOs;
using Dormitory.Core.Entities;
using Dormitory.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Dormitory.Infrastructure.Services;

/// <summary>
/// Kết quả kiểm tra đột biến tiêu thụ của một bản ghi chỉ số
/// </summary>
/// <param name="HasElectricAnomaly">Điện tăng đột biến</param>
/// <param name="HasWaterAnomaly">Nước tăng đột biến</param>
/// <param name="Notes">Mô tả cảnh báo; null nếu không có</param>
public record MeterAnomalyResult(bool HasElectricAnomaly, bool HasWaterAnomaly, string? Notes);

/// <summary>
/// Quy tắc dùng chung cho chỉ số công tơ (spec Phase 11 mục 6.4): chỉ số cũ đề xuất và cảnh báo đột biến.
/// Dùng chung giữa nhập tay (<see cref="MeterReadingService"/>) và nhập Excel (<see cref="UtilityExcelService"/>)
/// </summary>
public static class MeterReadingRules
{
    private static readonly CultureInfo VietnameseCulture = CultureInfo.GetCultureInfo("vi-VN");

    private sealed record IndexEntry(
        int RoomId, int Period, int BillId, decimal OldElectric, decimal Electric, decimal OldWater, decimal Water, MeterIndexSource Source);

    /// <summary>
    /// Khóa so sánh kỳ: Year * 100 + Month
    /// </summary>
    public static int PeriodKey(int month, int year) => year * 100 + month;

    /// <summary>
    /// Kiểm tra tháng / năm của kỳ hợp lệ
    /// </summary>
    public static void ValidatePeriod(int month, int year)
    {
        if (month is < 1 or > 12)
        {
            throw new ArgumentOutOfRangeException(nameof(month), month, "Tháng phải nằm trong khoảng 1 - 12.");
        }

        if (year is < 2000 or > 2100)
        {
            throw new ArgumentOutOfRangeException(nameof(year), year, "Năm không hợp lệ.");
        }
    }

    /// <summary>
    /// Đề xuất chỉ số cũ cho mọi phòng (hoặc các phòng chỉ định): lấy kỳ gần nhất trước kỳ trong cả bản ghi chỉ số
    /// và hóa đơn, xét riêng điện và nước. Cùng kỳ có cả hai thì lấy hóa đơn vì đó là số đã thu tiền
    /// </summary>
    public static async Task<Dictionary<int, PreviousMeterIndex>> LoadPreviousIndicesAsync(
        DormitoryDbContext context, int month, int year, IReadOnlyCollection<int>? roomIds = null)
    {
        var key = PeriodKey(month, year);

        var roomQuery = context.Rooms.AsNoTracking().Select(r => r.Id);
        var readingQuery = context.UtilityMeterReadings.AsNoTracking().Where(r => r.Year * 100 + r.Month < key);
        var billQuery = context.Bills.AsNoTracking().Where(b => b.Year * 100 + b.Month < key);

        if (roomIds != null)
        {
            roomQuery = roomQuery.Where(id => roomIds.Contains(id));
            readingQuery = readingQuery.Where(r => roomIds.Contains(r.RoomId));
            billQuery = billQuery.Where(b => roomIds.Contains(b.RoomId));
        }

        var allRoomIds = await roomQuery.ToListAsync();

        // Cột decimal lưu dạng TEXT trong SQLite → so sánh phía client
        var readings = (await readingQuery
                .Select(r => new { r.RoomId, r.Month, r.Year, r.NewElectricIndex, r.NewWaterIndex })
                .ToListAsync())
            .Select(r => new IndexEntry(r.RoomId, PeriodKey(r.Month, r.Year), 0, 0, r.NewElectricIndex, 0, r.NewWaterIndex, MeterIndexSource.PreviousReading));

        var bills = (await billQuery
                .Select(b => new { b.Id, b.RoomId, b.Month, b.Year, b.OldElectricIndex, b.NewElectricIndex, b.OldWaterIndex, b.NewWaterIndex })
                .ToListAsync())
            .Select(b => new IndexEntry(b.RoomId, PeriodKey(b.Month, b.Year), b.Id, b.OldElectricIndex, b.NewElectricIndex, b.OldWaterIndex, b.NewWaterIndex, MeterIndexSource.LastBill));

        // Mới nhất đứng trước; cùng kỳ thì hóa đơn (Id > 0) đứng trước bản ghi chỉ số (Id = 0)
        var history = readings.Concat(bills)
            .OrderByDescending(e => e.Period)
            .ThenByDescending(e => e.BillId)
            .ToLookup(e => e.RoomId);

        var result = new Dictionary<int, PreviousMeterIndex>(allRoomIds.Count);
        foreach (var roomId in allRoomIds)
        {
            var electric = PickLatestIndex(history[roomId], e => e.OldElectric, e => e.Electric);
            var water = PickLatestIndex(history[roomId], e => e.OldWater, e => e.Water);

            result[roomId] = new PreviousMeterIndex
            {
                RoomId = roomId,
                ElectricIndex = electric?.Electric,
                WaterIndex = water?.Water,
                ElectricSource = electric?.Source ?? MeterIndexSource.None,
                WaterSource = water?.Source ?? MeterIndexSource.None
            };
        }

        return result;
    }

    /// <summary>
    /// Chọn chỉ số mới nhất dùng được. Bỏ qua hóa đơn lập tay không ghi số trên công tơ: chỉ số mới bằng 0 (chỉ thu tiền
    /// phòng), hoặc bắt đầu từ 0 mà lại thấp hơn số công tơ đã ghi trước đó (nhập lượng tiêu thụ kiểu 0 → 65)
    /// </summary>
    private static IndexEntry? PickLatestIndex(
        IEnumerable<IndexEntry> newestFirst, Func<IndexEntry, decimal> oldIndex, Func<IndexEntry, decimal> newIndex)
    {
        var entries = newestFirst.ToList();
        return entries.FirstOrDefault(e =>
            e.BillId == 0 ||
            (newIndex(e) > 0 &&
             (oldIndex(e) > 0 || !entries.Any(r => (r.BillId == 0 || oldIndex(r) > 0) && r.Period <= e.Period && newIndex(r) > newIndex(e)))));
    }

    /// <summary>
    /// Tải lịch sử chỉ số trước kỳ của các phòng, sắp giảm dần theo kỳ (dùng để kiểm tra đột biến)
    /// </summary>
    public static async Task<Dictionary<int, List<UtilityMeterReading>>> LoadHistoryAsync(
        DormitoryDbContext context, IReadOnlyCollection<int> roomIds, int month, int year)
    {
        var key = PeriodKey(month, year);

        var readings = await context.UtilityMeterReadings
            .AsNoTracking()
            .Where(r => roomIds.Contains(r.RoomId) && r.Year * 100 + r.Month < key)
            .ToListAsync();

        return readings
            .GroupBy(r => r.RoomId)
            .ToDictionary(
                g => g.Key,
                g => g.OrderByDescending(r => r.Year * 100 + r.Month).ToList());
    }

    /// <summary>
    /// Kiểm tra đột biến: so với trung bình tối đa <see cref="UtilityConstants.AnomalyLookbackPeriods"/> kỳ trước
    /// có tiêu thụ &gt; 0; cảnh báo khi tiêu thụ &gt; trung bình × <see cref="UtilityConstants.AnomalyThresholdRatio"/>.
    /// <paramref name="historyDescending"/> phải là các bản ghi TRƯỚC kỳ, sắp giảm dần theo kỳ
    /// </summary>
    public static MeterAnomalyResult EvaluateAnomaly(
        decimal electricUsage, decimal waterUsage, IEnumerable<UtilityMeterReading>? historyDescending)
    {
        var history = historyDescending?.ToList() ?? new List<UtilityMeterReading>();
        var notes = new List<string>();

        var electric = Check("Điện", "kWh", electricUsage, history.Select(r => r.ElectricUsage), notes);
        var water = Check("Nước", "m³", waterUsage, history.Select(r => r.WaterUsage), notes);

        return new MeterAnomalyResult(electric, water, notes.Count == 0 ? null : string.Join("; ", notes));
    }

    private static bool Check(string label, string unit, decimal usage, IEnumerable<decimal> pastUsages, List<string> notes)
    {
        var samples = pastUsages.Where(u => u > 0).Take(UtilityConstants.AnomalyLookbackPeriods).ToList();
        if (samples.Count == 0)
        {
            return false;
        }

        var average = samples.Average();
        if (usage <= average * UtilityConstants.AnomalyThresholdRatio)
        {
            return false;
        }

        var ratio = usage / average;
        notes.Add(string.Format(
            VietnameseCulture,
            "{0}: {1} {2}, gấp {3} lần TB {4} kỳ trước ({5} {2})",
            label,
            FormatNumber(usage),
            unit,
            ratio.ToString("0.0#", VietnameseCulture),
            samples.Count,
            FormatNumber(Math.Round(average, 2))));
        return true;
    }

    /// <summary>
    /// Định dạng số kiểu Việt Nam, tối đa 2 chữ số thập phân (ví dụ 12,5)
    /// </summary>
    public static string FormatNumber(decimal value) => value.ToString("#,##0.##", VietnameseCulture);
}

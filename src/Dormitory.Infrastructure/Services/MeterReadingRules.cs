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
    /// Đề xuất chỉ số cũ cho mọi phòng (hoặc các phòng chỉ định): ưu tiên bản ghi chỉ số gần nhất trước kỳ,
    /// sau đó hóa đơn gần nhất trước kỳ, cuối cùng là không có dữ liệu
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

        // Cột decimal lưu dạng TEXT trong SQLite → chọn bản ghi mới nhất phía client
        var latestReadings = (await readingQuery
                .Select(r => new { r.RoomId, r.Month, r.Year, r.NewElectricIndex, r.NewWaterIndex })
                .ToListAsync())
            .GroupBy(r => r.RoomId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.Year * 100 + r.Month).First());

        var latestBills = (await billQuery
                .Select(b => new { b.Id, b.RoomId, b.Month, b.Year, b.NewElectricIndex, b.NewWaterIndex })
                .ToListAsync())
            .GroupBy(b => b.RoomId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(b => b.Year * 100 + b.Month).ThenByDescending(b => b.Id).First());

        var result = new Dictionary<int, PreviousMeterIndex>(allRoomIds.Count);
        foreach (var roomId in allRoomIds)
        {
            var index = new PreviousMeterIndex { RoomId = roomId, Source = MeterIndexSource.None };

            if (latestReadings.TryGetValue(roomId, out var reading))
            {
                index.ElectricIndex = reading.NewElectricIndex;
                index.WaterIndex = reading.NewWaterIndex;
                index.Source = MeterIndexSource.PreviousReading;
            }
            else if (latestBills.TryGetValue(roomId, out var bill))
            {
                index.ElectricIndex = bill.NewElectricIndex;
                index.WaterIndex = bill.NewWaterIndex;
                index.Source = MeterIndexSource.LastBill;
            }

            result[roomId] = index;
        }

        return result;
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

using Dormitory.Application.Common;
using Dormitory.Application.DTOs;
using Dormitory.Application.Interfaces;
using Dormitory.Core.Entities;
using Dormitory.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Dormitory.Infrastructure.Services;

/// <summary>
/// Quản lý bản ghi chỉ số công tơ điện nước theo kỳ: xem, đề xuất chỉ số cũ, ghi tay một phòng và xóa
/// </summary>
public class MeterReadingService : IMeterReadingService
{
    /// <summary>
    /// Thông báo lỗi khi kỳ của phòng đã được lập hóa đơn
    /// </summary>
    public const string AlreadyBilledMessage = "Phòng đã được lập hóa đơn kỳ này";

    private readonly DormitoryDbContext _context;

    public MeterReadingService(DormitoryDbContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    /// <inheritdoc />
    public async Task<List<MeterReadingDto>> GetReadingsAsync(
        int month, int year, string? building = null, bool anomaliesOnly = false)
    {
        MeterReadingRules.ValidatePeriod(month, year);

        var query = _context.UtilityMeterReadings
            .AsNoTracking()
            .Include(r => r.Room)
            .Include(r => r.Bill)
            .Where(r => r.Month == month && r.Year == year);

        if (!string.IsNullOrWhiteSpace(building))
        {
            var buildingName = building.Trim();
            query = query.Where(r => r.Room != null && r.Room.Building == buildingName);
        }

        if (anomaliesOnly)
        {
            query = query.Where(r => r.HasElectricAnomaly || r.HasWaterAnomaly);
        }

        var readings = await query.ToListAsync();

        return readings
            .OrderBy(r => r.Room?.Building, StringComparer.CurrentCulture)
            .ThenBy(r => r.Room?.RoomNumber, StringComparer.CurrentCulture)
            .Select(ToDto)
            .ToList();
    }

    /// <inheritdoc />
    public Task<Dictionary<int, PreviousMeterIndex>> GetPreviousIndicesAsync(int month, int year)
    {
        MeterReadingRules.ValidatePeriod(month, year);
        return MeterReadingRules.LoadPreviousIndicesAsync(_context, month, year);
    }

    /// <inheritdoc />
    public async Task<MeterReadingDto> UpsertReadingAsync(UpsertMeterReadingRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        MeterReadingRules.ValidatePeriod(request.Month, request.Year);

        // Kiểm tra âm TRƯỚC khi làm tròn (ví dụ -0,004 làm tròn thành 0 nhưng vẫn là giá trị âm không hợp lệ)
        var hasNegativeElectric = request.OldElectricIndex < 0 || request.NewElectricIndex < 0;
        var hasNegativeWater = request.OldWaterIndex < 0 || request.NewWaterIndex < 0;

        var oldElectric = Math.Round(request.OldElectricIndex, 2, MidpointRounding.AwayFromZero);
        var newElectric = Math.Round(request.NewElectricIndex, 2, MidpointRounding.AwayFromZero);
        var oldWater = Math.Round(request.OldWaterIndex, 2, MidpointRounding.AwayFromZero);
        var newWater = Math.Round(request.NewWaterIndex, 2, MidpointRounding.AwayFromZero);
        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();

        var errors = new List<string>();
        if (hasNegativeElectric)
        {
            errors.Add("Chỉ số điện không được âm.");
        }
        else if (newElectric < oldElectric)
        {
            errors.Add($"Chỉ số điện mới ({MeterReadingRules.FormatNumber(newElectric)}) nhỏ hơn chỉ số cũ ({MeterReadingRules.FormatNumber(oldElectric)}).");
        }

        if (hasNegativeWater)
        {
            errors.Add("Chỉ số nước không được âm.");
        }
        else if (newWater < oldWater)
        {
            errors.Add($"Chỉ số nước mới ({MeterReadingRules.FormatNumber(newWater)}) nhỏ hơn chỉ số cũ ({MeterReadingRules.FormatNumber(oldWater)}).");
        }

        if (note != null && note.Length > UtilityConstants.MaxMeterReadingNoteLength)
        {
            errors.Add($"Ghi chú không được vượt quá {UtilityConstants.MaxMeterReadingNoteLength} ký tự.");
        }

        if (errors.Count > 0)
        {
            throw new ArgumentException(string.Join(" ", errors), nameof(request));
        }

        var room = await _context.Rooms.FindAsync(request.RoomId)
                   ?? throw new KeyNotFoundException($"Không tìm thấy phòng có mã {request.RoomId}.");

        var reading = await _context.UtilityMeterReadings
            .FirstOrDefaultAsync(r => r.RoomId == request.RoomId && r.Month == request.Month && r.Year == request.Year);

        if (reading != null)
        {
            // Bản ghi có thể đã được theo dõi từ trước với giá trị cũ → nạp lại để thấy BillId mới nhất
            await _context.Entry(reading).ReloadAsync();
        }

        if (reading?.BillId != null)
        {
            throw new InvalidOperationException(AlreadyBilledMessage + ", không thể ghi lại chỉ số.");
        }

        var isNew = reading == null;
        reading ??= new UtilityMeterReading { RoomId = room.Id, Month = request.Month, Year = request.Year };

        reading.OldElectricIndex = oldElectric;
        reading.NewElectricIndex = newElectric;
        reading.OldWaterIndex = oldWater;
        reading.NewWaterIndex = newWater;
        reading.Note = note;
        reading.ReadingDate = DateTime.UtcNow;

        var history = await MeterReadingRules.LoadHistoryAsync(_context, new[] { room.Id }, request.Month, request.Year);
        var anomaly = MeterReadingRules.EvaluateAnomaly(
            reading.ElectricUsage, reading.WaterUsage, history.GetValueOrDefault(room.Id));
        reading.HasElectricAnomaly = anomaly.HasElectricAnomaly;
        reading.HasWaterAnomaly = anomaly.HasWaterAnomaly;
        reading.AnomalyNotes = anomaly.Notes;

        if (isNew)
        {
            _context.UtilityMeterReadings.Add(reading);
        }
        else
        {
            reading.UpdatedAt = DateTime.UtcNow;
        }

        await _context.SaveChangesAsync();

        reading.Room = room;
        return ToDto(reading);
    }

    /// <inheritdoc />
    public async Task<bool> DeleteReadingAsync(int id)
    {
        var reading = await _context.UtilityMeterReadings.FindAsync(id);
        if (reading == null)
        {
            return false;
        }

        await _context.Entry(reading).ReloadAsync();
        if (reading.IsBilled)
        {
            throw new InvalidOperationException(AlreadyBilledMessage + ", không thể xóa bản ghi chỉ số.");
        }

        _context.UtilityMeterReadings.Remove(reading);
        await _context.SaveChangesAsync();
        return true;
    }

    /// <summary>
    /// Ánh xạ bản ghi chỉ số sang DTO (cần nạp sẵn Room và Bill nếu muốn có tên phòng / mã hóa đơn)
    /// </summary>
    internal static MeterReadingDto ToDto(UtilityMeterReading reading) => new()
    {
        Id = reading.Id,
        RoomId = reading.RoomId,
        Building = reading.Room?.Building ?? string.Empty,
        RoomNumber = reading.Room?.RoomNumber ?? string.Empty,
        Month = reading.Month,
        Year = reading.Year,
        ReadingDate = reading.ReadingDate,
        OldElectricIndex = reading.OldElectricIndex,
        NewElectricIndex = reading.NewElectricIndex,
        ElectricUsage = reading.ElectricUsage,
        OldWaterIndex = reading.OldWaterIndex,
        NewWaterIndex = reading.NewWaterIndex,
        WaterUsage = reading.WaterUsage,
        IsBilled = reading.IsBilled,
        BillId = reading.BillId,
        BillCode = reading.Bill?.BillCode,
        HasElectricAnomaly = reading.HasElectricAnomaly,
        HasWaterAnomaly = reading.HasWaterAnomaly,
        AnomalyNotes = reading.AnomalyNotes,
        Note = reading.Note
    };
}

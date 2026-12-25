using Dormitory.Application.DTOs;
using Dormitory.Core.Entities;
using Dormitory.Infrastructure.Data;
using Dormitory.Infrastructure.Services;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Dormitory.UnitTests.Services;

/// <summary>
/// Kiểm thử dịch vụ chỉ số công tơ (Phase 11 — Task 4): chỉ số cũ đề xuất, cảnh báo đột biến, ghi / xóa
/// </summary>
public class MeterReadingServiceTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<DormitoryDbContext> _options;
    private readonly DormitoryDbContext _context;
    private readonly MeterReadingService _service;

    public MeterReadingServiceTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        _options = new DbContextOptionsBuilder<DormitoryDbContext>().UseSqlite(_connection).Options;
        _context = new DormitoryDbContext(_options);
        _context.Database.EnsureCreated();
        _service = new MeterReadingService(_context);
    }

    public void Dispose()
    {
        _context.Dispose();
        _connection.Dispose();
    }

    private async Task<Room> AddRoomAsync(string number, string building = "Tòa A")
    {
        var room = new Room { RoomNumber = number, Building = building, Floor = 1, Capacity = 4, PricePerMonth = 500000 };
        _context.Rooms.Add(room);
        await _context.SaveChangesAsync();
        return room;
    }

    private async Task<UtilityMeterReading> AddReadingAsync(
        int roomId, int month, int year, decimal oldE, decimal newE, decimal oldW = 0, decimal newW = 0, int? billId = null)
    {
        var reading = new UtilityMeterReading
        {
            RoomId = roomId, Month = month, Year = year,
            OldElectricIndex = oldE, NewElectricIndex = newE,
            OldWaterIndex = oldW, NewWaterIndex = newW,
            BillId = billId
        };
        _context.UtilityMeterReadings.Add(reading);
        await _context.SaveChangesAsync();
        return reading;
    }

    private async Task<Bill> AddBillAsync(int roomId, int month, int year, decimal newE, decimal newW, string? code = null,
        decimal oldE = 0, decimal oldW = 0)
    {
        var bill = new Bill
        {
            BillCode = code ?? $"HD-{year}{month:00}-{roomId}",
            RoomId = roomId, Month = month, Year = year,
            OldElectricIndex = oldE, NewElectricIndex = newE,
            OldWaterIndex = oldW, NewWaterIndex = newW,
            DueDate = new DateTime(year, month, 10)
        };
        _context.Bills.Add(bill);
        await _context.SaveChangesAsync();
        return bill;
    }

    private static UpsertMeterReadingRequest Request(int roomId, decimal oldE, decimal newE, decimal oldW = 0, decimal newW = 0,
        int month = 11, int year = 2026) => new()
    {
        RoomId = roomId, Month = month, Year = year,
        OldElectricIndex = oldE, NewElectricIndex = newE, OldWaterIndex = oldW, NewWaterIndex = newW
    };

    // ===================== GetPreviousIndicesAsync =====================

    [Fact]
    public async Task GetPreviousIndices_ShouldPreferLatestPriorReading()
    {
        var room = await AddRoomAsync("P101");
        await AddReadingAsync(room.Id, 9, 2026, 0, 100, 0, 10);
        await AddReadingAsync(room.Id, 10, 2026, 100, 180, 10, 18);
        await AddBillAsync(room.Id, 9, 2026, 999, 99); // hóa đơn của kỳ cũ hơn bản ghi mới nhất → không dùng

        var result = await _service.GetPreviousIndicesAsync(11, 2026);

        result[room.Id].ElectricSource.Should().Be(MeterIndexSource.PreviousReading);
        result[room.Id].ElectricIndex.Should().Be(180);
        result[room.Id].WaterIndex.Should().Be(18);
    }

    [Fact]
    public async Task GetPreviousIndices_ShouldFallBackToLatestPriorBill()
    {
        var room = await AddRoomAsync("P102");
        await AddBillAsync(room.Id, 8, 2026, 50, 5, "HD-202608-P102");
        await AddBillAsync(room.Id, 10, 2026, 120, 12, "HD-202610-P102");

        var result = await _service.GetPreviousIndicesAsync(11, 2026);

        result[room.Id].ElectricSource.Should().Be(MeterIndexSource.LastBill);
        result[room.Id].ElectricIndex.Should().Be(120);
        result[room.Id].WaterIndex.Should().Be(12);
    }

    [Fact]
    public async Task GetPreviousIndices_ManualBillNewerThanReading_ShouldUseBill()
    {
        // Kỳ 10 lập hóa đơn tay (không có bản ghi chỉ số): dùng chỉ số kỳ 9 sẽ thu tiền kỳ 10 hai lần
        var room = await AddRoomAsync("P105");
        await AddReadingAsync(room.Id, 9, 2026, 0, 100, 0, 10);
        await AddBillAsync(room.Id, 10, 2026, 200, 20);

        var result = await _service.GetPreviousIndicesAsync(11, 2026);

        result[room.Id].ElectricSource.Should().Be(MeterIndexSource.LastBill);
        result[room.Id].ElectricIndex.Should().Be(200);
        result[room.Id].WaterIndex.Should().Be(20);
    }

    [Theory]
    [InlineData(180)]
    [InlineData(130)]
    public async Task GetPreviousIndices_BillAndReadingInSamePeriod_ShouldUseBilledIndex(int billedIndex)
    {
        var room = await AddRoomAsync("P106");
        await AddReadingAsync(room.Id, 10, 2026, 100, 150, 10, 15);
        await AddBillAsync(room.Id, 10, 2026, billedIndex, 16, oldE: 100, oldW: 10);

        var result = await _service.GetPreviousIndicesAsync(11, 2026);

        result[room.Id].ElectricIndex.Should().Be(billedIndex);
        result[room.Id].WaterIndex.Should().Be(16);
    }

    [Fact]
    public async Task GetPreviousIndices_BillWithZeroIndex_ShouldBeIgnoredPerUtility()
    {
        // Hóa đơn tay chỉ thu tiền phòng để chỉ số 0: không được coi là công tơ quay về 0
        var room = await AddRoomAsync("P107");
        await AddReadingAsync(room.Id, 9, 2026, 0, 100, 0, 10);
        await AddBillAsync(room.Id, 10, 2026, 0, 14);

        var result = await _service.GetPreviousIndicesAsync(11, 2026);

        result[room.Id].ElectricIndex.Should().Be(100);
        result[room.Id].ElectricSource.Should().Be(MeterIndexSource.PreviousReading);
        result[room.Id].WaterIndex.Should().Be(14);
        result[room.Id].WaterSource.Should().Be(MeterIndexSource.LastBill);
    }

    [Theory]
    [InlineData(9)]
    [InlineData(10)]
    public async Task GetPreviousIndices_BillEnteredFromZeroAsConsumption_ShouldNotReplaceMeterIndex(int readingMonth)
    {
        // Hóa đơn tay nhập lượng tiêu thụ kiểu 0 → 65: dùng 65 làm chỉ số cũ sẽ tính lại cả số công tơ
        var room = await AddRoomAsync("P109");
        await AddReadingAsync(room.Id, readingMonth, 2026, 1200, 1265, 80, 90);
        await AddBillAsync(room.Id, 10, 2026, 65, 10);

        var result = await _service.GetPreviousIndicesAsync(11, 2026);

        result[room.Id].ElectricIndex.Should().Be(1265);
        result[room.Id].WaterIndex.Should().Be(90);
    }

    [Fact]
    public async Task GetPreviousIndices_OnlyRoomFeeBills_ShouldBeNone()
    {
        var room = await AddRoomAsync("P108");
        await AddBillAsync(room.Id, 10, 2026, 0, 0);

        var result = await _service.GetPreviousIndicesAsync(11, 2026);

        result[room.Id].ElectricSource.Should().Be(MeterIndexSource.None);
        result[room.Id].ElectricIndex.Should().BeNull();
    }

    [Fact]
    public async Task GetPreviousIndices_ShouldIgnoreSameAndLaterPeriodsAndCompareAcrossYears()
    {
        var room = await AddRoomAsync("P103");
        await AddReadingAsync(room.Id, 12, 2025, 0, 40);
        await AddReadingAsync(room.Id, 1, 2026, 40, 70);   // cùng kỳ → bỏ qua
        await AddReadingAsync(room.Id, 2, 2026, 70, 90);   // sau kỳ → bỏ qua

        var result = await _service.GetPreviousIndicesAsync(1, 2026);

        result[room.Id].ElectricIndex.Should().Be(40);
    }

    [Fact]
    public async Task GetPreviousIndices_RoomWithoutHistory_ShouldBeNone()
    {
        var room = await AddRoomAsync("P104");

        var result = await _service.GetPreviousIndicesAsync(11, 2026);

        result.Should().ContainKey(room.Id);
        result[room.Id].ElectricSource.Should().Be(MeterIndexSource.None);
        result[room.Id].ElectricIndex.Should().BeNull();
    }

    [Theory]
    [InlineData(0, 2026)]
    [InlineData(13, 2026)]
    [InlineData(5, 1999)]
    public async Task GetPreviousIndices_InvalidPeriod_ShouldThrow(int month, int year)
    {
        var act = () => _service.GetPreviousIndicesAsync(month, year);

        await act.Should().ThrowAsync<ArgumentOutOfRangeException>();
    }

    // ===================== Cảnh báo đột biến =====================

    [Fact]
    public async Task Upsert_UsageAboveThreshold_ShouldFlagElectricAnomalyWithNote()
    {
        var room = await AddRoomAsync("P201");
        await AddReadingAsync(room.Id, 8, 2026, 0, 100);
        await AddReadingAsync(room.Id, 9, 2026, 100, 250);
        await AddReadingAsync(room.Id, 10, 2026, 250, 450); // TB 3 kỳ = (100+150+200)/3 = 150

        var dto = await _service.UpsertReadingAsync(Request(room.Id, 450, 676)); // 226 > 225

        dto.HasElectricAnomaly.Should().BeTrue();
        dto.HasWaterAnomaly.Should().BeFalse();
        dto.AnomalyNotes.Should().Be("Điện: 226 kWh, gấp 1,51 lần TB 3 kỳ trước (150 kWh)");
    }

    [Fact]
    public async Task Upsert_UsageExactlyAtThreshold_ShouldNotFlag()
    {
        var room = await AddRoomAsync("P202");
        await AddReadingAsync(room.Id, 10, 2026, 0, 100);

        var dto = await _service.UpsertReadingAsync(Request(room.Id, 100, 250)); // 150 = 100 × 1,5

        dto.HasElectricAnomaly.Should().BeFalse();
        dto.AnomalyNotes.Should().BeNull();
    }

    [Fact]
    public async Task Upsert_ShouldAverageOnlyLatestThreeNonZeroPeriods()
    {
        var room = await AddRoomAsync("P203");
        await AddReadingAsync(room.Id, 5, 2026, 0, 1000);     // kỳ cũ thứ 4 có tiêu thụ → không tính
        await AddReadingAsync(room.Id, 6, 2026, 1000, 1010);  // 10
        await AddReadingAsync(room.Id, 7, 2026, 1010, 1010);  // 0 → bỏ
        await AddReadingAsync(room.Id, 8, 2026, 1010, 1030);  // 20
        await AddReadingAsync(room.Id, 10, 2026, 1030, 1060); // 30  → TB = 20

        var dto = await _service.UpsertReadingAsync(Request(room.Id, 1060, 1091)); // 31 > 30

        dto.HasElectricAnomaly.Should().BeTrue();
        dto.AnomalyNotes.Should().Contain("TB 3 kỳ trước (20 kWh)");
    }

    [Fact]
    public async Task Upsert_WithoutHistory_ShouldNotFlag()
    {
        var room = await AddRoomAsync("P204");

        var dto = await _service.UpsertReadingAsync(Request(room.Id, 0, 5000, 0, 900));

        dto.HasElectricAnomaly.Should().BeFalse();
        dto.HasWaterAnomaly.Should().BeFalse();
    }

    [Fact]
    public async Task Upsert_WaterAnomaly_ShouldUseCubicMetreAndDecimalComma()
    {
        var room = await AddRoomAsync("P205");
        await AddReadingAsync(room.Id, 10, 2026, 0, 100, 0, 10);

        var dto = await _service.UpsertReadingAsync(Request(room.Id, 100, 200, 10, 35.5m));

        dto.HasWaterAnomaly.Should().BeTrue();
        dto.HasElectricAnomaly.Should().BeFalse();
        dto.AnomalyNotes.Should().Be("Nước: 25,5 m³, gấp 2,55 lần TB 1 kỳ trước (10 m³)");
    }

    [Fact]
    public void EvaluateAnomaly_BothUtilities_ShouldJoinNotes()
    {
        var history = new[] { new UtilityMeterReading { OldElectricIndex = 0, NewElectricIndex = 10, OldWaterIndex = 0, NewWaterIndex = 1 } };

        var result = MeterReadingRules.EvaluateAnomaly(100, 10, history);

        result.HasElectricAnomaly.Should().BeTrue();
        result.HasWaterAnomaly.Should().BeTrue();
        result.Notes.Should().StartWith("Điện:").And.Contain("; Nước:");
    }

    // ===================== UpsertReadingAsync =====================

    [Fact]
    public async Task Upsert_New_ShouldPersistRoundedValuesAndReturnRoomInfo()
    {
        var room = await AddRoomAsync("P301", "Tòa B");

        var dto = await _service.UpsertReadingAsync(new UpsertMeterReadingRequest
        {
            RoomId = room.Id, Month = 11, Year = 2026,
            OldElectricIndex = 10.004m, NewElectricIndex = 55.555m, OldWaterIndex = 1, NewWaterIndex = 4,
            Note = "  Ghi lúc 8h  "
        });

        dto.Id.Should().BePositive();
        dto.Building.Should().Be("Tòa B");
        dto.RoomNumber.Should().Be("P301");
        dto.ElectricUsage.Should().Be(45.56m); // 55,56 − 10,00
        dto.WaterUsage.Should().Be(3);
        dto.Note.Should().Be("Ghi lúc 8h");
        dto.IsBilled.Should().BeFalse();

        using var fresh = new DormitoryDbContext(_options);
        var saved = await fresh.UtilityMeterReadings.SingleAsync();
        saved.OldElectricIndex.Should().Be(10.00m);
        saved.NewElectricIndex.Should().Be(55.56m);
        saved.UpdatedAt.Should().BeNull();
    }

    [Fact]
    public async Task Upsert_ExistingUnbilled_ShouldOverwriteAndSetUpdatedAt()
    {
        var room = await AddRoomAsync("P302");
        var first = await _service.UpsertReadingAsync(Request(room.Id, 0, 50));

        var second = await _service.UpsertReadingAsync(Request(room.Id, 0, 80, 0, 8));

        second.Id.Should().Be(first.Id);
        using var fresh = new DormitoryDbContext(_options);
        var saved = await fresh.UtilityMeterReadings.SingleAsync();
        saved.NewElectricIndex.Should().Be(80);
        saved.NewWaterIndex.Should().Be(8);
        saved.UpdatedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task Upsert_ExistingBilled_ShouldThrowAndKeepData()
    {
        var room = await AddRoomAsync("P303");
        var bill = await AddBillAsync(room.Id, 11, 2026, 50, 5);
        await AddReadingAsync(room.Id, 11, 2026, 0, 50, 0, 5, bill.Id);

        var act = () => _service.UpsertReadingAsync(Request(room.Id, 0, 90));

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*đã được lập hóa đơn*");
        using var fresh = new DormitoryDbContext(_options);
        (await fresh.UtilityMeterReadings.SingleAsync()).NewElectricIndex.Should().Be(50);
    }

    [Fact]
    public async Task Upsert_NewLowerThanOld_ShouldThrowArgumentException()
    {
        var room = await AddRoomAsync("P304");

        var act = () => _service.UpsertReadingAsync(Request(room.Id, 100, 90, 5, 4));

        var ex = await act.Should().ThrowAsync<ArgumentException>();
        ex.Which.Message.Should().Contain("Chỉ số điện mới (90) nhỏ hơn chỉ số cũ (100)")
            .And.Contain("Chỉ số nước mới");
        (await _context.UtilityMeterReadings.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Upsert_NegativeIndex_ShouldThrow()
    {
        var room = await AddRoomAsync("P305");

        var act = () => _service.UpsertReadingAsync(Request(room.Id, -1, 10));

        await act.Should().ThrowAsync<ArgumentException>().WithMessage("*không được âm*");
    }

    [Fact]
    public async Task Upsert_NoteTooLong_ShouldThrow()
    {
        var room = await AddRoomAsync("P306");
        var request = Request(room.Id, 0, 10);
        request.Note = new string('x', 501);

        var act = () => _service.UpsertReadingAsync(request);

        await act.Should().ThrowAsync<ArgumentException>().WithMessage("*500 ký tự*");
    }

    [Fact]
    public async Task Upsert_UnknownRoom_ShouldThrowKeyNotFound()
    {
        var act = () => _service.UpsertReadingAsync(Request(9999, 0, 10));

        await act.Should().ThrowAsync<KeyNotFoundException>();
    }

    // ===================== GetReadingsAsync =====================

    [Fact]
    public async Task GetReadings_ShouldFilterByPeriodBuildingAndAnomalies()
    {
        var a1 = await AddRoomAsync("P102", "Tòa A");
        var a2 = await AddRoomAsync("P101", "Tòa A");
        var b1 = await AddRoomAsync("P101", "Tòa B");
        await AddReadingAsync(a1.Id, 11, 2026, 0, 10);
        await AddReadingAsync(a2.Id, 11, 2026, 0, 20);
        await AddReadingAsync(b1.Id, 11, 2026, 0, 30);
        await AddReadingAsync(b1.Id, 10, 2026, 0, 5); // kỳ khác
        var flagged = await _context.UtilityMeterReadings.SingleAsync(r => r.RoomId == a1.Id && r.Month == 11);
        flagged.HasElectricAnomaly = true;
        await _context.SaveChangesAsync();

        var all = await _service.GetReadingsAsync(11, 2026);
        var buildingA = await _service.GetReadingsAsync(11, 2026, " Tòa A ");
        var anomalies = await _service.GetReadingsAsync(11, 2026, anomaliesOnly: true);

        all.Select(r => $"{r.Building}/{r.RoomNumber}").Should().Equal("Tòa A/P101", "Tòa A/P102", "Tòa B/P101");
        buildingA.Should().HaveCount(2).And.OnlyContain(r => r.Building == "Tòa A");
        anomalies.Should().ContainSingle().Which.RoomId.Should().Be(a1.Id);
    }

    [Fact]
    public async Task GetReadings_BilledReading_ShouldExposeBillCode()
    {
        var room = await AddRoomAsync("P401");
        var bill = await AddBillAsync(room.Id, 11, 2026, 50, 5, "HD-202611-P401");
        await AddReadingAsync(room.Id, 11, 2026, 0, 50, 0, 5, bill.Id);

        var dto = (await _service.GetReadingsAsync(11, 2026)).Single();

        dto.IsBilled.Should().BeTrue();
        dto.BillId.Should().Be(bill.Id);
        dto.BillCode.Should().Be("HD-202611-P401");
    }

    // ===================== DeleteReadingAsync =====================

    [Fact]
    public async Task Delete_Unbilled_ShouldRemove()
    {
        var room = await AddRoomAsync("P501");
        var reading = await AddReadingAsync(room.Id, 11, 2026, 0, 10);

        (await _service.DeleteReadingAsync(reading.Id)).Should().BeTrue();
        (await _context.UtilityMeterReadings.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Delete_Billed_ShouldThrow()
    {
        var room = await AddRoomAsync("P502");
        var bill = await AddBillAsync(room.Id, 11, 2026, 10, 1);
        var reading = await AddReadingAsync(room.Id, 11, 2026, 0, 10, 0, 1, bill.Id);

        var act = () => _service.DeleteReadingAsync(reading.Id);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*không thể xóa*");
    }

    [Fact]
    public async Task Delete_Unknown_ShouldReturnFalse()
    {
        (await _service.DeleteReadingAsync(4242)).Should().BeFalse();
    }
    // ===================== Góp ý Codex review PR #2 =====================

    [Theory]
    [InlineData(-0.004, 0, 0, 0)]
    [InlineData(0, -0.004, 0, 0)]
    [InlineData(0, 0, -0.004, 0)]
    [InlineData(0, 0, 0, -0.004)]
    public async Task Upsert_TinyNegativeIndex_ShouldBeRejectedBeforeRounding(
        double oldE, double newE, double oldW, double newW)
    {
        var room = await AddRoomAsync("P601");

        var act = () => _service.UpsertReadingAsync(Request(room.Id, (decimal)oldE, (decimal)newE, (decimal)oldW, (decimal)newW));

        await act.Should().ThrowAsync<ArgumentException>().WithMessage("*không được âm*");
    }

    [Fact]
    public async Task Upsert_ReadingBilledByAnotherContextWhileTracked_ShouldThrow()
    {
        var room = await AddRoomAsync("P602");
        await _service.UpsertReadingAsync(Request(room.Id, 0, 10)); // _context đang theo dõi bản ghi

        using (var other = new DormitoryDbContext(_options))
        {
            var bill = new Bill
            {
                BillCode = "HD-202611-P602", RoomId = room.Id, Month = 11, Year = 2026,
                NewElectricIndex = 10, DueDate = new DateTime(2026, 11, 10)
            };
            other.Bills.Add(bill);
            await other.SaveChangesAsync();
            (await other.UtilityMeterReadings.SingleAsync()).BillId = bill.Id;
            await other.SaveChangesAsync();
        }

        var upsert = () => _service.UpsertReadingAsync(Request(room.Id, 0, 99));
        await upsert.Should().ThrowAsync<InvalidOperationException>();

        var id = (await new DormitoryDbContext(_options).UtilityMeterReadings.SingleAsync()).Id;
        var delete = () => _service.DeleteReadingAsync(id);
        await delete.Should().ThrowAsync<InvalidOperationException>();

        using var fresh = new DormitoryDbContext(_options);
        (await fresh.UtilityMeterReadings.SingleAsync()).NewElectricIndex.Should().Be(10);
    }

    [Fact]
    public async Task GetPreviousIndices_OnlyBills_BillEnteredFromZeroAsConsumption_ShouldKeepEarlierBillIndex()
    {
        var room = await AddRoomAsync("P110");
        await AddBillAsync(room.Id, 9, 2026, 1265, 90, "HD-09", oldE: 1200, oldW: 80);
        await AddBillAsync(room.Id, 10, 2026, 65, 10, "HD-10");

        var result = await _service.GetPreviousIndicesAsync(11, 2026);

        result[room.Id].ElectricIndex.Should().Be(1265);
        result[room.Id].WaterIndex.Should().Be(90);
    }
}

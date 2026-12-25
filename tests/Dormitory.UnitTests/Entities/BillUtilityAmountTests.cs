using Dormitory.Application.DTOs;
using Dormitory.Application.Services;
using Dormitory.Core.Entities;
using Dormitory.Core.Enums;
using Dormitory.Infrastructure.Data;
using Dormitory.Infrastructure.Services;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Dormitory.UnitTests.Entities;

/// <summary>
/// Kiểm thử tiền điện nước lưu sẵn trên hóa đơn: hóa đơn cũ (null) giữ cách tính chỉ số × đơn giá,
/// hóa đơn có số tiền lưu sẵn dùng đúng số đó ở mọi nơi ánh xạ BillDto
/// </summary>
public class BillUtilityAmountTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly DbContextOptions<DormitoryDbContext> _options;
    private readonly DormitoryDbContext _context;

    public BillUtilityAmountTests()
    {
        _connection.Open();
        _options = new DbContextOptionsBuilder<DormitoryDbContext>().UseSqlite(_connection).Options;
        _context = new DormitoryDbContext(_options);
        _context.Database.EnsureCreated();
    }

    public void Dispose()
    {
        _context.Dispose();
        _connection.Dispose();
    }

    private async Task<int> AddBillAsync(decimal? electricAmount, decimal? waterAmount)
    {
        var bill = new Bill
        {
            BillCode = "HD-202611-A101",
            Room = new Room { RoomNumber = "A101", Building = "Tòa A", Floor = 1, Capacity = 4, PricePerMonth = 600000 },
            Month = 11, Year = 2026, RoomFee = 600000,
            OldElectricIndex = 100, NewElectricIndex = 350, ElectricRate = 3500,
            OldWaterIndex = 10, NewWaterIndex = 20, WaterRate = 15000,
            OtherServiceFee = 50000,
            ElectricAmount = electricAmount, WaterAmount = waterAmount, UtilityChargeDetails = "{}",
            Status = BillStatus.Paid, PaidDate = new DateTime(2026, 12, 5), DueDate = new DateTime(2026, 12, 10)
        };
        _context.Bills.Add(bill);
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();
        return bill.Id;
    }

    [Fact]
    public void Fees_WithoutStoredAmount_ShouldUseUsageTimesRate()
    {
        var bill = new Bill { RoomFee = 600000, NewElectricIndex = 250, ElectricRate = 3500, NewWaterIndex = 10, WaterRate = 15000 };
        var dto = new BillDto { RoomFee = 600000, NewElectricIndex = 250, ElectricRate = 3500, NewWaterIndex = 10, WaterRate = 15000 };

        bill.ElectricFee.Should().Be(875000);
        bill.WaterFee.Should().Be(150000);
        bill.TotalAmount.Should().Be(1625000);
        dto.ElectricFee.Should().Be(875000);
        dto.WaterFee.Should().Be(150000);
        dto.TotalAmount.Should().Be(1625000);
    }

    [Fact]
    public async Task StoredAmounts_ShouldBeUsedByEveryBillMapping()
    {
        var id = await AddBillAsync(563700, 0);
        var service = new BillService(_context);
        var report = await new ReportService(_context).GetFinancialReportDataAsync(new GenerateReportRequestDto());

        foreach (var dto in new[]
                 {
                     (await service.GetAllBillsAsync()).Single(),
                     (await service.GetBillByIdAsync(id))!,
                     report.Bills.Single()
                 })
        {
            dto.ElectricFee.Should().Be(563700);
            dto.WaterFee.Should().Be(0, "số tiền 0 lưu sẵn khác với chưa có số tiền");
            dto.TotalAmount.Should().Be(1213700);
            dto.UtilityChargeDetails.Should().Be("{}");
        }

        report.ElectricFeeCollected.Should().Be(563700);
    }

    [Fact]
    public async Task CreateBillAsync_ManualBill_ShouldLeaveStoredAmountsEmpty()
    {
        await AddBillAsync(null, null);
        var roomId = await _context.Rooms.Select(r => r.Id).SingleAsync();

        var dto = await new BillService(_context).CreateBillAsync(new CreateBillRequest
        {
            RoomId = roomId, Month = 12, Year = 2026, NewElectricIndex = 10, DueDate = new DateTime(2027, 1, 10)
        });

        dto.ElectricAmount.Should().BeNull();
        dto.ElectricFee.Should().Be(35000);
    }
}

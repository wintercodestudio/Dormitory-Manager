using Dormitory.Core.Entities;
using Dormitory.Core.Enums;
using Dormitory.Infrastructure.Data;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Dormitory.UnitTests.Entities;

/// <summary>
/// Kiểm thử đơn vị cho các thực thể Phase 11 (UtilityTariff, TariffTier, UtilityMeterReading)
/// và các ràng buộc cấu hình EF Core SQLite tương ứng
/// </summary>
public class UtilityEntityTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<DormitoryDbContext> _options;
    private readonly DormitoryDbContext _context;

    public UtilityEntityTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        _options = new DbContextOptionsBuilder<DormitoryDbContext>()
            .UseSqlite(_connection)
            .Options;

        _context = new DormitoryDbContext(_options);
        _context.Database.EnsureCreated();
    }

    public void Dispose()
    {
        _context.Dispose();
        _connection.Dispose();
    }

    private Room AddRoom(string roomNumber = "U101")
    {
        var room = new Room
        {
            RoomNumber = roomNumber,
            Building = "Tòa U",
            Floor = 1,
            Capacity = 4,
            PricePerMonth = 500000
        };
        _context.Rooms.Add(room);
        _context.SaveChanges();
        return room;
    }

    private Bill AddBill(Room room, int month = 11, int year = 2026)
    {
        var bill = new Bill
        {
            BillCode = $"HD-{year}{month:D2}-{room.RoomNumber}",
            RoomId = room.Id,
            Month = month,
            Year = year,
            RoomFee = room.PricePerMonth,
            DueDate = new DateTime(year, month, 10)
        };
        _context.Bills.Add(bill);
        _context.SaveChanges();
        return bill;
    }

    [Fact]
    public void UtilityMeterReading_Usage_ShouldBeDifferenceOfIndices()
    {
        var reading = new UtilityMeterReading
        {
            OldElectricIndex = 1200.5m,
            NewElectricIndex = 1350.75m,
            OldWaterIndex = 40m,
            NewWaterIndex = 52.5m
        };

        reading.ElectricUsage.Should().Be(150.25m);
        reading.WaterUsage.Should().Be(12.5m);
    }

    [Fact]
    public void UtilityMeterReading_Usage_ShouldNeverBeNegative()
    {
        var reading = new UtilityMeterReading
        {
            OldElectricIndex = 500m,
            NewElectricIndex = 400m,
            OldWaterIndex = 30m,
            NewWaterIndex = 10m
        };

        reading.ElectricUsage.Should().Be(0);
        reading.WaterUsage.Should().Be(0);
    }

    [Fact]
    public void UtilityMeterReading_IsBilled_ShouldDeriveFromBillId()
    {
        var reading = new UtilityMeterReading();
        reading.IsBilled.Should().BeFalse();

        reading.BillId = 7;
        reading.IsBilled.Should().BeTrue();
    }

    [Fact]
    public void UtilityEntities_DefaultValues_ShouldBeInitializedProperly()
    {
        var tariff = new UtilityTariff();
        tariff.IsTiered.Should().BeTrue();
        tariff.IsActive.Should().BeTrue();
        tariff.Tiers.Should().BeEmpty();
        tariff.CreatedAt.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromSeconds(5));

        var reading = new UtilityMeterReading();
        reading.ReadingDate.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromSeconds(5));
        reading.CreatedAt.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromSeconds(5));
        reading.UpdatedAt.Should().BeNull();
        reading.BillId.Should().BeNull();

        ((int)UtilityType.Electricity).Should().Be(1);
        ((int)UtilityType.Water).Should().Be(2);
    }

    [Fact]
    public void UtilityTariff_WithTiers_ShouldRoundTripDecimalsAndNullUpperBound()
    {
        _context.UtilityTariffs.Add(new UtilityTariff
        {
            Name = "Điện thử nghiệm",
            Type = UtilityType.Electricity,
            IsTiered = true,
            Tiers = new List<TariffTier>
            {
                new() { TierNumber = 1, FromUnit = 0, ToUnit = 100.5m, UnitPrice = 1901.25m },
                new() { TierNumber = 2, FromUnit = 100.5m, ToUnit = null, UnitPrice = 2289 }
            }
        });
        _context.SaveChanges();

        using var fresh = new DormitoryDbContext(_options);
        var loaded = fresh.UtilityTariffs.Include(t => t.Tiers).Single();
        var tiers = loaded.Tiers.OrderBy(t => t.TierNumber).ToList();

        tiers.Should().HaveCount(2);
        tiers[0].ToUnit.Should().Be(100.5m);
        tiers[0].UnitPrice.Should().Be(1901.25m);
        tiers[1].FromUnit.Should().Be(100.5m);
        tiers[1].ToUnit.Should().BeNull();
    }

    [Fact]
    public void UtilityMeterReading_DuplicateRoomAndPeriod_ShouldViolateUniqueIndex()
    {
        var room = AddRoom();
        _context.UtilityMeterReadings.Add(new UtilityMeterReading { RoomId = room.Id, Month = 11, Year = 2026 });
        _context.SaveChanges();

        _context.UtilityMeterReadings.Add(new UtilityMeterReading { RoomId = room.Id, Month = 11, Year = 2026 });
        var act = () => _context.SaveChanges();

        act.Should().Throw<DbUpdateException>();
    }

    [Fact]
    public void UtilityMeterReading_SameRoomDifferentPeriod_ShouldBeAllowed()
    {
        var room = AddRoom();
        _context.UtilityMeterReadings.AddRange(
            new UtilityMeterReading { RoomId = room.Id, Month = 10, Year = 2026 },
            new UtilityMeterReading { RoomId = room.Id, Month = 11, Year = 2026 });

        var act = () => _context.SaveChanges();

        act.Should().NotThrow();
        _context.UtilityMeterReadings.Count().Should().Be(2);
    }

    [Fact]
    public void UtilityTariff_TwoActiveOfSameType_ShouldViolateFilteredUniqueIndex()
    {
        _context.UtilityTariffs.Add(new UtilityTariff { Name = "Nước A", Type = UtilityType.Water, IsTiered = false, FlatRate = 15000, IsActive = true });
        _context.SaveChanges();

        _context.UtilityTariffs.Add(new UtilityTariff { Name = "Nước B", Type = UtilityType.Water, IsTiered = false, FlatRate = 12000, IsActive = true });
        var act = () => _context.SaveChanges();

        act.Should().Throw<DbUpdateException>();
    }

    [Fact]
    public void UtilityTariff_InactiveOrDifferentType_ShouldNotViolateUniqueIndex()
    {
        _context.UtilityTariffs.AddRange(
            new UtilityTariff { Name = "Nước đang dùng", Type = UtilityType.Water, IsTiered = false, FlatRate = 15000, IsActive = true },
            new UtilityTariff { Name = "Nước cũ", Type = UtilityType.Water, IsTiered = false, FlatRate = 12000, IsActive = false },
            new UtilityTariff { Name = "Nước cũ hơn", Type = UtilityType.Water, IsTiered = false, FlatRate = 10000, IsActive = false },
            new UtilityTariff { Name = "Điện đang dùng", Type = UtilityType.Electricity, IsTiered = false, FlatRate = 3500, IsActive = true });

        var act = () => _context.SaveChanges();

        act.Should().NotThrow();
        _context.UtilityTariffs.Count().Should().Be(4);
    }

    [Fact]
    public void TariffTier_DuplicateTierNumberInSameTariff_ShouldViolateUniqueIndex()
    {
        _context.UtilityTariffs.Add(new UtilityTariff
        {
            Name = "Điện lỗi",
            Type = UtilityType.Electricity,
            Tiers = new List<TariffTier>
            {
                new() { TierNumber = 1, FromUnit = 0, ToUnit = 50, UnitPrice = 1000 },
                new() { TierNumber = 1, FromUnit = 50, ToUnit = null, UnitPrice = 2000 }
            }
        });

        var act = () => _context.SaveChanges();

        act.Should().Throw<DbUpdateException>();
    }

    [Fact]
    public void UtilityTariff_Delete_ShouldCascadeDeleteTiers()
    {
        var tariff = new UtilityTariff
        {
            Name = "Điện xóa",
            Type = UtilityType.Electricity,
            IsActive = false,
            Tiers = new List<TariffTier>
            {
                new() { TierNumber = 1, FromUnit = 0, ToUnit = 100, UnitPrice = 1901 },
                new() { TierNumber = 2, FromUnit = 100, ToUnit = null, UnitPrice = 2289 }
            }
        };
        _context.UtilityTariffs.Add(tariff);
        _context.SaveChanges();
        _context.ChangeTracker.Clear();

        _context.Database.ExecuteSqlRaw("DELETE FROM \"UtilityTariffs\" WHERE \"Id\" = {0}", tariff.Id);

        _context.TariffTiers.Count().Should().Be(0);
    }

    [Fact]
    public void Bill_Delete_ShouldSetMeterReadingBillIdToNull()
    {
        var room = AddRoom();
        var bill = AddBill(room);
        _context.UtilityMeterReadings.Add(new UtilityMeterReading
        {
            RoomId = room.Id,
            Month = 11,
            Year = 2026,
            NewElectricIndex = 100,
            BillId = bill.Id
        });
        _context.SaveChanges();
        _context.ChangeTracker.Clear();

        _context.Database.ExecuteSqlRaw("DELETE FROM \"Bills\" WHERE \"Id\" = {0}", bill.Id);

        using var fresh = new DormitoryDbContext(_options);
        var reading = fresh.UtilityMeterReadings.Single();
        reading.BillId.Should().BeNull();
        reading.IsBilled.Should().BeFalse();
        reading.NewElectricIndex.Should().Be(100);
    }

    [Fact]
    public void Room_DeleteWithMeterReadings_ShouldBeRestricted()
    {
        var room = AddRoom();
        _context.UtilityMeterReadings.Add(new UtilityMeterReading { RoomId = room.Id, Month = 11, Year = 2026 });
        _context.SaveChanges();
        _context.ChangeTracker.Clear();

        var act = () => _context.Database.ExecuteSqlRaw("DELETE FROM \"Rooms\" WHERE \"Id\" = {0}", room.Id);

        act.Should().Throw<SqliteException>();
        _context.UtilityMeterReadings.Count().Should().Be(1);
    }

    [Fact]
    public void UtilityMeterReading_ShouldPersistAnomalyFieldsAndLoadRoom()
    {
        var room = AddRoom("U202");
        _context.UtilityMeterReadings.Add(new UtilityMeterReading
        {
            RoomId = room.Id,
            Month = 11,
            Year = 2026,
            OldElectricIndex = 1000,
            NewElectricIndex = 1320,
            HasElectricAnomaly = true,
            AnomalyNotes = "Điện: 320 kWh, gấp 2,1 lần TB 3 kỳ trước (152 kWh)",
            Note = "Công tơ bị mờ"
        });
        _context.SaveChanges();

        using var fresh = new DormitoryDbContext(_options);
        var reading = fresh.UtilityMeterReadings.Include(r => r.Room).Single();

        reading.Room!.RoomNumber.Should().Be("U202");
        reading.HasElectricAnomaly.Should().BeTrue();
        reading.HasWaterAnomaly.Should().BeFalse();
        reading.AnomalyNotes.Should().Contain("320 kWh");
        reading.Note.Should().Be("Công tơ bị mờ");
        reading.ElectricUsage.Should().Be(320);
    }
}

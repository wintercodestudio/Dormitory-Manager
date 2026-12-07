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

namespace Dormitory.UnitTests.Services;

/// <summary>
/// Kiểm thử dịch vụ quản lý biểu giá điện nước (Phase 11 — Task 3) trên SQLite in-memory
/// </summary>
public class UtilityTariffServiceTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<DormitoryDbContext> _options;
    private readonly DormitoryDbContext _context;
    private readonly UtilityTariffService _service;

    public UtilityTariffServiceTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        _options = new DbContextOptionsBuilder<DormitoryDbContext>()
            .UseSqlite(_connection)
            .Options;

        _context = new DormitoryDbContext(_options);
        _context.Database.EnsureCreated();
        _service = new UtilityTariffService(_context, new TariffCalculationService());
    }

    public void Dispose()
    {
        _context.Dispose();
        _connection.Dispose();
    }

    private static SaveUtilityTariffRequest TieredRequest(string name = "Điện bậc thang mới") => new()
    {
        Name = name,
        Type = UtilityType.Electricity,
        IsTiered = true,
        Tiers = new List<TariffTierDto>
        {
            new() { TierNumber = 1, FromUnit = 0, ToUnit = 100, UnitPrice = 1901 },
            new() { TierNumber = 2, FromUnit = 100, ToUnit = null, UnitPrice = 2289 }
        }
    };

    private static SaveUtilityTariffRequest FlatRequest(string name, UtilityType type, decimal rate) => new()
    {
        Name = name,
        Type = type,
        IsTiered = false,
        FlatRate = rate
    };

    private async Task<int> SeedActiveAsync(string name, UtilityType type, decimal rate)
    {
        var tariff = new UtilityTariff { Name = name, Type = type, IsTiered = false, FlatRate = rate, IsActive = true };
        _context.UtilityTariffs.Add(tariff);
        await _context.SaveChangesAsync();
        return tariff.Id;
    }

    private DormitoryDbContext Fresh() => new(_options);

    [Fact]
    public async Task SaveTariffAsync_Create_ShouldPersistInactiveWithOrderedTiers()
    {
        var dto = await _service.SaveTariffAsync(TieredRequest());

        dto.Id.Should().BePositive();
        dto.IsActive.Should().BeFalse();
        dto.Tiers.Select(t => t.TierNumber).Should().Equal(1, 2);

        using var fresh = Fresh();
        var saved = await fresh.UtilityTariffs.Include(t => t.Tiers).SingleAsync();
        saved.Name.Should().Be("Điện bậc thang mới");
        saved.Tiers.Should().HaveCount(2);
    }

    [Fact]
    public async Task SaveTariffAsync_ShouldTrimName()
    {
        var dto = await _service.SaveTariffAsync(FlatRequest("  Nước 2027  ", UtilityType.Water, 16000));

        dto.Name.Should().Be("Nước 2027");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task SaveTariffAsync_EmptyName_ShouldThrow(string name)
    {
        var act = () => _service.SaveTariffAsync(FlatRequest(name, UtilityType.Water, 15000));

        await act.Should().ThrowAsync<ArgumentException>().WithMessage("*Tên biểu giá*");
    }

    [Fact]
    public async Task SaveTariffAsync_InvalidTiers_ShouldThrowAndNotPersist()
    {
        var request = TieredRequest();
        request.Tiers[1].FromUnit = 150; // hở khoảng

        var act = () => _service.SaveTariffAsync(request);

        await act.Should().ThrowAsync<ArgumentException>().WithMessage("*Bậc 2*");
        (await _context.UtilityTariffs.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task SaveTariffAsync_FlatTariff_ShouldDropAnyTiersSent()
    {
        var request = FlatRequest("Điện đồng giá", UtilityType.Electricity, 3500);
        request.Tiers.Add(new TariffTierDto { TierNumber = 1, FromUnit = 0, UnitPrice = 1 });

        var dto = await _service.SaveTariffAsync(request);

        dto.Tiers.Should().BeEmpty();
        (await _context.TariffTiers.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task SaveTariffAsync_Update_ShouldReplaceTiersAndKeepActiveState()
    {
        var created = await _service.SaveTariffAsync(TieredRequest());
        await _service.ActivateTariffAsync(created.Id);

        var update = TieredRequest("Điện bậc thang đã sửa");
        update.Id = created.Id;
        update.Tiers = new List<TariffTierDto>
        {
            new() { TierNumber = 1, FromUnit = 0, ToUnit = 50, UnitPrice = 1000 },
            new() { TierNumber = 2, FromUnit = 50, ToUnit = 150, UnitPrice = 2000 },
            new() { TierNumber = 3, FromUnit = 150, ToUnit = null, UnitPrice = 3000 }
        };

        var dto = await _service.SaveTariffAsync(update);

        dto.Name.Should().Be("Điện bậc thang đã sửa");
        dto.IsActive.Should().BeTrue();
        using var fresh = Fresh();
        var tiers = await fresh.TariffTiers.OrderBy(t => t.TierNumber).ToListAsync();
        tiers.Select(t => t.UnitPrice).Should().Equal(1000m, 2000m, 3000m);
    }

    [Fact]
    public async Task SaveTariffAsync_UpdateChangingType_ShouldThrow()
    {
        var created = await _service.SaveTariffAsync(FlatRequest("Nước", UtilityType.Water, 15000));

        var update = FlatRequest("Nước", UtilityType.Electricity, 15000);
        update.Id = created.Id;
        var act = () => _service.SaveTariffAsync(update);

        await act.Should().ThrowAsync<ArgumentException>().WithMessage("*loại tiện ích*");
    }

    [Fact]
    public async Task SaveTariffAsync_UpdateUnknownId_ShouldThrowKeyNotFound()
    {
        var request = TieredRequest();
        request.Id = 999;

        var act = () => _service.SaveTariffAsync(request);

        await act.Should().ThrowAsync<KeyNotFoundException>();
    }

    [Fact]
    public async Task ActivateTariffAsync_ShouldDeactivateOtherOfSameTypeOnly()
    {
        var oldElectric = await SeedActiveAsync("Điện cũ", UtilityType.Electricity, 3500);
        var water = await SeedActiveAsync("Nước", UtilityType.Water, 15000);
        var created = await _service.SaveTariffAsync(TieredRequest());

        await _service.ActivateTariffAsync(created.Id);

        using var fresh = Fresh();
        (await fresh.UtilityTariffs.FindAsync(created.Id))!.IsActive.Should().BeTrue();
        (await fresh.UtilityTariffs.FindAsync(oldElectric))!.IsActive.Should().BeFalse();
        (await fresh.UtilityTariffs.FindAsync(water))!.IsActive.Should().BeTrue();
    }

    [Fact]
    public async Task ActivateTariffAsync_AlreadyActive_ShouldBeNoOp()
    {
        var id = await SeedActiveAsync("Điện", UtilityType.Electricity, 3500);

        await _service.ActivateTariffAsync(id);

        (await _context.UtilityTariffs.CountAsync(t => t.IsActive)).Should().Be(1);
    }

    [Fact]
    public async Task ActivateTariffAsync_UnknownId_ShouldThrowKeyNotFound()
    {
        var act = () => _service.ActivateTariffAsync(404);

        await act.Should().ThrowAsync<KeyNotFoundException>();
    }

    [Fact]
    public async Task ActivateTariffAsync_InvalidStoredTariff_ShouldThrowAndKeepCurrentActive()
    {
        var current = await SeedActiveAsync("Điện đang dùng", UtilityType.Electricity, 3500);
        var broken = new UtilityTariff { Name = "Điện lỗi", Type = UtilityType.Electricity, IsTiered = true, IsActive = false };
        _context.UtilityTariffs.Add(broken);
        await _context.SaveChangesAsync();

        var act = () => _service.ActivateTariffAsync(broken.Id);

        await act.Should().ThrowAsync<InvalidOperationException>();
        using var fresh = Fresh();
        (await fresh.UtilityTariffs.FindAsync(current))!.IsActive.Should().BeTrue();
    }

    [Fact]
    public async Task GetActiveTariffAsync_ShouldReturnActiveOrNull()
    {
        (await _service.GetActiveTariffAsync(UtilityType.Water)).Should().BeNull();

        await SeedActiveAsync("Nước", UtilityType.Water, 15000);

        var dto = await _service.GetActiveTariffAsync(UtilityType.Water);
        dto!.Name.Should().Be("Nước");
        dto.FlatRate.Should().Be(15000);
    }

    [Fact]
    public async Task GetTariffsAsync_ShouldFilterByTypeAndListActiveFirst()
    {
        await _service.SaveTariffAsync(FlatRequest("Điện phụ", UtilityType.Electricity, 4000));
        await SeedActiveAsync("Điện chính", UtilityType.Electricity, 3500);
        await SeedActiveAsync("Nước", UtilityType.Water, 15000);

        var electric = await _service.GetTariffsAsync(UtilityType.Electricity);
        var all = await _service.GetTariffsAsync();

        electric.Select(t => t.Name).Should().Equal("Điện chính", "Điện phụ");
        all.Should().HaveCount(3);
        all.Last().Type.Should().Be(UtilityType.Water);
    }

    [Fact]
    public async Task DeleteTariffAsync_Inactive_ShouldRemoveTariffAndTiers()
    {
        var created = await _service.SaveTariffAsync(TieredRequest());

        var deleted = await _service.DeleteTariffAsync(created.Id);

        deleted.Should().BeTrue();
        (await _context.UtilityTariffs.CountAsync()).Should().Be(0);
        (await _context.TariffTiers.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task DeleteTariffAsync_Active_ShouldThrow()
    {
        var id = await SeedActiveAsync("Điện", UtilityType.Electricity, 3500);

        var act = () => _service.DeleteTariffAsync(id);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*đang hoạt động*");
    }

    [Fact]
    public async Task DeleteTariffAsync_UnknownId_ShouldReturnFalse()
    {
        (await _service.DeleteTariffAsync(12345)).Should().BeFalse();
    }
}

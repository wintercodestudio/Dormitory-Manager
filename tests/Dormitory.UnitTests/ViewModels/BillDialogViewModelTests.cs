using Dormitory.Application.DTOs;
using Dormitory.Application.Interfaces;
using Dormitory.Core.Entities;
using Dormitory.Core.Enums;
using Dormitory.Desktop.ViewModels;
using FluentAssertions;
using Moq;
using Xunit;

namespace Dormitory.UnitTests.ViewModels;

/// <summary>
/// Kiểm thử hộp thoại lập hóa đơn thủ công
/// </summary>
public class BillDialogViewModelTests
{
    [Fact]
    public void DefaultRates_ShouldMatchBillDefaults()
    {
        var vm = new BillDialogViewModel(Mock.Of<IBillService>(), Mock.Of<IRoomService>());

        vm.ElectricRate.Should().Be(3500).And.Be(new Bill().ElectricRate);
        vm.WaterRate.Should().Be(15000).And.Be(new Bill().WaterRate);
    }

    [Fact]
    public async Task LoadInitialData_ShouldUseActiveFlatTariffRates()
    {
        var vm = CreateViewModel(
            new UtilityTariffDto { Name = "Điện 2027", FlatRate = 3800m },
            new UtilityTariffDto { Name = "Nước 2027", FlatRate = 16500m });

        await vm.LoadInitialDataAsync();

        vm.ElectricRate.Should().Be(3800m);
        vm.WaterRate.Should().Be(16500m);
        vm.TariffNote.Should().BeNull();
    }

    [Fact]
    public async Task LoadInitialData_WhenElectricTariffIsTiered_ShouldKeepDefaultRateAndExplain()
    {
        var vm = CreateViewModel(
            new UtilityTariffDto { Name = "Điện bậc thang", IsTiered = true },
            new UtilityTariffDto { Name = "Nước 2027", FlatRate = 16500m });

        await vm.LoadInitialDataAsync();

        vm.ElectricRate.Should().Be(3500m);
        vm.WaterRate.Should().Be(16500m);
        vm.TariffNote.Should().Contain("Điện bậc thang").And.Contain("một đơn giá").And.Contain("giá mặc định").And.NotContain("Nước 2027");
    }

    [Fact]
    public async Task LoadInitialData_WhenBothTariffsAreTiered_ShouldMentionBoth()
    {
        var vm = CreateViewModel(
            new UtilityTariffDto { Name = "Điện bậc thang", IsTiered = true },
            new UtilityTariffDto { Name = "Nước bậc thang", IsTiered = true });

        await vm.LoadInitialDataAsync();

        vm.WaterRate.Should().Be(15000m);
        vm.TariffNote.Should().Contain("Điện bậc thang").And.Contain("Nước bậc thang");
    }

    [Fact]
    public async Task LoadInitialData_WhenNoActiveTariff_ShouldKeepDefaultRates()
    {
        var vm = CreateViewModel(null, null);

        await vm.LoadInitialDataAsync();

        vm.ElectricRate.Should().Be(3500m);
        vm.WaterRate.Should().Be(15000m);
        vm.TariffNote.Should().BeNull();
        vm.ErrorMessage.Should().BeNull();
    }

    [Fact]
    public async Task LoadInitialData_WhenTariffsFailToLoad_ShouldKeepRoomsAndReportError()
    {
        var rooms = new Mock<IRoomService>();
        rooms.Setup(r => r.GetAllRoomsAsync(It.IsAny<string?>(), It.IsAny<RoomStatus?>())).ReturnsAsync(new List<RoomDto> { new() { Id = 1, RoomNumber = "A101" } });
        var tariffs = new Mock<IUtilityTariffService>();
        tariffs.Setup(t => t.GetActiveTariffAsync(It.IsAny<UtilityType>())).ThrowsAsync(new InvalidOperationException("hỏng"));
        var vm = new BillDialogViewModel(Mock.Of<IBillService>(), rooms.Object, tariffs.Object);

        await vm.LoadInitialDataAsync();

        vm.Rooms.Should().ContainSingle();
        vm.ElectricRate.Should().Be(3500m);
        vm.ErrorMessage.Should().Contain("biểu giá");
    }

    private static BillDialogViewModel CreateViewModel(UtilityTariffDto? electric, UtilityTariffDto? water)
    {
        var rooms = new Mock<IRoomService>();
        rooms.Setup(r => r.GetAllRoomsAsync(It.IsAny<string?>(), It.IsAny<RoomStatus?>())).ReturnsAsync(new List<RoomDto>());
        var tariffs = new Mock<IUtilityTariffService>();
        tariffs.Setup(t => t.GetActiveTariffAsync(UtilityType.Electricity)).ReturnsAsync(electric);
        tariffs.Setup(t => t.GetActiveTariffAsync(UtilityType.Water)).ReturnsAsync(water);
        return new BillDialogViewModel(Mock.Of<IBillService>(), rooms.Object, tariffs.Object);
    }
}

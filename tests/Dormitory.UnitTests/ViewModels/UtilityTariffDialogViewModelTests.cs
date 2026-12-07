using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Dormitory.Application.DTOs;
using Dormitory.Application.Interfaces;
using Dormitory.Application.Services;
using Dormitory.Core.Enums;
using Dormitory.Desktop.Services;
using Dormitory.Desktop.ViewModels;
using FluentAssertions;
using Moq;
using Xunit;

namespace Dormitory.UnitTests.ViewModels;

/// <summary>
/// Kiểm thử hộp thoại quản lý biểu giá điện nước (dùng bộ tính tiền thật)
/// </summary>
public class UtilityTariffDialogViewModelTests
{
    private readonly Mock<IUtilityTariffService> _tariffService = new();
    private readonly Mock<IDialogService> _dialogService = new();

    private static UtilityTariffDto TieredElectric(bool active = true) => new()
    {
        Id = 1,
        Name = "Điện bậc thang",
        Type = UtilityType.Electricity,
        IsTiered = true,
        IsActive = active,
        Tiers =
        {
            new TariffTierDto { TierNumber = 1, FromUnit = 0, ToUnit = 50, UnitPrice = 2000 },
            new TariffTierDto { TierNumber = 2, FromUnit = 50, ToUnit = 100, UnitPrice = 2500 },
            new TariffTierDto { TierNumber = 3, FromUnit = 100, ToUnit = null, UnitPrice = 3000 }
        }
    };

    private static UtilityTariffDto FlatWater() => new()
    {
        Id = 2, Name = "Nước đồng giá", Type = UtilityType.Water, IsTiered = false, FlatRate = 15000, IsActive = false
    };

    private UtilityTariffDialogViewModel Create(params UtilityTariffDto[] tariffs)
    {
        _tariffService.Setup(s => s.GetTariffsAsync(null)).ReturnsAsync(tariffs.ToList());
        return new UtilityTariffDialogViewModel(_tariffService.Object, new TariffCalculationService(), _dialogService.Object);
    }

    [Fact]
    public async Task Load_ShouldSelectFirstAndKeepTierBoundaries()
    {
        var vm = Create(TieredElectric(), FlatWater());

        await vm.LoadTariffsAsync();

        vm.SelectedTariff!.Id.Should().Be(1);
        vm.EditId.Should().Be(1);
        vm.IsTiered.Should().BeTrue();
        vm.IsFlat.Should().BeFalse();
        vm.Tiers.Select(t => (t.TierNumber, t.FromUnit, t.ToUnit, t.IsLast)).Should().Equal(
            (1, 0m, (decimal?)50m, false),
            (2, 50m, (decimal?)100m, false),
            (3, 100m, (decimal?)null, true));
        vm.UnitLabel.Should().Be("kWh");
    }

    [Fact]
    public async Task Load_ActiveTariff_ShouldDisableActivateAndDelete()
    {
        var vm = Create(TieredElectric(active: true));

        await vm.LoadTariffsAsync();

        vm.ActivateCommand.CanExecute(null).Should().BeFalse();
        vm.DeleteCommand.CanExecute(null).Should().BeFalse();
    }

    [Fact]
    public async Task Load_Empty_ShouldStartNewTariff()
    {
        var vm = Create();

        await vm.LoadTariffsAsync();

        vm.IsNew.Should().BeTrue();
        vm.EditorTitle.Should().Be("Biểu giá mới");
        vm.IsFlat.Should().BeTrue();
    }

    [Fact]
    public async Task TestUsage_ShouldCalculateAcrossTiers()
    {
        var vm = Create(TieredElectric());
        await vm.LoadTariffsAsync();

        vm.TestUsage = 120;

        // 50 × 2.000 + 50 × 2.500 + 20 × 3.000 = 285.000
        vm.TestResult.Should().StartWith("120 kWh = 285.000 đ");
        vm.TestResult.Should().Contain("Bậc 3: 20 × 3.000 = 60.000 đ");
    }

    [Fact]
    public async Task ChangeTierUpperBound_ShouldRechainNextTier()
    {
        var vm = Create(TieredElectric());
        await vm.LoadTariffsAsync();

        vm.Tiers[0].ToUnit = 60;

        vm.Tiers[1].FromUnit.Should().Be(60);
        vm.Tiers[1].RangeText.Should().Be("Từ trên 60 đến 100");
    }

    [Fact]
    public async Task AddTier_ShouldCapPreviousLastAndAppendUnlimitedTier()
    {
        var vm = Create(TieredElectric());
        await vm.LoadTariffsAsync();

        vm.AddTier();

        vm.Tiers.Should().HaveCount(4);
        vm.Tiers[2].ToUnit.Should().Be(200);
        vm.Tiers[2].IsLast.Should().BeFalse();
        vm.Tiers[3].FromUnit.Should().Be(200);
        vm.Tiers[3].ToUnit.Should().BeNull();
        vm.Tiers[3].IsLast.Should().BeTrue();
        vm.Tiers[3].UnitPrice.Should().Be(3000);
    }

    [Fact]
    public async Task RemoveLastTier_ShouldMakePreviousUnlimited()
    {
        var vm = Create(TieredElectric());
        await vm.LoadTariffsAsync();

        vm.RemoveTier(vm.Tiers[2]);

        vm.Tiers.Should().HaveCount(2);
        vm.Tiers[1].IsLast.Should().BeTrue();
        vm.Tiers[1].ToUnit.Should().BeNull();
    }

    [Fact]
    public async Task RemoveTier_ShouldKeepAtLeastOne()
    {
        var vm = Create();
        await vm.LoadTariffsAsync();
        vm.IsTiered = true;

        vm.RemoveTier(vm.Tiers[0]);

        vm.Tiers.Should().HaveCount(1);
    }

    [Fact]
    public async Task SaveNewTiered_ShouldSendChainedTiersAndReload()
    {
        SaveUtilityTariffRequest? sent = null;
        _tariffService.Setup(s => s.SaveTariffAsync(It.IsAny<SaveUtilityTariffRequest>()))
            .Callback<SaveUtilityTariffRequest>(r => sent = r)
            .ReturnsAsync(new UtilityTariffDto { Id = 7, IsActive = false });
        var vm = Create();
        await vm.LoadTariffsAsync();
        vm.Name = "Điện 2027";
        vm.IsTiered = true;
        vm.Tiers[0].UnitPrice = 1800;
        vm.AddTier();
        vm.Tiers[1].UnitPrice = 2200;

        await vm.SaveAsync();

        vm.ErrorMessage.Should().BeNull();
        vm.StatusMessage.Should().Contain("Kích hoạt");
        sent!.Id.Should().BeNull();
        sent.Type.Should().Be(UtilityType.Electricity);
        sent.Tiers.Select(t => (t.TierNumber, t.FromUnit, t.ToUnit, t.UnitPrice)).Should().Equal(
            (1, 0m, (decimal?)100m, 1800m),
            (2, 100m, (decimal?)null, 2200m));
        _tariffService.Verify(s => s.GetTariffsAsync(null), Times.Exactly(2));
    }

    [Fact]
    public async Task Save_MissingTierPrice_ShouldShowErrorWithoutCallingService()
    {
        var vm = Create();
        await vm.LoadTariffsAsync();
        vm.Name = "Điện";
        vm.IsTiered = true;
        vm.Tiers[0].UnitPrice = null;

        await vm.SaveAsync();

        vm.ErrorMessage.Should().Be("Vui lòng nhập đơn giá cho mọi bậc.");
        vm.TestResult.Should().Be("Nhập đơn giá cho mọi bậc để thử tính.");
        _tariffService.Verify(s => s.SaveTariffAsync(It.IsAny<SaveUtilityTariffRequest>()), Times.Never);
    }

    [Fact]
    public async Task Save_ServiceRejects_ShouldShowMessageWithoutParameterName()
    {
        _tariffService.Setup(s => s.SaveTariffAsync(It.IsAny<SaveUtilityTariffRequest>()))
            .ThrowsAsync(new ArgumentException("Tên biểu giá không được để trống.", "request"));
        var vm = Create();
        await vm.LoadTariffsAsync();

        await vm.SaveAsync();

        vm.ErrorMessage.Should().Be("Tên biểu giá không được để trống.");
        vm.IsBusy.Should().BeFalse();
    }

    [Fact]
    public async Task Activate_Confirmed_ShouldCallService()
    {
        _dialogService.Setup(d => d.ShowConfirmAsync(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(true);
        var vm = Create(FlatWater());
        await vm.LoadTariffsAsync();

        vm.ActivateCommand.CanExecute(null).Should().BeTrue();
        await vm.ActivateAsync();

        _tariffService.Verify(s => s.ActivateTariffAsync(2), Times.Once);
        vm.StatusMessage.Should().Be("Đã kích hoạt biểu giá.");
    }

    [Fact]
    public async Task Delete_NotConfirmed_ShouldNotCallService()
    {
        _dialogService.Setup(d => d.ShowConfirmAsync(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(false);
        var vm = Create(FlatWater());
        await vm.LoadTariffsAsync();

        await vm.DeleteAsync();

        _tariffService.Verify(s => s.DeleteTariffAsync(It.IsAny<int>()), Times.Never);
    }

    [Fact]
    public async Task SelectFlatWater_ShouldShowFlatCalculation()
    {
        var vm = Create(TieredElectric(), FlatWater());
        await vm.LoadTariffsAsync();

        vm.SelectedTariff = vm.Tariffs[1];
        vm.TestUsage = 10;

        vm.IsFlat.Should().BeTrue();
        vm.UnitLabel.Should().Be("m³");
        vm.TestResult.Should().Be("10 m³ = 150.000 đ");
    }

    [Fact]
    public async Task Delete_Confirmed_ShouldDeleteAndReload()
    {
        _dialogService.Setup(d => d.ShowConfirmAsync(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(true);
        _tariffService.Setup(s => s.DeleteTariffAsync(2)).ReturnsAsync(true);
        var vm = Create(FlatWater());
        await vm.LoadTariffsAsync();

        await vm.DeleteAsync();

        _tariffService.Verify(s => s.DeleteTariffAsync(2), Times.Once);
        _tariffService.Verify(s => s.GetTariffsAsync(null), Times.Exactly(2));
        vm.StatusMessage.Should().Be("Đã xóa biểu giá.");
    }

    [Fact]
    public async Task RemovedTier_ShouldBeDetachedFromDialog()
    {
        var vm = Create(TieredElectric());
        await vm.LoadTariffsAsync();
        var removed = vm.Tiers[1];
        vm.RemoveTier(removed);
        var fromBefore = vm.Tiers[1].FromUnit;

        removed.ToUnit = 999;

        vm.Tiers[1].FromUnit.Should().Be(fromBefore, "bậc đã xóa không được kích hoạt nối bậc nữa");
        removed.RemoveAction.Should().BeNull();
    }

    [Fact]
    public void SaveCommand_ShouldBeDisabledWhileBusy()
    {
        var vm = Create();

        vm.IsBusy = true;

        vm.SaveCommand.CanExecute(null).Should().BeFalse();
    }
}

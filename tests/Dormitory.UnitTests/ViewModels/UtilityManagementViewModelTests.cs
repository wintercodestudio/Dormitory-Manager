using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Dormitory.Application.DTOs;
using Dormitory.Application.Interfaces;
using Dormitory.Core.Enums;
using Dormitory.Desktop.Services;
using Dormitory.Desktop.ViewModels;
using FluentAssertions;
using Moq;
using Xunit;

namespace Dormitory.UnitTests.ViewModels;

/// <summary>
/// Kiểm thử màn hình quản lý chỉ số điện nước (các luồng không mở cửa sổ)
/// </summary>
public class UtilityManagementViewModelTests
{
    private readonly Mock<IMeterReadingService> _meterService = new();
    private readonly Mock<IUtilityExcelService> _excelService = new();
    private readonly Mock<IUtilityTariffService> _tariffService = new();
    private readonly Mock<ITariffCalculationService> _calculator = new();
    private readonly Mock<IRoomService> _roomService = new();
    private readonly Mock<IDialogService> _dialogService = new();
    private readonly Mock<IFileService> _fileService = new();

    private static readonly List<MeterReadingDto> PeriodReadings = new()
    {
        new() { Id = 1, RoomId = 1, RoomNumber = "101", Building = "A", ElectricUsage = 120, WaterUsage = 8 },
        new() { Id = 2, RoomId = 2, RoomNumber = "102", Building = "A", ElectricUsage = 480, WaterUsage = 9, HasElectricAnomaly = true },
        new() { Id = 3, RoomId = 3, RoomNumber = "201", Building = "B", ElectricUsage = 100, WaterUsage = 5, IsBilled = true, BillCode = "HD-01" }
    };

    public UtilityManagementViewModelTests()
    {
        _roomService.Setup(r => r.GetAllRoomsAsync(It.IsAny<string?>(), It.IsAny<RoomStatus?>()))
            .ReturnsAsync(new List<RoomDto>
            {
                new() { Id = 1, Building = "A", RoomNumber = "101" },
                new() { Id = 2, Building = "A", RoomNumber = "102" },
                new() { Id = 3, Building = "B", RoomNumber = "201" },
                new() { Id = 4, Building = "B", RoomNumber = "202" }
            });
        _meterService.Setup(m => m.GetReadingsAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), false))
            .ReturnsAsync(PeriodReadings);
        _tariffService.Setup(t => t.GetActiveTariffAsync(UtilityType.Electricity))
            .ReturnsAsync(new UtilityTariffDto { Name = "Điện EVN bậc thang" });
        _tariffService.Setup(t => t.GetActiveTariffAsync(UtilityType.Water))
            .ReturnsAsync((UtilityTariffDto?)null);
    }

    private UtilityManagementViewModel Create() => new(
        _meterService.Object, _excelService.Object, _tariffService.Object, _calculator.Object,
        _roomService.Object, _dialogService.Object, _fileService.Object);

    [Fact]
    public async Task Load_ShouldFillReadingsKpisBuildingsAndTariffs()
    {
        var vm = Create();

        await vm.LoadReadingsAsync();

        vm.Readings.Should().HaveCount(3);
        vm.TotalRooms.Should().Be(4);
        vm.RecordedRooms.Should().Be(3);
        vm.TotalElectricUsage.Should().Be(700);
        vm.TotalWaterUsage.Should().Be(22);
        vm.AnomalyCount.Should().Be(1);
        vm.BilledCount.Should().Be(1);
        vm.Buildings.Should().Equal(UtilityManagementViewModel.AllBuildingsOption, "A", "B");
        vm.ActiveElectricTariffName.Should().Be("Điện EVN bậc thang");
        vm.ActiveWaterTariffName.Should().Be("Chưa có biểu giá hoạt động");
        vm.IsLoading.Should().BeFalse();
        vm.IsEmpty.Should().BeFalse();
    }

    [Fact]
    public async Task AnomaliesOnly_ShouldFilterGridButKeepPeriodKpis()
    {
        _meterService.Setup(m => m.GetReadingsAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), true))
            .ReturnsAsync(new List<MeterReadingDto> { PeriodReadings[1] });
        var vm = Create();
        await vm.LoadReadingsAsync();

        vm.AnomaliesOnly = true;
        await vm.LoadReadingsAsync();

        vm.Readings.Should().ContainSingle().Which.Id.Should().Be(2);
        vm.RecordedRooms.Should().Be(3);
        vm.TotalElectricUsage.Should().Be(700);
    }

    [Fact]
    public async Task SelectBuilding_ShouldReloadWithBuildingFilter()
    {
        var vm = Create();
        await vm.LoadReadingsAsync();

        vm.SelectedBuilding = "B";
        await vm.LoadReadingsAsync();

        _meterService.Verify(m => m.GetReadingsAsync(It.IsAny<int>(), It.IsAny<int>(), "B", false), Times.AtLeastOnce);
        vm.TotalRooms.Should().Be(2);
    }

    [Fact]
    public async Task Load_StaleResult_ShouldNotOverwriteNewerResult()
    {
        var slow = new TaskCompletionSource<List<MeterReadingDto>>();
        _meterService.Setup(m => m.GetReadingsAsync(1, It.IsAny<int>(), It.IsAny<string?>(), false))
            .Returns(slow.Task);
        _meterService.Setup(m => m.GetReadingsAsync(2, It.IsAny<int>(), It.IsAny<string?>(), false))
            .ReturnsAsync(new List<MeterReadingDto> { PeriodReadings[0] });
        var vm = Create();

        vm.SelectedMonth = 1;   // lần nạp tháng 1 đang chờ
        vm.SelectedMonth = 2;   // lần nạp tháng 2 xong trước
        await vm.LoadReadingsAsync();
        slow.SetResult(PeriodReadings);
        await Task.Yield();

        vm.Readings.Should().ContainSingle().Which.Id.Should().Be(1);
        vm.RecordedRooms.Should().Be(1);
    }

    [Fact]
    public async Task Load_Failure_ShouldShowMessage()
    {
        _meterService.Setup(m => m.GetReadingsAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), false))
            .ThrowsAsync(new InvalidOperationException("Hỏng CSDL"));
        var vm = Create();

        await vm.LoadReadingsAsync();

        _dialogService.Verify(d => d.ShowMessageAsync("Lỗi nạp dữ liệu", "Hỏng CSDL"), Times.Once);
        vm.IsLoading.Should().BeFalse();
    }

    [Fact]
    public async Task DeleteBilledReading_ShouldRefuse()
    {
        var vm = Create();

        await vm.DeleteReadingItemAsync(PeriodReadings[2]);

        _dialogService.Verify(d => d.ShowMessageAsync("Không thể xóa", It.Is<string>(m => m.Contains("HD-01"))), Times.Once);
        _meterService.Verify(m => m.DeleteReadingAsync(It.IsAny<int>()), Times.Never);
    }

    [Fact]
    public async Task EditBilledReading_ShouldRefuseWithoutOpeningDialog()
    {
        var vm = Create();

        await vm.EditReadingItemAsync(PeriodReadings[2]);

        _dialogService.Verify(d => d.ShowMessageAsync("Không thể sửa", It.IsAny<string>()), Times.Once);
        _meterService.Verify(m => m.GetPreviousIndicesAsync(It.IsAny<int>(), It.IsAny<int>()), Times.Never);
    }

    [Fact]
    public async Task DeleteConfirmed_ShouldDeleteAndReload()
    {
        _dialogService.Setup(d => d.ShowConfirmAsync(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(true);
        _meterService.Setup(m => m.DeleteReadingAsync(1)).ReturnsAsync(true);
        var vm = Create();

        await vm.DeleteReadingItemAsync(PeriodReadings[0]);

        _meterService.Verify(m => m.DeleteReadingAsync(1), Times.Once);
        vm.Readings.Should().HaveCount(3);
    }

    [Fact]
    public async Task DeleteCommand_ShouldRequireSelection()
    {
        var vm = Create();
        vm.DeleteReadingCommand.CanExecute(null).Should().BeFalse();

        vm.SelectedReading = PeriodReadings[0];

        vm.DeleteReadingCommand.CanExecute(null).Should().BeTrue();
        vm.EditReadingCommand.CanExecute(null).Should().BeTrue();
        await Task.CompletedTask;
    }

    [Fact]
    public async Task ExportTemplate_ShouldSaveWorkbookForSelectedPeriodAndBuilding()
    {
        var bytes = new byte[] { 1, 2, 3 };
        _excelService.Setup(e => e.ExportMeterReadingTemplateAsync(11, 2026, "A")).ReturnsAsync(bytes);
        var vm = Create();
        await vm.LoadReadingsAsync();
        vm.SelectedMonth = 11;
        vm.SelectedYear = 2026;
        vm.SelectedBuilding = "A";

        await vm.ExportTemplateAsync();

        _fileService.Verify(f => f.SaveFileAsync(It.Is<string>(n => !n.EndsWith(".xlsx")), "xlsx", "Tệp Excel", bytes), Times.Once);
    }

    [Fact]
    public async Task Import_Cancelled_ShouldDoNothing()
    {
        _fileService.Setup(f => f.OpenFileWithNameAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string[]>()))
            .ReturnsAsync((OpenedFile?)null);
        var vm = Create();

        await vm.ImportExcelAsync();

        _excelService.Verify(e => e.PreviewImportAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<int>()), Times.Never);
    }

    [Fact]
    public async Task Import_FileErrors_ShouldShowThemWithoutOpeningPreview()
    {
        _fileService.Setup(f => f.OpenFileWithNameAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string[]>()))
            .ReturnsAsync(new OpenedFile("sai.xlsx", new byte[] { 9 }));
        _excelService.Setup(e => e.PreviewImportAsync(It.IsAny<Stream>(), "sai.xlsx", It.IsAny<int>(), It.IsAny<int>()))
            .ReturnsAsync(new MeterReadingImportPreview { FileErrors = { "Tệp thuộc kỳ 10/2026, không phải kỳ đang chọn." } });
        var vm = Create();

        await vm.ImportExcelAsync();

        _dialogService.Verify(d => d.ShowMessageAsync("Tệp không hợp lệ", It.Is<string>(m => m.Contains("10/2026"))), Times.Once);
        _excelService.Verify(e => e.CommitImportAsync(It.IsAny<MeterReadingImportPreview>()), Times.Never);
    }

    [Fact]
    public async Task Import_EmptyFile_ShouldTellUser()
    {
        _fileService.Setup(f => f.OpenFileWithNameAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string[]>()))
            .ReturnsAsync(new OpenedFile("rong.xlsx", new byte[] { 9 }));
        _excelService.Setup(e => e.PreviewImportAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<int>()))
            .ReturnsAsync(new MeterReadingImportPreview());
        var vm = Create();

        await vm.ImportExcelAsync();

        _dialogService.Verify(d => d.ShowMessageAsync("Tệp trống", It.IsAny<string>()), Times.Once);
    }

    [Fact]
    public void ToolbarEditDelete_ShouldBeDisabledForBilledReading()
    {
        var vm = Create();

        vm.SelectedReading = PeriodReadings[2];

        vm.EditReadingCommand.CanExecute(null).Should().BeFalse();
        vm.DeleteReadingCommand.CanExecute(null).Should().BeFalse();
    }
}

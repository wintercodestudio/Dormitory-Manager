using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using ClosedXML.Excel;
using Dormitory.Application.DTOs;
using Dormitory.Application.Interfaces;
using Dormitory.Core.Enums;
using Dormitory.Desktop.Services;
using Dormitory.Desktop.ViewModels;
using Dormitory.Desktop.Views;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Dormitory.E2ETests.Journeys;

/// <summary>
/// Kiểm thử E2E headless màn hình Điện Nước (Phase 11 Task 5): điều hướng, ghi chỉ số tay,
/// vòng xuất mẫu → điền → nhập Excel, và hộp thoại biểu giá
/// </summary>
public class UtilityMeteringE2ETests : IDisposable
{
    private readonly TestFixture _fixture = new();

    [AvaloniaFact]
    public async Task Navigate_ToUtilities_ShouldRenderScreenWithSeededTariffs()
    {
        var mainVm = _fixture.CreateMainWindowViewModel();

        mainVm.NavigateToUtilitiesCommand.Execute(null);
        var vm = mainVm.CurrentView.Should().BeOfType<UtilityManagementViewModel>().Subject;
        await vm.LoadReadingsAsync();

        mainVm.ActiveMenu.Should().Be("Utilities");
        vm.TotalRooms.Should().BeGreaterThan(0);
        vm.ActiveElectricTariffName.Should().NotBe("Chưa có biểu giá hoạt động", "dữ liệu mẫu có biểu giá điện đang áp dụng");

        // Dựng màn hình thật để bắt lỗi XAML / binding lúc chạy
        var window = new Window { Content = new UtilityManagementView { DataContext = vm } };
        window.Show();
        window.Close();
    }

    [AvaloniaFact]
    public async Task AddReading_ThroughDialog_ShouldAppearInGridAndKpis()
    {
        var vm = _fixture.CreateUtilityManagementViewModel();
        await vm.LoadReadingsAsync();
        var recordedBefore = vm.RecordedRooms;

        _fixture.DialogService.OnShowDialogAsync = async window =>
        {
            window.Should().BeOfType<MeterReadingDialogWindow>();
            window.Show();
            var dialogVm = (MeterReadingDialogViewModel)window.DataContext!;
            dialogVm.SelectedRoom = dialogVm.Rooms.First(r => r.RoomNumber == "A101");
            dialogVm.OldElectricIndex = 1000;
            dialogVm.NewElectricIndex = 1125;
            dialogVm.OldWaterIndex = 50;
            dialogVm.NewWaterIndex = 56;
            await dialogVm.SaveAsync();
            dialogVm.ErrorMessage.Should().BeNull();
            window.Close();
            return true;
        };

        await vm.AddReadingAsync();

        vm.RecordedRooms.Should().Be(recordedBefore + 1);
        var row = vm.Readings.Single(r => r.RoomNumber == "A101");
        row.ElectricUsage.Should().Be(125);
        row.WaterUsage.Should().Be(6);
        vm.TotalElectricUsage.Should().BeGreaterThanOrEqualTo(125);

        // Dựng lưới có dữ liệu để chạy cả template dòng (nút sửa / xóa, nhãn hóa đơn)
        var window = new Window { Content = new UtilityManagementView { DataContext = vm } };
        window.Show();
        vm.SelectedReading = row;
        window.Close();
    }

    [AvaloniaFact]
    public async Task ExcelRoundTrip_ExportFillImport_ShouldSaveFilledRoomsOnly()
    {
        var vm = _fixture.CreateUtilityManagementViewModel();
        await vm.LoadReadingsAsync();

        // 1. Xuất mẫu
        await vm.ExportTemplateAsync();
        _fixture.FileService.LastSavedExtension.Should().Be("xlsx");
        var template = _fixture.FileService.LastSavedBytes!;

        // 2. Điền chỉ số cho phòng đầu tiên, các phòng khác để trống (bỏ qua)
        byte[] filled;
        string roomNumber;
        using (var workbook = new XLWorkbook(new MemoryStream(template)))
        {
            var sheet = workbook.Worksheets.First();
            roomNumber = sheet.Cell(2, 3).GetString();
            // Chỉ số cũ do hệ thống điền sẵn (nếu phòng có lịch sử) được giữ nguyên
            var oldElectric = sheet.Cell(2, 4).IsEmpty() ? 0m : sheet.Cell(2, 4).GetValue<decimal>();
            var oldWater = sheet.Cell(2, 6).IsEmpty() ? 0m : sheet.Cell(2, 6).GetValue<decimal>();
            sheet.Cell(2, 4).Value = oldElectric;
            sheet.Cell(2, 5).Value = oldElectric + 210;
            sheet.Cell(2, 6).Value = oldWater;
            sheet.Cell(2, 7).Value = oldWater + 9;
            using var output = new MemoryStream();
            workbook.SaveAs(output);
            filled = output.ToArray();
        }

        // 3. Nhập lại: xem trước rồi lưu qua hộp thoại thật
        _fixture.FileService.NextOpenedFile = new OpenedFile("chi-so.xlsx", filled);
        UtilityImportDialogViewModel? previewVm = null;
        _fixture.DialogService.OnShowDialogAsync = async window =>
        {
            window.Should().BeOfType<UtilityImportDialogWindow>();
            window.Show();
            previewVm = (UtilityImportDialogViewModel)window.DataContext!;
            previewVm.ValidCount.Should().Be(1);
            previewVm.ErrorCount.Should().Be(0);
            previewVm.SkippedCount.Should().BeGreaterThan(0);
            await previewVm.CommitCommand.ExecuteAsync(null);
            window.Close();
            return true;
        };

        await vm.ImportExcelAsync();

        previewVm.Should().NotBeNull();
        previewVm!.Result!.Inserted.Should().Be(1);
        _fixture.DialogService.Messages.Should().Contain(m => m.StartsWith("Đã lưu chỉ số"));
        var saved = vm.Readings.Single(r => r.RoomNumber == roomNumber);
        saved.ElectricUsage.Should().Be(210);
        saved.WaterUsage.Should().Be(9);
        (await _fixture.Context.UtilityMeterReadings.CountAsync()).Should().Be(1);
    }

    [AvaloniaFact]
    public async Task TariffDialog_ShouldRenderAndCalculateSeededTariff()
    {
        var vm = _fixture.CreateUtilityManagementViewModel();
        UtilityTariffDialogViewModel? tariffVm = null;
        _fixture.DialogService.OnShowDialogAsync = window =>
        {
            window.Should().BeOfType<UtilityTariffDialogWindow>();
            window.Show();
            tariffVm = (UtilityTariffDialogViewModel)window.DataContext!;
            window.Close();
            return Task.FromResult<object?>(true);
        };

        await vm.ManageTariffsAsync();

        tariffVm.Should().NotBeNull();
        tariffVm!.Tariffs.Should().HaveCountGreaterOrEqualTo(3);
        var tiered = tariffVm.Tariffs.First(t => t.IsTiered);
        tariffVm.SelectedTariff = tiered;
        tariffVm.TestUsage = 100;
        tariffVm.TestResult.Should().StartWith("100 kWh = ").And.NotContain("chưa hợp lệ");
        tariffVm.Tiers.Last().IsLast.Should().BeTrue();
    }

    [AvaloniaFact]
    public async Task ManualBillDialog_ShouldFollowActiveElectricTariff()
    {
        var tariffs = _fixture.GetService<IUtilityTariffService>();
        var flat = await tariffs.SaveTariffAsync(new SaveUtilityTariffRequest
        {
            Name = "Điện 2027", Type = UtilityType.Electricity, FlatRate = 3800m
        });
        await tariffs.ActivateTariffAsync(flat.Id);
        var flatDialog = await OpenManualBillDialogAsync();
        flatDialog.ElectricRate.Should().Be(3800m);
        flatDialog.TariffNote.Should().BeNull();

        var tiered = (await tariffs.GetTariffsAsync(UtilityType.Electricity)).First(t => t.IsTiered);
        await tariffs.ActivateTariffAsync(tiered.Id);
        (await OpenManualBillDialogAsync()).TariffNote.Should().Contain(tiered.Name);
    }

    private async Task<BillDialogViewModel> OpenManualBillDialogAsync()
    {
        BillDialogViewModel? opened = null;
        _fixture.DialogService.OnShowDialogAsync = dialog =>
        {
            opened = (BillDialogViewModel)dialog.DataContext!;
            return Task.FromResult<object?>(false);
        };
        await _fixture.CreateBillListViewModel().CreateBillAsync();
        return opened!;
    }

    public void Dispose() => _fixture.Dispose();
}

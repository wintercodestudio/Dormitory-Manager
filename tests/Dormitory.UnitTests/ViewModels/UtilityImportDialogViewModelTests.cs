using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Dormitory.Application.DTOs;
using Dormitory.Application.Interfaces;
using Dormitory.Desktop.ViewModels;
using FluentAssertions;
using Moq;
using Xunit;

namespace Dormitory.UnitTests.ViewModels;

/// <summary>
/// Kiểm thử hộp thoại xem trước nhập chỉ số từ Excel
/// </summary>
public class UtilityImportDialogViewModelTests
{
    private readonly Mock<IUtilityExcelService> _excelService = new();

    private static MeterReadingImportPreview CreatePreview(bool withError = true)
    {
        var rows = new List<MeterReadingImportRow>
        {
            new() { RowNumber = 2, RoomId = 1, Building = "A", RoomNumber = "101", OldElectricIndex = 100, NewElectricIndex = 150, OldWaterIndex = 10, NewWaterIndex = 12 },
            new() { RowNumber = 3, RoomId = 2, Building = "A", RoomNumber = "102", OldElectricIndex = 100, NewElectricIndex = 900, OldWaterIndex = 10, NewWaterIndex = 11, HasElectricAnomaly = true, AnomalyNotes = "Điện: 800 kWh" },
            new() { RowNumber = 4, RoomId = 3, Building = "A", RoomNumber = "103", OldElectricIndex = 5, NewElectricIndex = 6, OldWaterIndex = 1, NewWaterIndex = 2, Warnings = { "Chỉ số cũ khác hệ thống" } },
            new() { RowNumber = 5, RoomId = 4, Building = "A", RoomNumber = "104", IsSkipped = true }
        };
        if (withError)
        {
            rows.Add(new() { RowNumber = 6, Building = "Z", RoomNumber = "999", Errors = { "Không tìm thấy phòng" } });
        }

        return new MeterReadingImportPreview { Month = 11, Year = 2026, FileName = "chi-so.xlsx", Rows = rows };
    }

    [Fact]
    public void Constructor_ShouldClassifyRowsAndCount()
    {
        var vm = new UtilityImportDialogViewModel(_excelService.Object, CreatePreview());

        vm.ValidCount.Should().Be(3);
        vm.ErrorCount.Should().Be(1);
        vm.SkippedCount.Should().Be(1);
        vm.AnomalyCount.Should().Be(1);
        vm.WarningCount.Should().Be(1);
        vm.DialogTitle.Should().Contain("11/2026").And.Contain("chi-so.xlsx");
        vm.CommitHint.Should().Contain("3 phòng").And.Contain("1 dòng lỗi");
    }

    [Fact]
    public void WithErrors_ShouldShowOnlyProblemRowsByDefault()
    {
        var vm = new UtilityImportDialogViewModel(_excelService.Object, CreatePreview());

        vm.ShowProblemsOnly.Should().BeTrue();
        vm.Rows.Select(r => r.State).Should().BeEquivalentTo(new[]
        {
            ImportRowState.Anomaly, ImportRowState.Warning, ImportRowState.Error
        });

        vm.ShowProblemsOnly = false;

        vm.Rows.Should().HaveCount(5);
    }

    [Fact]
    public void WithoutErrors_ShouldShowAllRows()
    {
        var vm = new UtilityImportDialogViewModel(_excelService.Object, CreatePreview(withError: false));

        vm.ShowProblemsOnly.Should().BeFalse();
        vm.Rows.Should().HaveCount(4);
        vm.CommitHint.Should().Be("Sẽ lưu 3 phòng.");
    }

    [Fact]
    public void RowItem_ShouldFormatTexts()
    {
        var vm = new UtilityImportDialogViewModel(_excelService.Object, CreatePreview());
        vm.ShowProblemsOnly = false;

        var anomaly = vm.Rows.Single(r => r.RowNumber == 3);
        anomaly.ElectricText.Should().Be("100 → 900");
        anomaly.RoomText.Should().Be("102 (A)");
        anomaly.StateText.Should().Be("Đột biến");
        anomaly.MessageText.Should().Contain("Điện: 800 kWh");

        var skipped = vm.Rows.Single(r => r.RowNumber == 5);
        skipped.ElectricText.Should().Be("— → —");
        skipped.MessageText.Should().Contain("Chưa nhập chỉ số mới");
    }

    [Fact]
    public async Task Commit_ShouldCallServiceAndClose()
    {
        var preview = CreatePreview();
        _excelService.Setup(s => s.CommitImportAsync(preview))
            .ReturnsAsync(new MeterReadingImportResult { Inserted = 2, Updated = 1, Skipped = 1, Failed = 1, Errors = { "Dòng 6: Không tìm thấy phòng" } });
        var vm = new UtilityImportDialogViewModel(_excelService.Object, preview);
        bool? closed = null;
        vm.CloseAction = r => closed = r;

        await vm.CommitCommand.ExecuteAsync(null);

        closed.Should().BeTrue();
        vm.Result.Should().NotBeNull();
        vm.ResultSummary.Should().Contain("Thêm mới 2").And.Contain("ghi đè 1").And.Contain("Dòng 6");
    }

    [Fact]
    public async Task Commit_ServiceFails_ShouldStayOpenWithError()
    {
        var preview = CreatePreview();
        _excelService.Setup(s => s.CommitImportAsync(preview)).ThrowsAsync(new InvalidOperationException("CSDL bận"));
        var vm = new UtilityImportDialogViewModel(_excelService.Object, preview);
        bool? closed = null;
        vm.CloseAction = r => closed = r;

        await vm.CommitCommand.ExecuteAsync(null);

        closed.Should().BeNull();
        vm.ErrorMessage.Should().Contain("CSDL bận");
        vm.IsBusy.Should().BeFalse();
    }

    [Fact]
    public void Commit_NothingValid_ShouldBeDisabled()
    {
        var preview = new MeterReadingImportPreview
        {
            Month = 11, Year = 2026, FileName = "x.xlsx",
            Rows = { new() { RowNumber = 2, Errors = { "Lỗi" } } }
        };

        var vm = new UtilityImportDialogViewModel(_excelService.Object, preview);

        vm.CommitCommand.CanExecute(null).Should().BeFalse();
        vm.CommitHint.Should().Contain("Không có dòng hợp lệ");
    }
}

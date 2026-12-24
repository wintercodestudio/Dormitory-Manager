using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Dormitory.Core.Entities;
using Dormitory.Core.Enums;
using Dormitory.Desktop.Views;
using FluentAssertions;
using Xunit;

namespace Dormitory.E2ETests.Journeys;

/// <summary>
/// Kiểm thử E2E headless các nút thao tác trên từng dòng của bảng dữ liệu: dựng màn hình có dữ liệu
/// và xác minh mỗi nút gắn đúng lệnh của ViewModel kèm đúng bản ghi của dòng
/// </summary>
public class RowActionButtonsE2ETests : IDisposable
{
    private readonly TestFixture _fixture = new();

    [AvaloniaFact]
    public async Task ViolationList_RowButtons_ShouldBindToViewModelCommands()
    {
        var vm = _fixture.CreateViolationListViewModel();
        await vm.LoadViolationsAsync();

        AssertFirstRowButtons(new ViolationListView { DataContext = vm },
            vm.EditViolationItemCommand, vm.ResolveViolationItemCommand, vm.DeleteViolationItemCommand);
    }

    [AvaloniaFact]
    public async Task EquipmentList_RowButtons_ShouldBindToViewModelCommands()
    {
        var vm = _fixture.CreateEquipmentListViewModel();
        await vm.LoadEquipmentsAsync();

        AssertFirstRowButtons(new EquipmentListView { DataContext = vm },
            vm.EditEquipmentItemCommand, vm.ReportIssueItemCommand, vm.DeleteEquipmentItemCommand);
    }

    [AvaloniaFact]
    public async Task BillList_RowButtons_ShouldBindToViewModelCommands()
    {
        var vm = _fixture.CreateBillListViewModel();
        await vm.LoadBillsAsync();

        AssertFirstRowButtons(new BillListView { DataContext = vm },
            vm.OpenVietQrDialogCommand, vm.ExportBillPdfCommand, vm.SendBillEmailCommand);
    }

    [AvaloniaFact]
    public async Task ReportList_RowButtons_ShouldBindToViewModelCommands()
    {
        _fixture.Context.Set<ReportHistory>().Add(new ReportHistory
        {
            Title = "Báo cáo kiểm thử",
            Format = ReportFormat.Pdf,
            FileName = "bao-cao.pdf"
        });
        await _fixture.Context.SaveChangesAsync();
        var vm = _fixture.CreateReportListViewModel();
        await vm.LoadReportHistoriesAsync();

        AssertFirstRowButtons(new ReportListView { DataContext = vm },
            vm.OpenReportCommand, vm.DownloadReportCommand, vm.DeleteReportCommand);
    }

    private static void AssertFirstRowButtons(UserControl view, params ICommand[] expectedCommands)
    {
        // Cửa sổ đủ rộng để bảng dựng cả cột "Thao tác" ở cuối
        var window = new Window { Width = 2600, Height = 1000, Content = view };
        window.Show();
        try
        {
            var row = view.GetVisualDescendants().OfType<DataGridRow>().First();
            var buttons = row.GetVisualDescendants().OfType<Button>().ToList();

            buttons.Select(b => b.Command).Should().Equal(expectedCommands);
            buttons.Should().OnlyContain(b => b.CommandParameter == row.DataContext && b.IsEffectivelyEnabled);
        }
        finally
        {
            window.Close();
        }
    }

    public void Dispose() => _fixture.Dispose();
}

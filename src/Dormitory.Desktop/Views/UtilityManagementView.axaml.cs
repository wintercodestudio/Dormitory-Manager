using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Dormitory.Application.DTOs;
using Dormitory.Desktop.ViewModels;

namespace Dormitory.Desktop.Views;

/// <summary>
/// Màn hình quản lý chỉ số điện nước theo kỳ: thẻ KPI, bộ lọc, bảng chỉ số (tô đỏ dòng tăng đột biến)
/// </summary>
public partial class UtilityManagementView : UserControl
{
    public UtilityManagementView()
    {
        InitializeComponent();
    }

    private void OnLoadingRow(object? sender, DataGridRowEventArgs e)
    {
        // Dòng được tái sử dụng khi cuộn nên phải đặt lại class mỗi lần nạp
        var isAnomaly = e.Row.DataContext is MeterReadingDto reading
                        && (reading.HasElectricAnomaly || reading.HasWaterAnomaly);
        e.Row.Classes.Set("anomaly", isAnomaly);
    }

    // Nút trong template dòng gọi thẳng ViewModel qua code-behind: binding ép kiểu tới DataContext của view
    // (#Root.((vm:...)DataContext)) không phân giải được kiểu khi dựng template lúc chạy
    private void OnEditRowClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is UtilityManagementViewModel vm && (sender as Control)?.DataContext is MeterReadingDto reading)
        {
            _ = vm.EditReadingItemAsync(reading);
        }
    }

    private void OnDeleteRowClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is UtilityManagementViewModel vm && (sender as Control)?.DataContext is MeterReadingDto reading)
        {
            _ = vm.DeleteReadingItemAsync(reading);
        }
    }

    private void OnDataGridDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is UtilityManagementViewModel vm && vm.SelectedReading != null)
        {
            _ = vm.EditReadingItemAsync(vm.SelectedReading);
        }
    }
}

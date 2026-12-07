using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dormitory.Application.Common;
using Dormitory.Application.DTOs;
using Dormitory.Application.Interfaces;
using Dormitory.Core.Enums;
using Dormitory.Desktop.Services;
using Dormitory.Desktop.Views;

namespace Dormitory.Desktop.ViewModels;

/// <summary>
/// ViewModel màn hình "Điện Nước": xem chỉ số công tơ theo kỳ, ghi tay, nhập/xuất Excel và quản lý biểu giá (Phase 11)
/// </summary>
public partial class UtilityManagementViewModel : ViewModelBase
{
    /// <summary>
    /// Nhãn lựa chọn "tất cả tòa" trong bộ lọc tòa nhà
    /// </summary>
    public const string AllBuildingsOption = "Tất cả tòa";

    private readonly IMeterReadingService _meterReadingService;
    private readonly IUtilityExcelService _excelService;
    private readonly IUtilityTariffService _tariffService;
    private readonly ITariffCalculationService _calculator;
    private readonly IRoomService _roomService;
    private readonly IDialogService _dialogService;
    private readonly IFileService _fileService;

    [ObservableProperty]
    private ObservableCollection<MeterReadingDto> _readings = new();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(EditReadingCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteReadingCommand))]
    private MeterReadingDto? _selectedReading;

    [ObservableProperty]
    private int _selectedMonth;

    [ObservableProperty]
    private int _selectedYear;

    [ObservableProperty]
    private ObservableCollection<string> _buildings = new() { AllBuildingsOption };

    [ObservableProperty]
    private string _selectedBuilding = AllBuildingsOption;

    [ObservableProperty]
    private bool _anomaliesOnly;

    [ObservableProperty]
    private bool _isLoading;

    // ===== Thẻ KPI =====

    [ObservableProperty]
    private int _recordedRooms;

    [ObservableProperty]
    private int _totalRooms;

    [ObservableProperty]
    private decimal _totalElectricUsage;

    [ObservableProperty]
    private decimal _totalWaterUsage;

    [ObservableProperty]
    private int _anomalyCount;

    [ObservableProperty]
    private int _billedCount;

    [ObservableProperty]
    private string _activeElectricTariffName = "Chưa có biểu giá hoạt động";

    [ObservableProperty]
    private string _activeWaterTariffName = "Chưa có biểu giá hoạt động";

    private bool _suppressAutoReload;
    private int _loadVersion;

    public UtilityManagementViewModel(
        IMeterReadingService meterReadingService,
        IUtilityExcelService excelService,
        IUtilityTariffService tariffService,
        ITariffCalculationService calculator,
        IRoomService roomService,
        IDialogService dialogService,
        IFileService fileService)
    {
        _meterReadingService = meterReadingService;
        _excelService = excelService;
        _tariffService = tariffService;
        _calculator = calculator;
        _roomService = roomService;
        _dialogService = dialogService;
        _fileService = fileService;

        // Kỳ mặc định: tháng hiện tại
        var today = DateTime.Today;
        _selectedMonth = today.Month;
        _selectedYear = today.Year;
        Years = Enumerable.Range(today.Year - 3, 5).ToList();
    }

    /// <summary>
    /// Danh sách tháng 1 - 12 cho ComboBox
    /// </summary>
    public IReadOnlyList<int> Months { get; } = Enumerable.Range(1, 12).ToList();

    /// <summary>
    /// Danh sách năm cho ComboBox (3 năm trước → năm sau)
    /// </summary>
    public IReadOnlyList<int> Years { get; }

    /// <summary>
    /// Nhãn kỳ đang xem, ví dụ "Tháng 11/2026"
    /// </summary>
    public string PeriodLabel => $"Tháng {SelectedMonth:00}/{SelectedYear}";

    /// <summary>
    /// Có đang xem kết quả rỗng hay không (để hiện hướng dẫn)
    /// </summary>
    public bool IsEmpty => !IsLoading && Readings.Count == 0;

    private string? BuildingFilter => SelectedBuilding == AllBuildingsOption ? null : SelectedBuilding;

    partial void OnSelectedMonthChanged(int value) => ReloadOnFilterChange();
    partial void OnSelectedYearChanged(int value) => ReloadOnFilterChange();
    partial void OnSelectedBuildingChanged(string value) => ReloadOnFilterChange();
    partial void OnAnomaliesOnlyChanged(bool value) => ReloadOnFilterChange();
    partial void OnIsLoadingChanged(bool value) => OnPropertyChanged(nameof(IsEmpty));

    private void ReloadOnFilterChange()
    {
        OnPropertyChanged(nameof(PeriodLabel));
        if (!_suppressAutoReload)
        {
            _ = LoadReadingsAsync();
        }
    }

    /// <summary>
    /// Nạp danh sách chỉ số của kỳ đang chọn, danh sách tòa, KPI và biểu giá đang hoạt động
    /// </summary>
    [RelayCommand]
    public async Task LoadReadingsAsync()
    {
        // Đổi bộ lọc liên tục có thể chạy nhiều lần nạp song song: chỉ lần nạp mới nhất được ghi kết quả
        var version = ++_loadVersion;
        IsLoading = true;
        try
        {
            var month = SelectedMonth;
            var year = SelectedYear;
            var building = BuildingFilter;
            var anomaliesOnly = AnomaliesOnly;

            var rooms = await _roomService.GetAllRoomsAsync();
            var readings = await _meterReadingService.GetReadingsAsync(month, year, building, anomaliesOnly);

            // KPI tính trên toàn bộ kỳ (theo tòa đang lọc), không phụ thuộc bộ lọc "chỉ dòng bất thường"
            var periodReadings = anomaliesOnly
                ? await _meterReadingService.GetReadingsAsync(month, year, building)
                : readings;

            var electric = await _tariffService.GetActiveTariffAsync(UtilityType.Electricity);
            var water = await _tariffService.GetActiveTariffAsync(UtilityType.Water);

            if (version != _loadVersion)
            {
                return;
            }

            RefreshBuildings(rooms.Select(r => r.Building));
            Readings = new ObservableCollection<MeterReadingDto>(readings);
            TotalRooms = building == null ? rooms.Count : rooms.Count(r => r.Building == building);
            RecordedRooms = periodReadings.Count;
            TotalElectricUsage = periodReadings.Sum(r => r.ElectricUsage);
            TotalWaterUsage = periodReadings.Sum(r => r.WaterUsage);
            AnomalyCount = periodReadings.Count(r => r.HasElectricAnomaly || r.HasWaterAnomaly);
            BilledCount = periodReadings.Count(r => r.IsBilled);
            ActiveElectricTariffName = electric?.Name ?? "Chưa có biểu giá hoạt động";
            ActiveWaterTariffName = water?.Name ?? "Chưa có biểu giá hoạt động";
        }
        catch (Exception ex)
        {
            if (version == _loadVersion)
            {
                await _dialogService.ShowMessageAsync("Lỗi nạp dữ liệu", ex.Message);
            }
        }
        finally
        {
            if (version == _loadVersion)
            {
                IsLoading = false;
            }

            OnPropertyChanged(nameof(IsEmpty));
        }
    }

    private void RefreshBuildings(IEnumerable<string> buildings)
    {
        var names = buildings
            .Where(b => !string.IsNullOrWhiteSpace(b))
            .Distinct()
            .OrderBy(b => b, StringComparer.CurrentCulture)
            .ToList();

        if (Buildings.Skip(1).SequenceEqual(names))
        {
            return;
        }

        _suppressAutoReload = true;
        try
        {
            var current = SelectedBuilding;
            Buildings = new ObservableCollection<string>(new[] { AllBuildingsOption }.Concat(names));
            SelectedBuilding = Buildings.Contains(current) ? current : AllBuildingsOption;
        }
        finally
        {
            _suppressAutoReload = false;
        }
    }

    /// <summary>
    /// Xuất tệp Excel mẫu ghi chỉ số của kỳ đang chọn (điền sẵn chỉ số cũ)
    /// </summary>
    [RelayCommand]
    public async Task ExportTemplateAsync()
    {
        IsLoading = true;
        try
        {
            var bytes = await _excelService.ExportMeterReadingTemplateAsync(SelectedMonth, SelectedYear, BuildingFilter);
            var fileName = Path.GetFileNameWithoutExtension(
                UtilityConstants.GetMeterReadingTemplateFileName(SelectedMonth, SelectedYear));
            await _fileService.SaveFileAsync(fileName, "xlsx", "Tệp Excel", bytes);
        }
        catch (Exception ex)
        {
            await _dialogService.ShowMessageAsync("Lỗi", $"Không xuất được tệp mẫu: {ex.Message}");
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>
    /// Chọn tệp Excel, xem trước kết quả kiểm tra rồi mở hộp thoại xác nhận lưu
    /// </summary>
    [RelayCommand]
    public async Task ImportExcelAsync()
    {
        var file = await _fileService.OpenFileWithNameAsync(
            $"Chọn tệp chỉ số điện nước {PeriodLabel.ToLowerInvariant()}", "Tệp Excel", new[] { "xlsx" });
        if (file == null)
        {
            return;
        }

        MeterReadingImportPreview preview;
        IsLoading = true;
        try
        {
            using var stream = new MemoryStream(file.Content);
            preview = await _excelService.PreviewImportAsync(stream, file.FileName, SelectedMonth, SelectedYear);
        }
        catch (Exception ex)
        {
            await _dialogService.ShowMessageAsync("Lỗi", $"Không đọc được tệp: {ex.Message}");
            return;
        }
        finally
        {
            IsLoading = false;
        }

        if (preview.FileErrors.Count > 0)
        {
            await _dialogService.ShowMessageAsync("Tệp không hợp lệ", string.Join(Environment.NewLine, preview.FileErrors));
            return;
        }

        if (preview.Rows.Count == 0)
        {
            await _dialogService.ShowMessageAsync("Tệp trống", "Tệp không có dòng dữ liệu chỉ số nào.");
            return;
        }

        var dialogVm = new UtilityImportDialogViewModel(_excelService, preview);
        var saved = await _dialogService.ShowDialogAsync<bool>(new UtilityImportDialogWindow(dialogVm));
        if (saved && dialogVm.Result != null)
        {
            await _dialogService.ShowMessageAsync("Đã lưu chỉ số", dialogVm.ResultSummary);
            await LoadReadingsAsync();
        }
    }

    /// <summary>
    /// Mở hộp thoại ghi chỉ số tay cho một phòng
    /// </summary>
    [RelayCommand]
    public async Task AddReadingAsync()
    {
        var dialogVm = new MeterReadingDialogViewModel(_meterReadingService, _roomService, SelectedMonth, SelectedYear);
        await dialogVm.InitializeAsync(Readings.Select(r => r.RoomId).ToHashSet());
        await ShowReadingDialogAsync(dialogVm);
    }

    /// <summary>
    /// Mở hộp thoại sửa chỉ số của dòng đang chọn (hoặc dòng được bấm trên lưới)
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanModifySelected))]
    public Task EditReadingAsync() => EditReadingItemAsync(SelectedReading);

    /// <summary>
    /// Sửa chỉ số của một dòng cụ thể
    /// </summary>
    [RelayCommand]
    public async Task EditReadingItemAsync(MeterReadingDto? reading)
    {
        if (reading == null) return;

        if (reading.IsBilled)
        {
            await _dialogService.ShowMessageAsync("Không thể sửa",
                $"Phòng {reading.RoomNumber} đã được lập hóa đơn {reading.BillCode} cho kỳ này nên không sửa được chỉ số.");
            return;
        }

        var dialogVm = new MeterReadingDialogViewModel(_meterReadingService, _roomService, SelectedMonth, SelectedYear, reading);
        await dialogVm.InitializeAsync(Readings.Select(r => r.RoomId).ToHashSet());
        await ShowReadingDialogAsync(dialogVm);
    }

    private async Task ShowReadingDialogAsync(MeterReadingDialogViewModel dialogVm)
    {
        var saved = await _dialogService.ShowDialogAsync<bool>(new MeterReadingDialogWindow(dialogVm));
        if (saved)
        {
            await LoadReadingsAsync();
        }
    }

    /// <summary>
    /// Xóa bản ghi chỉ số của dòng đang chọn
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanModifySelected))]
    public Task DeleteReadingAsync() => DeleteReadingItemAsync(SelectedReading);

    /// <summary>
    /// Xóa bản ghi chỉ số của một dòng cụ thể (có xác nhận)
    /// </summary>
    [RelayCommand]
    public async Task DeleteReadingItemAsync(MeterReadingDto? reading)
    {
        if (reading == null) return;

        if (reading.IsBilled)
        {
            await _dialogService.ShowMessageAsync("Không thể xóa",
                $"Phòng {reading.RoomNumber} đã được lập hóa đơn {reading.BillCode} cho kỳ này nên không xóa được chỉ số.");
            return;
        }

        var confirmed = await _dialogService.ShowConfirmAsync("Xóa chỉ số",
            $"Xóa chỉ số {PeriodLabel.ToLowerInvariant()} của phòng {reading.RoomNumber} ({reading.Building})?");
        if (!confirmed) return;

        try
        {
            await _meterReadingService.DeleteReadingAsync(reading.Id);
            await LoadReadingsAsync();
        }
        catch (Exception ex)
        {
            await _dialogService.ShowMessageAsync("Lỗi", ex.Message);
        }
    }

    // Chỉ số đã lập hóa đơn không sửa / xóa được: tắt luôn nút trên thanh công cụ
    private bool CanModifySelected() => SelectedReading is { IsBilled: false };

    /// <summary>
    /// Mở hộp thoại quản lý biểu giá điện nước
    /// </summary>
    [RelayCommand]
    public async Task ManageTariffsAsync()
    {
        var dialogVm = new UtilityTariffDialogViewModel(_tariffService, _calculator, _dialogService);
        await dialogVm.LoadTariffsAsync();
        await _dialogService.ShowDialogAsync<bool>(new UtilityTariffDialogWindow(dialogVm));
        await LoadReadingsAsync();
    }
}

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dormitory.Application.DTOs;
using Dormitory.Application.Interfaces;

namespace Dormitory.Desktop.ViewModels;

/// <summary>
/// ViewModel hộp thoại ghi / sửa chỉ số công tơ điện nước của một phòng trong một kỳ.
/// Chỉ số cũ được điền sẵn từ hệ thống (bản ghi kỳ trước hoặc hóa đơn gần nhất); người dùng vẫn sửa được
/// nhưng sẽ thấy cảnh báo khi khác hệ thống
/// </summary>
public partial class MeterReadingDialogViewModel : ViewModelBase
{
    private static readonly CultureInfo VietnameseCulture = CultureInfo.GetCultureInfo("vi-VN");

    private readonly IMeterReadingService _meterReadingService;
    private readonly IRoomService _roomService;
    private readonly MeterReadingDto? _existing;
    private Dictionary<int, PreviousMeterIndex> _previousIndices = new();
    private HashSet<int> _roomsWithReading = new();

    [ObservableProperty]
    private ObservableCollection<RoomDto> _rooms = new();

    [ObservableProperty]
    private RoomDto? _selectedRoom;

    [ObservableProperty]
    private decimal? _oldElectricIndex;

    [ObservableProperty]
    private decimal? _newElectricIndex;

    [ObservableProperty]
    private decimal? _oldWaterIndex;

    [ObservableProperty]
    private decimal? _newWaterIndex;

    [ObservableProperty]
    private string? _note;

    [ObservableProperty]
    private string? _errorMessage;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private bool _isBusy;

    public MeterReadingDialogViewModel(
        IMeterReadingService meterReadingService,
        IRoomService roomService,
        int month,
        int year,
        MeterReadingDto? existing = null)
    {
        _meterReadingService = meterReadingService;
        _roomService = roomService;
        _existing = existing;
        Month = month;
        Year = year;
    }

    /// <summary>
    /// Hành động đóng hộp thoại (true = đã lưu)
    /// </summary>
    public Action<bool>? CloseAction { get; set; }

    public int Month { get; }

    public int Year { get; }

    public bool IsEditMode => _existing != null;

    public bool CanChooseRoom => !IsEditMode;

    public string DialogTitle => IsEditMode
        ? $"Sửa chỉ số phòng {_existing!.RoomNumber} - tháng {Month:00}/{Year}"
        : $"Ghi chỉ số điện nước - tháng {Month:00}/{Year}";

    /// <summary>
    /// Số kWh tiêu thụ theo dữ liệu đang nhập (null nếu chưa đủ dữ liệu)
    /// </summary>
    public decimal? ElectricUsage => OldElectricIndex.HasValue && NewElectricIndex.HasValue
        ? NewElectricIndex - OldElectricIndex
        : null;

    /// <summary>
    /// Số m³ nước tiêu thụ theo dữ liệu đang nhập (null nếu chưa đủ dữ liệu)
    /// </summary>
    public decimal? WaterUsage => OldWaterIndex.HasValue && NewWaterIndex.HasValue
        ? NewWaterIndex - OldWaterIndex
        : null;

    public string ElectricUsageText => FormatUsage(ElectricUsage, "kWh");

    public string WaterUsageText => FormatUsage(WaterUsage, "m³");

    /// <summary>
    /// Mô tả nguồn của chỉ số cũ đề xuất
    /// </summary>
    public string OldIndexSourceText
    {
        get
        {
            var electric = CurrentPreviousIndex?.ElectricSource ?? MeterIndexSource.None;
            var water = CurrentPreviousIndex?.WaterSource ?? MeterIndexSource.None;
            if (electric != water)
            {
                return $"Điện: {DescribeSource(electric)}. Nước: {DescribeSource(water)}.";
            }

            return electric == MeterIndexSource.None
                ? "Phòng chưa có dữ liệu kỳ trước: nhập chỉ số đầu kỳ đang hiển thị trên công tơ."
                : $"Chỉ số cũ {DescribeSource(electric)}.";
        }
    }

    /// <summary>
    /// Cảnh báo (không chặn lưu): chỉ số cũ khác hệ thống, phòng đã có chỉ số kỳ này, tiêu thụ âm
    /// </summary>
    public string? WarningMessage
    {
        get
        {
            var warnings = new List<string>();
            var index = CurrentPreviousIndex;
            if (index != null)
            {
                if (OldElectricIndex.HasValue && index.ElectricIndex.HasValue && OldElectricIndex != index.ElectricIndex)
                {
                    warnings.Add($"Điện cũ ({Format(OldElectricIndex.Value)}) khác chỉ số cuối kỳ trước ({Format(index.ElectricIndex.Value)}).");
                }

                if (OldWaterIndex.HasValue && index.WaterIndex.HasValue && OldWaterIndex != index.WaterIndex)
                {
                    warnings.Add($"Nước cũ ({Format(OldWaterIndex.Value)}) khác chỉ số cuối kỳ trước ({Format(index.WaterIndex.Value)}).");
                }
            }

            if (index?.ElectricIndex == null && OldElectricIndex == 0 && NewElectricIndex > 0)
            {
                warnings.Add("Điện đang tính từ chỉ số 0 vì chưa có dữ liệu kỳ trước.");
            }

            if (index?.WaterIndex == null && OldWaterIndex == 0 && NewWaterIndex > 0)
            {
                warnings.Add("Nước đang tính từ chỉ số 0 vì chưa có dữ liệu kỳ trước.");
            }

            if (!IsEditMode && SelectedRoom != null && _roomsWithReading.Contains(SelectedRoom.Id))
            {
                warnings.Add("Phòng đã có chỉ số kỳ này: lưu sẽ ghi đè.");
            }

            return warnings.Count == 0 ? null : string.Join(Environment.NewLine, warnings);
        }
    }

    private PreviousMeterIndex? CurrentPreviousIndex
    {
        get
        {
            var roomId = _existing?.RoomId ?? SelectedRoom?.Id;
            return roomId.HasValue ? _previousIndices.GetValueOrDefault(roomId.Value) : null;
        }
    }

    /// <summary>
    /// Nạp danh sách phòng và chỉ số cũ đề xuất
    /// </summary>
    /// <param name="roomsWithReading">Các phòng đã có bản ghi chỉ số trong kỳ (để cảnh báo ghi đè)</param>
    public async Task InitializeAsync(IEnumerable<int>? roomsWithReading = null)
    {
        _roomsWithReading = roomsWithReading?.ToHashSet() ?? new HashSet<int>();
        try
        {
            _previousIndices = await _meterReadingService.GetPreviousIndicesAsync(Month, Year);

            if (_existing != null)
            {
                OldElectricIndex = _existing.OldElectricIndex;
                NewElectricIndex = _existing.NewElectricIndex;
                OldWaterIndex = _existing.OldWaterIndex;
                NewWaterIndex = _existing.NewWaterIndex;
                Note = _existing.Note;
                RefreshDerived();
                return;
            }

            var rooms = await _roomService.GetAllRoomsAsync();
            Rooms = new ObservableCollection<RoomDto>(rooms
                .OrderBy(r => r.Building, StringComparer.CurrentCulture)
                .ThenBy(r => r.RoomNumber, StringComparer.CurrentCulture));
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Không nạp được dữ liệu: {ex.Message}";
        }
    }

    partial void OnSelectedRoomChanged(RoomDto? value)
    {
        if (value != null && !IsEditMode)
        {
            var index = _previousIndices.GetValueOrDefault(value.Id);
            OldElectricIndex = index?.ElectricIndex ?? 0;
            OldWaterIndex = index?.WaterIndex ?? 0;
        }

        RefreshDerived();
    }

    partial void OnOldElectricIndexChanged(decimal? value) => RefreshDerived();
    partial void OnNewElectricIndexChanged(decimal? value) => RefreshDerived();
    partial void OnOldWaterIndexChanged(decimal? value) => RefreshDerived();
    partial void OnNewWaterIndexChanged(decimal? value) => RefreshDerived();

    private void RefreshDerived()
    {
        OnPropertyChanged(nameof(ElectricUsage));
        OnPropertyChanged(nameof(WaterUsage));
        OnPropertyChanged(nameof(ElectricUsageText));
        OnPropertyChanged(nameof(WaterUsageText));
        OnPropertyChanged(nameof(OldIndexSourceText));
        OnPropertyChanged(nameof(WarningMessage));
    }

    /// <summary>
    /// Kiểm tra dữ liệu và lưu chỉ số
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanSave))]
    public async Task SaveAsync()
    {
        ErrorMessage = null;
        var roomId = _existing?.RoomId ?? SelectedRoom?.Id;
        if (roomId == null)
        {
            ErrorMessage = "Vui lòng chọn phòng.";
            return;
        }

        if (OldElectricIndex == null || NewElectricIndex == null || OldWaterIndex == null || NewWaterIndex == null)
        {
            ErrorMessage = "Vui lòng nhập đủ chỉ số điện và nước (cũ và mới).";
            return;
        }

        IsBusy = true;
        try
        {
            await _meterReadingService.UpsertReadingAsync(new UpsertMeterReadingRequest
            {
                RoomId = roomId.Value,
                Month = Month,
                Year = Year,
                OldElectricIndex = OldElectricIndex.Value,
                NewElectricIndex = NewElectricIndex.Value,
                OldWaterIndex = OldWaterIndex.Value,
                NewWaterIndex = NewWaterIndex.Value,
                Note = Note
            });
            CloseAction?.Invoke(true);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or KeyNotFoundException)
        {
            // ArgumentException kèm tên tham số ở cuối thông báo: chỉ hiển thị phần nội dung
            ErrorMessage = ex is ArgumentException arg && arg.ParamName != null
                ? arg.Message.Replace($" (Parameter '{arg.ParamName}')", string.Empty)
                : ex.Message;
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Lỗi khi lưu: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool CanSave() => !IsBusy;

    /// <summary>
    /// Đóng hộp thoại không lưu
    /// </summary>
    [RelayCommand]
    public void Cancel() => CloseAction?.Invoke(false);

    private static string DescribeSource(MeterIndexSource source) => source switch
    {
        MeterIndexSource.PreviousReading => "lấy từ bản ghi kỳ trước",
        MeterIndexSource.LastBill => "lấy từ hóa đơn gần nhất",
        _ => "chưa có dữ liệu kỳ trước, nhập chỉ số đang hiển thị trên công tơ"
    };

    private static string FormatUsage(decimal? usage, string unit) => usage switch
    {
        null => "—",
        < 0 => "Chỉ số mới nhỏ hơn chỉ số cũ",
        _ => $"{Format(usage.Value)} {unit}"
    };

    private static string Format(decimal value) => value.ToString("#,##0.##", VietnameseCulture);
}

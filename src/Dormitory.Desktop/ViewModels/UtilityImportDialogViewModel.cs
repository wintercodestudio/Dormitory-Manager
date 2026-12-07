using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dormitory.Application.DTOs;
using Dormitory.Application.Interfaces;

namespace Dormitory.Desktop.ViewModels;

/// <summary>
/// Trạng thái hiển thị của một dòng xem trước
/// </summary>
public enum ImportRowState
{
    Valid,
    Warning,
    Anomaly,
    Skipped,
    Error
}

/// <summary>
/// Dòng hiển thị trong bảng xem trước nhập Excel
/// </summary>
public class MeterReadingImportRowItem
{
    public MeterReadingImportRowItem(MeterReadingImportRow row)
    {
        Row = row;
        State = !row.IsValid ? ImportRowState.Error
            : row.IsSkipped ? ImportRowState.Skipped
            : row.HasElectricAnomaly || row.HasWaterAnomaly ? ImportRowState.Anomaly
            : row.Warnings.Count > 0 ? ImportRowState.Warning
            : ImportRowState.Valid;
    }

    public MeterReadingImportRow Row { get; }

    public ImportRowState State { get; }

    public int RowNumber => Row.RowNumber;

    public string RoomText => string.IsNullOrEmpty(Row.Building) && string.IsNullOrEmpty(Row.RoomNumber)
        ? "—"
        : $"{Row.RoomNumber} ({Row.Building})";

    public string ElectricText => FormatPair(Row.OldElectricIndex, Row.NewElectricIndex);

    public string WaterText => FormatPair(Row.OldWaterIndex, Row.NewWaterIndex);

    public string StateText => State switch
    {
        ImportRowState.Error => "Lỗi",
        ImportRowState.Skipped => "Bỏ qua",
        ImportRowState.Anomaly => "Đột biến",
        ImportRowState.Warning => "Cảnh báo",
        _ => "Hợp lệ"
    };

    public string StateForeground => State switch
    {
        ImportRowState.Error => "#A80000",
        ImportRowState.Skipped => "#605E5C",
        ImportRowState.Anomaly => "#C50F1F",
        ImportRowState.Warning => "#8A5300",
        _ => "#107C41"
    };

    public string StateBackground => State switch
    {
        ImportRowState.Error => "#FDE7E9",
        ImportRowState.Skipped => "#F3F2F1",
        ImportRowState.Anomaly => "#FDE7E9",
        ImportRowState.Warning => "#FFF4CE",
        _ => "#DFF6DD"
    };

    /// <summary>
    /// Toàn bộ lỗi, cảnh báo và ghi chú đột biến của dòng
    /// </summary>
    public string MessageText
    {
        get
        {
            var parts = new List<string>();
            parts.AddRange(Row.Errors);
            parts.AddRange(Row.Warnings);
            if (!string.IsNullOrEmpty(Row.AnomalyNotes)) parts.Add(Row.AnomalyNotes!);
            if (Row.IsSkipped) parts.Add("Chưa nhập chỉ số mới, phòng sẽ không được ghi kỳ này.");
            return string.Join(" · ", parts);
        }
    }

    private static string FormatPair(decimal? oldValue, decimal? newValue)
    {
        static string F(decimal? v) => v?.ToString("#,##0.##", System.Globalization.CultureInfo.GetCultureInfo("vi-VN")) ?? "—";
        return $"{F(oldValue)} → {F(newValue)}";
    }
}

/// <summary>
/// ViewModel hộp thoại xem trước kết quả kiểm tra tệp Excel chỉ số và xác nhận lưu
/// </summary>
public partial class UtilityImportDialogViewModel : ViewModelBase
{
    private readonly IUtilityExcelService _excelService;
    private readonly List<MeterReadingImportRowItem> _allRows;

    [ObservableProperty]
    private ObservableCollection<MeterReadingImportRowItem> _rows = new();

    [ObservableProperty]
    private bool _showProblemsOnly;

    [ObservableProperty]
    private string? _errorMessage;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CommitCommand))]
    private bool _isBusy;

    public UtilityImportDialogViewModel(IUtilityExcelService excelService, MeterReadingImportPreview preview)
    {
        _excelService = excelService;
        Preview = preview;
        _allRows = preview.Rows.Select(r => new MeterReadingImportRowItem(r)).ToList();

        ValidCount = _allRows.Count(r => r.State is ImportRowState.Valid or ImportRowState.Warning or ImportRowState.Anomaly);
        ErrorCount = _allRows.Count(r => r.State == ImportRowState.Error);
        SkippedCount = _allRows.Count(r => r.State == ImportRowState.Skipped);
        AnomalyCount = _allRows.Count(r => r.State == ImportRowState.Anomaly);
        WarningCount = _allRows.Count(r => r.Row.Warnings.Count > 0 && r.State != ImportRowState.Error);

        // Có lỗi thì mặc định chỉ hiện các dòng cần chú ý
        _showProblemsOnly = ErrorCount > 0;
        ApplyFilter();
    }

    public MeterReadingImportPreview Preview { get; }

    /// <summary>
    /// Kết quả lưu (null khi chưa lưu)
    /// </summary>
    public MeterReadingImportResult? Result { get; private set; }

    public Action<bool>? CloseAction { get; set; }

    public int ValidCount { get; }

    public int ErrorCount { get; }

    public int SkippedCount { get; }

    public int AnomalyCount { get; }

    public int WarningCount { get; }

    public string DialogTitle => $"Nhập chỉ số tháng {Preview.Month:00}/{Preview.Year} - {Preview.FileName}";

    /// <summary>
    /// Mô tả ngắn hành động khi bấm lưu
    /// </summary>
    public string CommitHint => ValidCount == 0
        ? "Không có dòng hợp lệ nào để lưu. Sửa tệp rồi nhập lại."
        : ErrorCount > 0
            ? $"Sẽ lưu {ValidCount} phòng hợp lệ; {ErrorCount} dòng lỗi sẽ bị bỏ qua (sửa trong tệp rồi nhập lại)."
            : $"Sẽ lưu {ValidCount} phòng.";

    /// <summary>
    /// Tóm tắt kết quả sau khi lưu để hiển thị cho người dùng
    /// </summary>
    public string ResultSummary => Result == null
        ? string.Empty
        : $"Thêm mới {Result.Inserted}, ghi đè {Result.Updated}, bỏ qua {Result.Skipped}, lỗi {Result.Failed}."
          + (Result.Errors.Count > 0 ? Environment.NewLine + string.Join(Environment.NewLine, Result.Errors) : string.Empty);

    partial void OnShowProblemsOnlyChanged(bool value) => ApplyFilter();

    private void ApplyFilter()
    {
        var rows = ShowProblemsOnly
            ? _allRows.Where(r => r.State is ImportRowState.Error or ImportRowState.Warning or ImportRowState.Anomaly)
            : _allRows;
        Rows = new ObservableCollection<MeterReadingImportRowItem>(rows);
    }

    /// <summary>
    /// Lưu các dòng hợp lệ (dịch vụ kiểm tra lại trong một transaction)
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanCommit))]
    public async Task CommitAsync()
    {
        ErrorMessage = null;
        IsBusy = true;
        try
        {
            Result = await _excelService.CommitImportAsync(Preview);
            OnPropertyChanged(nameof(ResultSummary));
            CloseAction?.Invoke(true);
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Không lưu được: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool CanCommit() => !IsBusy && Preview.CanCommit;

    [RelayCommand]
    public void Cancel() => CloseAction?.Invoke(false);
}

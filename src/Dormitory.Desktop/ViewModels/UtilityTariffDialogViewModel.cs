using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dormitory.Application.DTOs;
using Dormitory.Application.Interfaces;
using Dormitory.Core.Entities;
using Dormitory.Core.Enums;
using Dormitory.Desktop.Services;

namespace Dormitory.Desktop.ViewModels;

/// <summary>
/// Lựa chọn loại tiện ích trong ComboBox
/// </summary>
public record UtilityTypeOption(UtilityType Value, string DisplayName, string Unit)
{
    public override string ToString() => DisplayName;
}

/// <summary>
/// Một bậc giá đang được chỉnh sửa. "Từ" của bậc sau tự lấy theo "Đến" của bậc trước
/// </summary>
public partial class TariffTierItem : ObservableObject
{
    [ObservableProperty]
    private int _tierNumber;

    [ObservableProperty]
    private decimal _fromUnit;

    [ObservableProperty]
    private decimal? _toUnit;

    [ObservableProperty]
    private decimal? _unitPrice;

    [ObservableProperty]
    private bool _isLast;

    /// <summary>
    /// Hành động xóa bậc do hộp thoại cha gán (nút xóa nằm trong template của từng bậc)
    /// </summary>
    public Action<TariffTierItem>? RemoveAction { get; set; }

    [RelayCommand]
    private void Remove() => RemoveAction?.Invoke(this);

    /// <summary>
    /// Mô tả khoảng của bậc, ví dụ "(100 – 200]" hoặc "Trên 700"
    /// </summary>
    public string RangeText => IsLast || ToUnit == null
        ? $"Trên {Format(FromUnit)}"
        : $"Từ trên {Format(FromUnit)} đến {Format(ToUnit.Value)}";

    partial void OnFromUnitChanged(decimal value) => OnPropertyChanged(nameof(RangeText));
    partial void OnToUnitChanged(decimal? value) => OnPropertyChanged(nameof(RangeText));
    partial void OnIsLastChanged(bool value) => OnPropertyChanged(nameof(RangeText));

    private static string Format(decimal value) => value.ToString("#,##0.##", CultureInfo.GetCultureInfo("vi-VN"));
}

/// <summary>
/// ViewModel hộp thoại quản lý biểu giá điện nước: danh sách, tạo / sửa (đồng giá hoặc bậc thang),
/// kích hoạt, xóa và thử tính tiền
/// </summary>
public partial class UtilityTariffDialogViewModel : ViewModelBase
{
    private static readonly CultureInfo VietnameseCulture = CultureInfo.GetCultureInfo("vi-VN");

    private readonly IUtilityTariffService _tariffService;
    private readonly ITariffCalculationService _calculator;
    private readonly IDialogService _dialogService;

    [ObservableProperty]
    private ObservableCollection<UtilityTariffDto> _tariffs = new();

    [ObservableProperty]
    private UtilityTariffDto? _selectedTariff;

    // ===== Trình soạn thảo =====

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNew))]
    [NotifyPropertyChangedFor(nameof(EditorTitle))]
    [NotifyCanExecuteChangedFor(nameof(ActivateCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteCommand))]
    private int? _editId;

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private UtilityTypeOption _selectedType;

    [ObservableProperty]
    private bool _isTiered;

    [ObservableProperty]
    private decimal? _flatRate;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ActivateCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteCommand))]
    private bool _editingIsActive;

    [ObservableProperty]
    private ObservableCollection<TariffTierItem> _tiers = new();

    [ObservableProperty]
    private decimal? _testUsage = 100;

    [ObservableProperty]
    private string? _testResult;

    [ObservableProperty]
    private string? _errorMessage;

    [ObservableProperty]
    private string? _statusMessage;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private bool _isBusy;

    public UtilityTariffDialogViewModel(
        IUtilityTariffService tariffService,
        ITariffCalculationService calculator,
        IDialogService dialogService)
    {
        _tariffService = tariffService;
        _calculator = calculator;
        _dialogService = dialogService;
        _selectedType = TypeOptions[0];
        Tiers.CollectionChanged += (_, _) => RechainTiers();
    }

    public static IReadOnlyList<UtilityTypeOption> TypeOptions { get; } = new[]
    {
        new UtilityTypeOption(UtilityType.Electricity, "Điện", "kWh"),
        new UtilityTypeOption(UtilityType.Water, "Nước", "m³")
    };

    /// <summary>
    /// Giá trị loại tiện ích dùng trong XAML (so sánh hiển thị nhãn Điện / Nước)
    /// </summary>
    public static UtilityType ElectricityType => UtilityType.Electricity;

    public static UtilityType WaterType => UtilityType.Water;

    public Action<bool>? CloseAction { get; set; }

    /// <summary>
    /// Đồng giá (nghịch đảo của <see cref="IsTiered"/>), để gắn hai chiều với nút chọn
    /// </summary>
    public bool IsFlat
    {
        get => !IsTiered;
        set => IsTiered = !value;
    }

    public bool IsNew => EditId == null;

    public string EditorTitle => IsNew ? "Biểu giá mới" : $"Sửa biểu giá #{EditId}";

    public string UnitLabel => SelectedType.Unit;

    partial void OnSelectedTypeChanged(UtilityTypeOption value)
    {
        OnPropertyChanged(nameof(UnitLabel));
        RecalculateTest();
    }

    partial void OnIsTieredChanged(bool value)
    {
        OnPropertyChanged(nameof(IsFlat));
        if (value && Tiers.Count == 0)
        {
            AddTier();
        }

        RecalculateTest();
    }

    partial void OnFlatRateChanged(decimal? value) => RecalculateTest();
    partial void OnTestUsageChanged(decimal? value) => RecalculateTest();

    partial void OnSelectedTariffChanged(UtilityTariffDto? value)
    {
        if (value != null)
        {
            LoadIntoEditor(value);
        }
    }

    /// <summary>
    /// Nạp danh sách biểu giá và chọn lại biểu giá đang sửa (nếu có)
    /// </summary>
    public async Task LoadTariffsAsync(int? selectId = null)
    {
        try
        {
            var tariffs = await _tariffService.GetTariffsAsync();
            Tariffs = new ObservableCollection<UtilityTariffDto>(tariffs);
            var target = Tariffs.FirstOrDefault(t => t.Id == selectId) ?? Tariffs.FirstOrDefault();
            SelectedTariff = target;
            if (target == null)
            {
                NewTariff();
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Không nạp được danh sách biểu giá: {ex.Message}";
        }
    }

    private void LoadIntoEditor(UtilityTariffDto tariff)
    {
        ErrorMessage = null;
        StatusMessage = null;
        EditId = tariff.Id;
        Name = tariff.Name;
        SelectedType = TypeOptions.First(o => o.Value == tariff.Type);
        EditingIsActive = tariff.IsActive;
        FlatRate = tariff.FlatRate;

        ReplaceTiers(tariff.Tiers.OrderBy(t => t.TierNumber).Select(t => new TariffTierItem
        {
            TierNumber = t.TierNumber,
            FromUnit = t.FromUnit,
            ToUnit = t.ToUnit,
            UnitPrice = t.UnitPrice
        }));
        IsTiered = tariff.IsTiered;
        RecalculateTest();
    }

    /// <summary>
    /// Bắt đầu soạn biểu giá mới (chưa kích hoạt)
    /// </summary>
    [RelayCommand]
    public void NewTariff()
    {
        SelectedTariff = null;
        ErrorMessage = null;
        StatusMessage = null;
        EditId = null;
        Name = string.Empty;
        EditingIsActive = false;
        FlatRate = 0;
        ReplaceTiers(Array.Empty<TariffTierItem>());
        IsTiered = false;
        RecalculateTest();
    }

    /// <summary>
    /// Thêm một bậc mới sau bậc cuối
    /// </summary>
    [RelayCommand]
    public void AddTier()
    {
        var last = Tiers.LastOrDefault();
        Tiers.Add(new TariffTierItem { UnitPrice = last?.UnitPrice });

        // Bậc cuối cũ hết là bậc cuối: đặt cận trên mặc định để bậc mới nối tiếp
        // (phải làm sau khi thêm, nếu không bước nối bậc sẽ xóa cận trên của bậc cuối)
        if (last != null && last.ToUnit == null)
        {
            last.ToUnit = last.FromUnit + 100;
        }
    }

    /// <summary>
    /// Xóa một bậc
    /// </summary>
    [RelayCommand]
    public void RemoveTier(TariffTierItem? tier)
    {
        if (tier != null && Tiers.Count > 1 && Tiers.Remove(tier))
        {
            tier.PropertyChanged -= OnTierPropertyChanged;
            tier.RemoveAction = null;
        }
    }

    private void ReplaceTiers(IEnumerable<TariffTierItem> items)
    {
        foreach (var tier in Tiers)
        {
            tier.PropertyChanged -= OnTierPropertyChanged;
            tier.RemoveAction = null;
        }

        // Thêm cả loạt rồi mới nối bậc một lần: nối giữa chừng sẽ coi từng bậc là bậc cuối và xóa cận trên
        _rechaining = true;
        try
        {
            Tiers.Clear();
            foreach (var item in items)
            {
                Tiers.Add(item);
            }
        }
        finally
        {
            _rechaining = false;
        }

        RechainTiers();
    }

    private bool _rechaining;

    /// <summary>
    /// Đánh số lại bậc, nối "Từ" của bậc sau với "Đến" của bậc trước; bậc cuối luôn không giới hạn
    /// </summary>
    private void RechainTiers()
    {
        if (_rechaining) return;
        _rechaining = true;
        try
        {
            decimal from = 0;
            for (var i = 0; i < Tiers.Count; i++)
            {
                var tier = Tiers[i];
                tier.PropertyChanged -= OnTierPropertyChanged;
                tier.PropertyChanged += OnTierPropertyChanged;
                tier.RemoveAction = RemoveTier;
                tier.TierNumber = i + 1;
                tier.FromUnit = from;
                tier.IsLast = i == Tiers.Count - 1;
                if (tier.IsLast)
                {
                    tier.ToUnit = null;
                }

                from = tier.ToUnit ?? from;
            }
        }
        finally
        {
            _rechaining = false;
        }

        RecalculateTest();
    }

    private void OnTierPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(TariffTierItem.ToUnit))
        {
            RechainTiers();
        }
        else if (e.PropertyName is nameof(TariffTierItem.UnitPrice))
        {
            RecalculateTest();
        }
    }

    /// <summary>
    /// Dựng thực thể biểu giá từ dữ liệu đang soạn (để kiểm tra / thử tính)
    /// </summary>
    private UtilityTariff BuildDraft() => new()
    {
        Id = EditId ?? 0,
        Name = Name,
        Type = SelectedType.Value,
        IsTiered = IsTiered,
        FlatRate = FlatRate ?? 0,
        Tiers = IsTiered
            ? Tiers.Select(t => new TariffTier
            {
                TierNumber = t.TierNumber,
                FromUnit = t.FromUnit,
                ToUnit = t.ToUnit,
                UnitPrice = t.UnitPrice ?? 0
            }).ToList()
            : new List<TariffTier>()
    };

    private void RecalculateTest()
    {
        if (TestUsage is not { } usage || usage < 0)
        {
            TestResult = null;
            return;
        }

        if (IsTiered && Tiers.Any(t => t.UnitPrice == null))
        {
            TestResult = "Nhập đơn giá cho mọi bậc để thử tính.";
            return;
        }

        var draft = BuildDraft();
        var problems = _calculator.ValidateTariff(draft);
        if (problems.Count > 0)
        {
            TestResult = "Biểu giá chưa hợp lệ: " + problems[0];
            return;
        }

        var result = _calculator.Calculate(usage, draft);
        var lines = result.Lines.Select(l =>
            $"Bậc {l.TierNumber}: {Format(l.Units)} × {Format(l.UnitPrice)} = {Format(l.Amount)} đ");
        TestResult = $"{Format(usage)} {UnitLabel} = {Format(result.TotalAmount)} đ"
                     + (IsTiered ? Environment.NewLine + string.Join(Environment.NewLine, lines) : string.Empty);
    }

    /// <summary>
    /// Lưu biểu giá (tạo mới chưa kích hoạt, hoặc cập nhật)
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanSave))]
    public async Task SaveAsync()
    {
        ErrorMessage = null;
        StatusMessage = null;

        if (IsTiered && Tiers.Any(t => t.UnitPrice == null))
        {
            ErrorMessage = "Vui lòng nhập đơn giá cho mọi bậc.";
            return;
        }

        IsBusy = true;
        try
        {
            var saved = await _tariffService.SaveTariffAsync(new SaveUtilityTariffRequest
            {
                Id = EditId,
                Name = Name,
                Type = SelectedType.Value,
                IsTiered = IsTiered,
                FlatRate = FlatRate ?? 0,
                Tiers = IsTiered
                    ? Tiers.Select(t => new TariffTierDto
                    {
                        TierNumber = t.TierNumber,
                        FromUnit = t.FromUnit,
                        ToUnit = t.ToUnit,
                        UnitPrice = t.UnitPrice ?? 0
                    }).ToList()
                    : new List<TariffTierDto>()
            });

            await LoadTariffsAsync(saved.Id);
            StatusMessage = saved.IsActive
                ? "Đã lưu biểu giá."
                : "Đã lưu biểu giá. Biểu giá chưa được áp dụng, bấm \"Kích hoạt\" để dùng khi lập hóa đơn.";
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or KeyNotFoundException)
        {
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

    /// <summary>
    /// Kích hoạt biểu giá đang chọn (tắt biểu giá cùng loại đang dùng)
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanActivate))]
    public async Task ActivateAsync()
    {
        if (EditId is not { } id) return;

        var typeName = SelectedType.DisplayName.ToLowerInvariant();
        var confirmed = await _dialogService.ShowConfirmAsync("Kích hoạt biểu giá",
            $"Dùng \"{Name}\" làm biểu giá {typeName} khi lập hóa đơn từ nay? Biểu giá {typeName} đang dùng sẽ bị tắt.");
        if (!confirmed) return;

        ErrorMessage = null;
        try
        {
            await _tariffService.ActivateTariffAsync(id);
            await LoadTariffsAsync(id);
            StatusMessage = "Đã kích hoạt biểu giá.";
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
    }

    private bool CanSave() => !IsBusy;

    private bool CanActivate() => EditId != null && !EditingIsActive;

    /// <summary>
    /// Xóa biểu giá đang chọn (không xóa được biểu giá đang hoạt động)
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanDelete))]
    public async Task DeleteAsync()
    {
        if (EditId is not { } id) return;

        var confirmed = await _dialogService.ShowConfirmAsync("Xóa biểu giá", $"Xóa biểu giá \"{Name}\"?");
        if (!confirmed) return;

        ErrorMessage = null;
        try
        {
            await _tariffService.DeleteTariffAsync(id);
            await LoadTariffsAsync();
            StatusMessage = "Đã xóa biểu giá.";
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
    }

    private bool CanDelete() => EditId != null && !EditingIsActive;

    [RelayCommand]
    public void Close() => CloseAction?.Invoke(true);

    private static string Format(decimal value) => value.ToString("#,##0.##", VietnameseCulture);
}

using Dormitory.Application.DTOs;
using Dormitory.Application.Interfaces;
using Dormitory.Core.Entities;
using Dormitory.Core.Enums;
using Dormitory.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Dormitory.Infrastructure.Services;

/// <summary>
/// Quản lý biểu giá điện nước: xem, tạo/sửa, kích hoạt (mỗi loại tối đa một biểu giá hoạt động) và xóa
/// </summary>
public class UtilityTariffService : IUtilityTariffService
{
    private const int MaxNameLength = 200;

    private readonly DormitoryDbContext _context;
    private readonly ITariffCalculationService _calculator;

    public UtilityTariffService(DormitoryDbContext context, ITariffCalculationService calculator)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _calculator = calculator ?? throw new ArgumentNullException(nameof(calculator));
    }

    /// <inheritdoc />
    public async Task<List<UtilityTariffDto>> GetTariffsAsync(UtilityType? type = null)
    {
        var query = _context.UtilityTariffs.Include(t => t.Tiers).AsNoTracking();
        if (type.HasValue)
        {
            query = query.Where(t => t.Type == type.Value);
        }

        var tariffs = await query.ToListAsync();

        return tariffs
            .OrderBy(t => t.Type)
            .ThenByDescending(t => t.IsActive)
            .ThenByDescending(t => t.CreatedAt)
            .Select(ToDto)
            .ToList();
    }

    /// <inheritdoc />
    public async Task<UtilityTariffDto?> GetActiveTariffAsync(UtilityType type)
    {
        var tariff = await _context.UtilityTariffs
            .Include(t => t.Tiers)
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Type == type && t.IsActive);

        return tariff == null ? null : ToDto(tariff);
    }

    /// <inheritdoc />
    public async Task<UtilityTariffDto> SaveTariffAsync(SaveUtilityTariffRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var name = (request.Name ?? string.Empty).Trim();
        if (name.Length == 0)
        {
            throw new ArgumentException("Tên biểu giá không được để trống.", nameof(request));
        }

        if (name.Length > MaxNameLength)
        {
            throw new ArgumentException($"Tên biểu giá không được dài quá {MaxNameLength} ký tự.", nameof(request));
        }

        if (!Enum.IsDefined(request.Type))
        {
            throw new ArgumentException("Loại tiện ích không hợp lệ.", nameof(request));
        }

        // Kiểm tra cấu hình trên bản nháp trước khi đụng tới CSDL
        var draft = new UtilityTariff
        {
            Name = name,
            Type = request.Type,
            IsTiered = request.IsTiered,
            FlatRate = request.IsTiered ? 0 : request.FlatRate,
            Tiers = request.IsTiered ? BuildTiers(request.Tiers) : new List<TariffTier>()
        };

        var errors = _calculator.ValidateTariff(draft);
        if (errors.Count > 0)
        {
            throw new ArgumentException(string.Join(" ", errors), nameof(request));
        }

        // Cập nhật cần 2 lần SaveChanges (xóa bậc cũ rồi thêm bậc mới) nên bọc trong một transaction
        await using var transaction = await _context.Database.BeginTransactionAsync();

        UtilityTariff tariff;
        if (request.Id is null)
        {
            draft.IsActive = false;
            draft.CreatedAt = DateTime.UtcNow;
            _context.UtilityTariffs.Add(draft);
            tariff = draft;
        }
        else
        {
            tariff = await _context.UtilityTariffs
                .Include(t => t.Tiers)
                .FirstOrDefaultAsync(t => t.Id == request.Id.Value)
                ?? throw new KeyNotFoundException($"Không tìm thấy biểu giá có ID {request.Id.Value}.");

            if (tariff.Type != request.Type)
            {
                throw new ArgumentException("Không được đổi loại tiện ích của biểu giá đã tạo.", nameof(request));
            }

            tariff.Name = draft.Name;
            tariff.IsTiered = draft.IsTiered;
            tariff.FlatRate = draft.FlatRate;

            // Thay toàn bộ danh sách bậc; xóa bậc cũ trước để không vướng unique (UtilityTariffId, TierNumber)
            if (tariff.Tiers.Count > 0)
            {
                _context.TariffTiers.RemoveRange(tariff.Tiers);
                await _context.SaveChangesAsync();
            }

            foreach (var tier in draft.Tiers)
            {
                tariff.Tiers.Add(tier);
            }
        }

        await _context.SaveChangesAsync();
        await transaction.CommitAsync();
        return ToDto(tariff);
    }

    /// <inheritdoc />
    public async Task ActivateTariffAsync(int tariffId)
    {
        var tariff = await _context.UtilityTariffs
            .Include(t => t.Tiers)
            .FirstOrDefaultAsync(t => t.Id == tariffId)
            ?? throw new KeyNotFoundException($"Không tìm thấy biểu giá có ID {tariffId}.");

        if (tariff.IsActive)
        {
            return;
        }

        var errors = _calculator.ValidateTariff(tariff);
        if (errors.Count > 0)
        {
            throw new InvalidOperationException(
                $"Không thể kích hoạt biểu giá không hợp lệ: {string.Join(" ", errors)}");
        }

        await using var transaction = await _context.Database.BeginTransactionAsync();

        // Bước 1: tắt biểu giá đang hoạt động cùng loại (lưu riêng để không vi phạm index duy nhất có lọc)
        var currentlyActive = await _context.UtilityTariffs
            .Where(t => t.Type == tariff.Type && t.IsActive && t.Id != tariff.Id)
            .ToListAsync();
        foreach (var other in currentlyActive)
        {
            other.IsActive = false;
        }
        await _context.SaveChangesAsync();

        // Bước 2: bật biểu giá được chọn
        tariff.IsActive = true;
        await _context.SaveChangesAsync();

        await transaction.CommitAsync();
    }

    /// <inheritdoc />
    public async Task<bool> DeleteTariffAsync(int tariffId)
    {
        var tariff = await _context.UtilityTariffs.FirstOrDefaultAsync(t => t.Id == tariffId);
        if (tariff == null)
        {
            return false;
        }

        if (tariff.IsActive)
        {
            throw new InvalidOperationException(
                "Không thể xóa biểu giá đang hoạt động. Hãy kích hoạt biểu giá khác trước.");
        }

        _context.UtilityTariffs.Remove(tariff);
        await _context.SaveChangesAsync();
        return true;
    }

    private static List<TariffTier> BuildTiers(IEnumerable<TariffTierDto>? tiers) =>
        (tiers ?? Enumerable.Empty<TariffTierDto>())
            .Select(t => new TariffTier
            {
                TierNumber = t.TierNumber,
                FromUnit = t.FromUnit,
                ToUnit = t.ToUnit,
                UnitPrice = t.UnitPrice
            })
            .ToList();

    private static UtilityTariffDto ToDto(UtilityTariff tariff) => new()
    {
        Id = tariff.Id,
        Name = tariff.Name,
        Type = tariff.Type,
        IsTiered = tariff.IsTiered,
        FlatRate = tariff.FlatRate,
        IsActive = tariff.IsActive,
        CreatedAt = tariff.CreatedAt,
        Tiers = tariff.Tiers
            .OrderBy(t => t.TierNumber)
            .Select(t => new TariffTierDto
            {
                TierNumber = t.TierNumber,
                FromUnit = t.FromUnit,
                ToUnit = t.ToUnit,
                UnitPrice = t.UnitPrice
            })
            .ToList()
    };
}

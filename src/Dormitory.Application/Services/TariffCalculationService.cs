using Dormitory.Application.DTOs;
using Dormitory.Application.Interfaces;
using Dormitory.Core.Entities;

namespace Dormitory.Application.Services;

/// <summary>
/// Tính tiền điện nước theo biểu giá. Bậc <c>n</c> bao phủ khoảng nửa mở (FromUnit, ToUnit];
/// thành tiền từng bậc giữ nguyên độ chính xác, chỉ làm tròn một lần ở tổng (tới đồng, làm tròn xa số 0)
/// </summary>
public class TariffCalculationService : ITariffCalculationService
{
    /// <inheritdoc />
    public TariffCalculationResult Calculate(decimal usage, UtilityTariff tariff)
    {
        ArgumentNullException.ThrowIfNull(tariff);

        if (usage < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(usage), usage, "Số đơn vị tiêu thụ không được âm.");
        }

        var errors = ValidateTariff(tariff);
        if (errors.Count > 0)
        {
            throw new InvalidOperationException(
                $"Biểu giá \"{tariff.Name}\" không hợp lệ: {string.Join(" ", errors)}");
        }

        var lines = new List<TierChargeLine>();

        if (usage > 0)
        {
            if (!tariff.IsTiered)
            {
                lines.Add(new TierChargeLine(1, 0, null, usage, tariff.FlatRate, usage * tariff.FlatRate));
            }
            else
            {
                foreach (var tier in tariff.Tiers.OrderBy(t => t.TierNumber))
                {
                    var upper = tier.ToUnit.HasValue ? Math.Min(usage, tier.ToUnit.Value) : usage;
                    var units = upper - tier.FromUnit;
                    if (units <= 0)
                    {
                        // Các bậc phía sau cũng không còn tiêu thụ
                        break;
                    }

                    lines.Add(new TierChargeLine(
                        tier.TierNumber, tier.FromUnit, tier.ToUnit, units, tier.UnitPrice, units * tier.UnitPrice));
                }
            }
        }

        return new TariffCalculationResult
        {
            Type = tariff.Type,
            TariffId = tariff.Id,
            TariffName = tariff.Name,
            Usage = usage,
            TotalAmount = Math.Round(lines.Sum(l => l.Amount), 0, MidpointRounding.AwayFromZero),
            Lines = lines
        };
    }

    /// <inheritdoc />
    public IReadOnlyList<string> ValidateTariff(UtilityTariff tariff)
    {
        ArgumentNullException.ThrowIfNull(tariff);

        var errors = new List<string>();

        if (!tariff.IsTiered)
        {
            if (tariff.FlatRate < 0)
            {
                errors.Add("Đơn giá đồng giá không được âm.");
            }
            return errors;
        }

        var tiers = tariff.Tiers.OrderBy(t => t.TierNumber).ToList();
        if (tiers.Count == 0)
        {
            errors.Add("Biểu giá bậc thang phải có ít nhất một bậc.");
            return errors;
        }

        for (var i = 0; i < tiers.Count; i++)
        {
            var tier = tiers[i];
            var expectedNumber = i + 1;
            var isLast = i == tiers.Count - 1;

            if (tier.TierNumber != expectedNumber)
            {
                errors.Add($"Số thứ tự bậc phải liên tục từ 1 (mong đợi bậc {expectedNumber}, nhận bậc {tier.TierNumber}).");
            }

            if (i == 0 && tier.FromUnit != 0)
            {
                errors.Add("Bậc 1 phải bắt đầu từ 0.");
            }

            if (i > 0 && tiers[i - 1].ToUnit.HasValue && tier.FromUnit != tiers[i - 1].ToUnit!.Value)
            {
                errors.Add($"Bậc {tier.TierNumber} phải bắt đầu đúng tại mức kết thúc của bậc {tiers[i - 1].TierNumber} ({tiers[i - 1].ToUnit!.Value:0.##}).");
            }

            if (tier.ToUnit.HasValue)
            {
                if (isLast)
                {
                    errors.Add($"Bậc cuối (bậc {tier.TierNumber}) phải để trống mức kết thúc (không giới hạn).");
                }

                if (tier.ToUnit.Value <= tier.FromUnit)
                {
                    errors.Add($"Bậc {tier.TierNumber} có mức kết thúc phải lớn hơn mức bắt đầu.");
                }
            }
            else if (!isLast)
            {
                errors.Add($"Chỉ bậc cuối được để trống mức kết thúc (bậc {tier.TierNumber} đang để trống).");
            }

            if (tier.UnitPrice < 0)
            {
                errors.Add($"Đơn giá bậc {tier.TierNumber} không được âm.");
            }
        }

        return errors;
    }
}

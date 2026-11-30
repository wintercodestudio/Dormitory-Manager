using Dormitory.Application.Services;
using Dormitory.Core.Entities;
using Dormitory.Core.Enums;
using FluentAssertions;
using Xunit;

namespace Dormitory.UnitTests.Services;

/// <summary>
/// Kiểm thử thuật toán tính tiền điện nước bậc thang / đồng giá và kiểm tra hợp lệ biểu giá (Phase 11 — Task 3)
/// </summary>
public class TariffCalculationServiceTests
{
    private readonly TariffCalculationService _service = new();

    /// <summary>
    /// Biểu giá điện 5 bậc theo QĐ 2892/QĐ-BCT (giống dữ liệu seed)
    /// </summary>
    private static UtilityTariff Evn2892() => new()
    {
        Id = 1,
        Name = "Điện bậc thang QĐ 2892",
        Type = UtilityType.Electricity,
        IsTiered = true,
        Tiers = new List<TariffTier>
        {
            new() { TierNumber = 1, FromUnit = 0, ToUnit = 100, UnitPrice = 1901 },
            new() { TierNumber = 2, FromUnit = 100, ToUnit = 200, UnitPrice = 2289 },
            new() { TierNumber = 3, FromUnit = 200, ToUnit = 400, UnitPrice = 2894 },
            new() { TierNumber = 4, FromUnit = 400, ToUnit = 700, UnitPrice = 3456 },
            new() { TierNumber = 5, FromUnit = 700, ToUnit = null, UnitPrice = 3844 }
        }
    };

    private static UtilityTariff Flat(decimal rate, UtilityType type = UtilityType.Water) => new()
    {
        Id = 3,
        Name = "Đồng giá",
        Type = type,
        IsTiered = false,
        FlatRate = rate
    };

    private static UtilityTariff Tiered(params (int Number, decimal From, decimal? To, decimal Price)[] tiers) => new()
    {
        Name = "Thử nghiệm",
        Type = UtilityType.Electricity,
        IsTiered = true,
        Tiers = tiers.Select(t => new TariffTier
        {
            TierNumber = t.Number,
            FromUnit = t.From,
            ToUnit = t.To,
            UnitPrice = t.Price
        }).ToList()
    };

    // ===================== Calculate =====================

    [Fact]
    public void Calculate_ZeroUsage_ShouldReturnZeroWithNoLines()
    {
        var result = _service.Calculate(0, Evn2892());

        result.TotalAmount.Should().Be(0);
        result.Lines.Should().BeEmpty();
        result.Usage.Should().Be(0);
    }

    [Fact]
    public void Calculate_UsageInsideFirstTier_ShouldUseOnlyTierOne()
    {
        var result = _service.Calculate(50, Evn2892());

        result.TotalAmount.Should().Be(95050); // 50 × 1.901
        result.Lines.Should().ContainSingle()
            .Which.Should().Be(new Dormitory.Application.DTOs.TierChargeLine(1, 0, 100, 50, 1901, 95050));
    }

    [Fact]
    public void Calculate_UsageExactlyAtFirstBoundary_ShouldStayInTierOne()
    {
        var result = _service.Calculate(100, Evn2892());

        result.TotalAmount.Should().Be(190100);
        result.Lines.Should().ContainSingle().Which.TierNumber.Should().Be(1);
    }

    [Fact]
    public void Calculate_UsageJustAboveBoundary_ShouldSpillFractionIntoTierTwo()
    {
        var result = _service.Calculate(100.5m, Evn2892());

        result.Lines.Should().HaveCount(2);
        result.Lines[1].Units.Should().Be(0.5m);
        result.Lines[1].Amount.Should().Be(1144.5m);
        result.TotalAmount.Should().Be(191245); // 190.100 + 1.144,5 → làm tròn lên
    }

    [Fact]
    public void Calculate_SpecExample250kWh_ShouldBe563700()
    {
        var result = _service.Calculate(250, Evn2892());

        result.TotalAmount.Should().Be(563700); // 100×1.901 + 100×2.289 + 50×2.894
        result.Lines.Select(l => l.Units).Should().Equal(100m, 100m, 50m);
        result.Lines.Select(l => l.TierNumber).Should().Equal(1, 2, 3);
    }

    [Fact]
    public void Calculate_UsageExactlyAtTierThreeBoundary_ShouldFillThreeTiers()
    {
        var result = _service.Calculate(400, Evn2892());

        result.Lines.Select(l => l.Units).Should().Equal(100m, 100m, 200m);
        result.TotalAmount.Should().Be(997_800); // 190.100 + 228.900 + 578.800
    }

    [Fact]
    public void Calculate_UsageBeyondHighestTier_ShouldChargeOpenEndedLastTier()
    {
        var result = _service.Calculate(1000, Evn2892());

        result.Lines.Should().HaveCount(5);
        result.Lines[4].Units.Should().Be(300);
        result.Lines[4].ToUnit.Should().BeNull();
        // 190.100 + 228.900 + 578.800 + 1.036.800 + 1.153.200
        result.TotalAmount.Should().Be(3_187_800);
    }

    [Fact]
    public void Calculate_TiersStoredOutOfOrder_ShouldStillComputeByTierNumber()
    {
        var tariff = Evn2892();
        tariff.Tiers = tariff.Tiers.Reverse().ToList();

        var result = _service.Calculate(250, tariff);

        result.TotalAmount.Should().Be(563700);
        result.Lines.Select(l => l.TierNumber).Should().Equal(1, 2, 3);
    }

    [Fact]
    public void Calculate_SingleOpenEndedTier_ShouldActLikeFlatRate()
    {
        var result = _service.Calculate(42, Tiered((1, 0, null, 3500)));

        result.TotalAmount.Should().Be(147000);
        result.Lines.Should().ContainSingle();
    }

    [Fact]
    public void Calculate_FlatRate_ShouldProduceSingleLine()
    {
        var result = _service.Calculate(12.5m, Flat(15000));

        result.TotalAmount.Should().Be(187500);
        result.Type.Should().Be(UtilityType.Water);
        result.Lines.Should().ContainSingle()
            .Which.Should().Be(new Dormitory.Application.DTOs.TierChargeLine(1, 0, null, 12.5m, 15000, 187500));
    }

    [Fact]
    public void Calculate_FlatRateIgnoresStrayTiers()
    {
        var tariff = Flat(15000);
        tariff.Tiers.Add(new TariffTier { TierNumber = 1, FromUnit = 0, ToUnit = 5, UnitPrice = 1 });

        var result = _service.Calculate(10, tariff);

        result.TotalAmount.Should().Be(150000);
    }

    [Theory]
    [InlineData(0.5, 1)]       // 0,5 đồng → làm tròn xa số 0 = 1
    [InlineData(0.49, 0)]
    [InlineData(1.5, 2)]
    [InlineData(2.5, 3)]       // AwayFromZero, không phải banker's rounding (2)
    public void Calculate_ShouldRoundTotalAwayFromZeroToWholeDong(decimal usage, decimal expected)
    {
        var result = _service.Calculate(usage, Flat(1));

        result.TotalAmount.Should().Be(expected);
        result.Lines.Single().Amount.Should().Be(usage); // dòng chi tiết không làm tròn
    }

    [Fact]
    public void Calculate_ShouldRoundOnlyOnceAtTotal()
    {
        // Mỗi bậc có phần lẻ 0,4 đồng: làm tròn từng dòng sẽ ra 0, làm tròn tổng (0,8) ra 1
        var tariff = Tiered((1, 0, 1, 0.4m), (2, 1, null, 0.4m));

        var result = _service.Calculate(2, tariff);

        result.Lines.Sum(l => l.Amount).Should().Be(0.8m);
        result.TotalAmount.Should().Be(1);
    }

    [Fact]
    public void Calculate_ShouldCarryTariffIdentityIntoResult()
    {
        var result = _service.Calculate(10, Evn2892());

        result.TariffId.Should().Be(1);
        result.TariffName.Should().Be("Điện bậc thang QĐ 2892");
        result.Type.Should().Be(UtilityType.Electricity);
        result.Usage.Should().Be(10);
    }

    [Fact]
    public void Calculate_NegativeUsage_ShouldThrow()
    {
        var act = () => _service.Calculate(-1, Evn2892());

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Calculate_InvalidTariff_ShouldThrowWithReasons()
    {
        var tariff = Tiered((1, 0, 100, 1901), (2, 150, null, 2289)); // hở khoảng 100–150

        var act = () => _service.Calculate(120, tariff);

        act.Should().Throw<InvalidOperationException>().WithMessage("*Bậc 2*");
    }

    [Fact]
    public void Calculate_NullTariff_ShouldThrow()
    {
        var act = () => _service.Calculate(1, null!);

        act.Should().Throw<ArgumentNullException>();
    }

    // ===================== ValidateTariff =====================

    [Fact]
    public void ValidateTariff_SeedTariffs_ShouldBeValid()
    {
        _service.ValidateTariff(Evn2892()).Should().BeEmpty();
        _service.ValidateTariff(Flat(15000)).Should().BeEmpty();
        _service.ValidateTariff(Flat(0)).Should().BeEmpty();
    }

    [Fact]
    public void ValidateTariff_NegativeFlatRate_ShouldFail()
    {
        _service.ValidateTariff(Flat(-1)).Should().ContainSingle().Which.Should().Contain("không được âm");
    }

    [Fact]
    public void ValidateTariff_TieredWithoutTiers_ShouldFail()
    {
        _service.ValidateTariff(Tiered()).Should().ContainSingle().Which.Should().Contain("ít nhất một bậc");
    }

    [Fact]
    public void ValidateTariff_FirstTierNotStartingAtZero_ShouldFail()
    {
        _service.ValidateTariff(Tiered((1, 10, null, 1000)))
            .Should().Contain(e => e.Contains("Bậc 1 phải bắt đầu từ 0"));
    }

    [Fact]
    public void ValidateTariff_NonContiguousTierNumbers_ShouldFail()
    {
        _service.ValidateTariff(Tiered((1, 0, 100, 1000), (3, 100, null, 2000)))
            .Should().Contain(e => e.Contains("liên tục"));
    }

    [Fact]
    public void ValidateTariff_GapOrOverlapBetweenTiers_ShouldFail()
    {
        _service.ValidateTariff(Tiered((1, 0, 100, 1000), (2, 101, null, 2000)))
            .Should().Contain(e => e.Contains("Bậc 2 phải bắt đầu"));
        _service.ValidateTariff(Tiered((1, 0, 100, 1000), (2, 90, null, 2000)))
            .Should().Contain(e => e.Contains("Bậc 2 phải bắt đầu"));
    }

    [Fact]
    public void ValidateTariff_LastTierWithUpperBound_ShouldFail()
    {
        _service.ValidateTariff(Tiered((1, 0, 100, 1000), (2, 100, 200, 2000)))
            .Should().Contain(e => e.Contains("Bậc cuối"));
    }

    [Fact]
    public void ValidateTariff_OpenEndedTierInTheMiddle_ShouldFail()
    {
        _service.ValidateTariff(Tiered((1, 0, null, 1000), (2, 100, null, 2000)))
            .Should().Contain(e => e.Contains("Chỉ bậc cuối"));
    }

    [Fact]
    public void ValidateTariff_UpperBoundNotGreaterThanLower_ShouldFail()
    {
        _service.ValidateTariff(Tiered((1, 0, 0, 1000), (2, 0, null, 2000)))
            .Should().Contain(e => e.Contains("lớn hơn mức bắt đầu"));
    }

    [Fact]
    public void ValidateTariff_NegativeTierPrice_ShouldFail()
    {
        _service.ValidateTariff(Tiered((1, 0, 100, 1000), (2, 100, null, -5)))
            .Should().Contain(e => e.Contains("Đơn giá bậc 2"));
    }
}

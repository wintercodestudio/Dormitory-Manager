using Dormitory.Application.Interfaces;
using Dormitory.Core.Entities;
using Dormitory.Desktop.ViewModels;
using FluentAssertions;
using Moq;
using Xunit;

namespace Dormitory.UnitTests.ViewModels;

/// <summary>
/// Kiểm thử hộp thoại lập hóa đơn thủ công
/// </summary>
public class BillDialogViewModelTests
{
    [Fact]
    public void DefaultRates_ShouldMatchBillDefaults()
    {
        var vm = new BillDialogViewModel(Mock.Of<IBillService>(), Mock.Of<IRoomService>());

        vm.ElectricRate.Should().Be(3500).And.Be(new Bill().ElectricRate);
        vm.WaterRate.Should().Be(15000).And.Be(new Bill().WaterRate);
    }
}

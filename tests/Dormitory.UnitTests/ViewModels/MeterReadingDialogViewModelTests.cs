using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Dormitory.Application.DTOs;
using Dormitory.Application.Interfaces;
using Dormitory.Core.Enums;
using Dormitory.Desktop.ViewModels;
using FluentAssertions;
using Moq;
using Xunit;

namespace Dormitory.UnitTests.ViewModels;

/// <summary>
/// Kiểm thử hộp thoại ghi / sửa chỉ số điện nước
/// </summary>
public class MeterReadingDialogViewModelTests
{
    private readonly Mock<IMeterReadingService> _meterService = new();
    private readonly Mock<IRoomService> _roomService = new();

    public MeterReadingDialogViewModelTests()
    {
        _roomService.Setup(r => r.GetAllRoomsAsync(It.IsAny<string?>(), It.IsAny<RoomStatus?>()))
            .ReturnsAsync(new List<RoomDto>
            {
                new() { Id = 1, RoomNumber = "101", Building = "A" },
                new() { Id = 2, RoomNumber = "102", Building = "A" },
                new() { Id = 3, RoomNumber = "201", Building = "B" },
                new() { Id = 4, RoomNumber = "202", Building = "B" }
            });

        _meterService.Setup(m => m.GetPreviousIndicesAsync(11, 2026))
            .ReturnsAsync(new Dictionary<int, PreviousMeterIndex>
            {
                [1] = new() { RoomId = 1, ElectricIndex = 1200, WaterIndex = 340, ElectricSource = MeterIndexSource.PreviousReading, WaterSource = MeterIndexSource.PreviousReading },
                [2] = new() { RoomId = 2, ElectricIndex = 800, WaterIndex = 90, ElectricSource = MeterIndexSource.LastBill, WaterSource = MeterIndexSource.LastBill },
                [3] = new() { RoomId = 3 },
                [4] = new() { RoomId = 4, WaterIndex = 10, WaterSource = MeterIndexSource.LastBill }
            });
    }

    private MeterReadingDialogViewModel CreateNew() => new(_meterService.Object, _roomService.Object, 11, 2026);

    [Fact]
    public async Task SelectRoom_ShouldPrefillOldIndicesFromSystem()
    {
        var vm = CreateNew();
        await vm.InitializeAsync();

        vm.SelectedRoom = vm.Rooms[0];

        vm.OldElectricIndex.Should().Be(1200);
        vm.OldWaterIndex.Should().Be(340);
        vm.OldIndexSourceText.Should().Contain("kỳ trước");
        vm.WarningMessage.Should().BeNull();
        vm.CanChooseRoom.Should().BeTrue();
    }

    [Fact]
    public async Task SelectRoom_WithoutHistory_ShouldPrefillZeroAndExplain()
    {
        var vm = CreateNew();
        await vm.InitializeAsync();

        vm.SelectedRoom = vm.Rooms[2];

        vm.OldElectricIndex.Should().Be(0);
        vm.OldWaterIndex.Should().Be(0);
        vm.OldIndexSourceText.Should().Contain("chưa có dữ liệu");
    }

    [Fact]
    public async Task EditOldIndex_DifferentFromSystem_ShouldWarnButAllowSave()
    {
        var vm = CreateNew();
        await vm.InitializeAsync();
        vm.SelectedRoom = vm.Rooms[1];

        vm.OldElectricIndex = 750;

        vm.WarningMessage.Should().Contain("Điện cũ").And.Contain("800");
    }

    [Fact]
    public async Task SelectRoom_AlreadyRecorded_ShouldWarnOverwrite()
    {
        var vm = CreateNew();
        await vm.InitializeAsync(new[] { 1 });

        vm.SelectedRoom = vm.Rooms[0];

        vm.WarningMessage.Should().Contain("ghi đè");
    }

    [Fact]
    public async Task Usage_ShouldFollowInputs_AndFlagNegative()
    {
        var vm = CreateNew();
        await vm.InitializeAsync();
        vm.SelectedRoom = vm.Rooms[0];

        vm.NewElectricIndex = 1350;
        vm.NewWaterIndex = 330;

        vm.ElectricUsage.Should().Be(150);
        vm.ElectricUsageText.Should().Be("150 kWh");
        vm.WaterUsageText.Should().Be("Chỉ số mới nhỏ hơn chỉ số cũ");
    }

    [Fact]
    public async Task Save_WithoutRoom_ShouldShowError()
    {
        var vm = CreateNew();
        await vm.InitializeAsync();

        await vm.SaveAsync();

        vm.ErrorMessage.Should().Be("Vui lòng chọn phòng.");
        _meterService.Verify(m => m.UpsertReadingAsync(It.IsAny<UpsertMeterReadingRequest>()), Times.Never);
    }

    [Fact]
    public async Task Save_WithMissingNewIndex_ShouldShowError()
    {
        var vm = CreateNew();
        await vm.InitializeAsync();
        vm.SelectedRoom = vm.Rooms[0];
        vm.NewElectricIndex = 1300;

        await vm.SaveAsync();

        vm.ErrorMessage.Should().Contain("Vui lòng nhập đủ");
        _meterService.Verify(m => m.UpsertReadingAsync(It.IsAny<UpsertMeterReadingRequest>()), Times.Never);
    }

    [Fact]
    public async Task Save_Valid_ShouldUpsertAndClose()
    {
        UpsertMeterReadingRequest? sent = null;
        _meterService.Setup(m => m.UpsertReadingAsync(It.IsAny<UpsertMeterReadingRequest>()))
            .Callback<UpsertMeterReadingRequest>(r => sent = r)
            .ReturnsAsync(new MeterReadingDto());
        var vm = CreateNew();
        bool? closed = null;
        vm.CloseAction = r => closed = r;
        await vm.InitializeAsync();
        vm.SelectedRoom = vm.Rooms[0];
        vm.NewElectricIndex = 1300;
        vm.NewWaterIndex = 352.5m;
        vm.Note = "Ghi lúc 8h";

        await vm.SaveAsync();

        closed.Should().BeTrue();
        vm.ErrorMessage.Should().BeNull();
        sent.Should().BeEquivalentTo(new UpsertMeterReadingRequest
        {
            RoomId = 1, Month = 11, Year = 2026,
            OldElectricIndex = 1200, NewElectricIndex = 1300,
            OldWaterIndex = 340, NewWaterIndex = 352.5m,
            Note = "Ghi lúc 8h"
        });
    }

    [Fact]
    public async Task Save_ServiceRejects_ShouldShowMessageWithoutParameterName()
    {
        _meterService.Setup(m => m.UpsertReadingAsync(It.IsAny<UpsertMeterReadingRequest>()))
            .ThrowsAsync(new ArgumentException("Chỉ số điện mới phải lớn hơn hoặc bằng chỉ số cũ.", "request"));
        var vm = CreateNew();
        bool? closed = null;
        vm.CloseAction = r => closed = r;
        await vm.InitializeAsync();
        vm.SelectedRoom = vm.Rooms[0];
        vm.NewElectricIndex = 1000;
        vm.NewWaterIndex = 350;

        await vm.SaveAsync();

        closed.Should().BeNull();
        vm.ErrorMessage.Should().Be("Chỉ số điện mới phải lớn hơn hoặc bằng chỉ số cũ.");
        vm.IsBusy.Should().BeFalse();
    }

    [Fact]
    public async Task EditMode_ShouldLoadExistingValuesAndLockRoom()
    {
        var existing = new MeterReadingDto
        {
            Id = 9, RoomId = 2, RoomNumber = "102", Building = "A", Month = 11, Year = 2026,
            OldElectricIndex = 800, NewElectricIndex = 900, OldWaterIndex = 90, NewWaterIndex = 97, Note = "cũ"
        };
        var vm = new MeterReadingDialogViewModel(_meterService.Object, _roomService.Object, 11, 2026, existing);

        await vm.InitializeAsync(new[] { 2 });

        vm.IsEditMode.Should().BeTrue();
        vm.CanChooseRoom.Should().BeFalse();
        vm.DialogTitle.Should().Contain("102");
        vm.NewElectricIndex.Should().Be(900);
        vm.ElectricUsage.Should().Be(100);
        vm.Note.Should().Be("cũ");
        vm.WarningMessage.Should().BeNull("sửa chính bản ghi của phòng không phải ghi đè");
        _roomService.Verify(r => r.GetAllRoomsAsync(It.IsAny<string?>(), It.IsAny<RoomStatus?>()), Times.Never);
    }

    [Fact]
    public void Cancel_ShouldCloseWithFalse()
    {
        var vm = CreateNew();
        bool? closed = null;
        vm.CloseAction = r => closed = r;

        vm.CancelCommand.Execute(null);

        closed.Should().BeFalse();
    }

    [Fact]
    public async Task SelectRoom_OnlyWaterHasHistory_ShouldExplainAndWarnAboutElectric()
    {
        var vm = CreateNew();
        await vm.InitializeAsync();

        vm.SelectedRoom = vm.Rooms.Single(r => r.Id == 4);
        vm.NewElectricIndex = 1200;
        vm.NewWaterIndex = 15;

        vm.OldWaterIndex.Should().Be(10);
        vm.OldIndexSourceText.Should().Contain("Điện: chưa có dữ liệu").And.Contain("Nước: lấy từ hóa đơn");
        vm.WarningMessage.Should().Contain("Điện đang tính từ chỉ số 0").And.NotContain("Nước đang tính");

        vm.OldElectricIndex = 1150;
        vm.WarningMessage.Should().BeNull();
    }
}

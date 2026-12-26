# Phương án Task 6: Lập hóa đơn hàng loạt theo biểu giá (Phase 11)

> Bổ sung và thay thế các phần tương ứng ở mục 6.7, 6.8, 6.10 của [spec-metering-tariffs.md](spec-metering-tariffs.md).

> **Trạng thái (2026-12-25):** Đợt 1 (mục 8) đã gộp ở PR #5. **Q8** đã chốt: đồng giá 3.500đ/kWh. **Đợt 2 CHƯA DUYỆT**, còn chờ chủ dự án chốt **Q1** (tiền phòng).

## 1. Quy tắc nghiệp vụ

| # | Quy tắc | Lý do |
|---|---|---|
| Q1 | **CHỜ CHỐT.** (a) `Room.PricePerMonth` một lần cho cả phòng, hoặc (b) tổng `Contract.MonthlyRate` các hợp đồng đạt Q2 | Code mâu thuẫn: hóa đơn lập tay thu một lần giá phòng, nhưng mỗi hợp đồng sinh viên cũng mặc định bằng nguyên giá phòng và mục 1.2 của spec ghi tiền phòng lấy từ hợp đồng |
| Q2 | Chỉ lập khi phòng có ít nhất một hợp đồng `Active` có thời hạn giao với kỳ (`StartDate` < ngày đầu kỳ sau và `EndDate` ≥ ngày đầu kỳ, không để phần giờ làm rớt hợp đồng) | Không thu tiền phòng không có người ở |
| Q3 | Phòng không đạt Q2: không lập, liệt kê kèm lý do: chưa có hợp đồng / hợp đồng quá hạn ngày X (gia hạn rồi lập lại) / hợp đồng đã thanh lý (lập tay nếu còn phải thu). Hiện rõ số điện, nước chưa thu của phòng đó | Người dùng tự quyết, không thu nhầm |
| Q4 | Phòng đã có hóa đơn cùng kỳ (kể cả lập tay): bỏ qua, nêu mã hóa đơn | Không thu hai lần |
| Q5 | Phòng có hợp đồng hiệu lực nhưng chưa ghi chỉ số: bỏ qua, liệt kê "chưa ghi chỉ số" | Không để sót phòng mà không ai biết |
| Q6 | Thiếu biểu giá đang áp dụng cho điện hoặc nước: báo lỗi, không tạo hóa đơn nào | Không lập hóa đơn thiếu tiền |
| Q7 | Phụ phí mặc định 50.000đ, sửa được trong hộp thoại; hạn nộp mặc định giống hộp thoại lập tay | Giống hiện tại |
| Q8 | Đồng giá 3.500đ/kWh (chủ dự án chốt 25/12/2026). Bậc thang EVN để sẵn nhưng tắt | Bậc thang thu ít hơn 3.500đ cho tới khoảng 1.900 kWh/tháng. Đổi dữ liệu cài sẵn không ảnh hưởng CSDL đã có biểu giá |
| Q9 | Lập cho toàn bộ kỳ, không theo bộ lọc tòa; hộp thoại ghi rõ điều này | Đơn giản, tránh hiểu nhầm |
| Q10 | Chỉ số cũ thấp hơn chỉ số mới của hóa đơn gần nhất trước kỳ: bỏ qua, nêu lý do | Tránh thu hai lần cùng một lượng điện nước |
| Q11 | Bảng xem trước cảnh báo (vẫn lập được): phòng chưa có dữ liệu kỳ trước, kỳ trước bị sót hoặc có chỉ số chưa lập hóa đơn, tiêu thụ tăng đột biến | Số tiền có thể sai mà không ai để ý |

Không chia tiền theo ngày khi sinh viên vào/ra giữa tháng (hóa đơn lập tay hiện cũng không chia).

## 2. Dữ liệu

- `Bill` và `BillDto` thêm: `decimal? ElectricAmount`, `decimal? WaterAmount`, `string? UtilityChargeDetails`.
- `ElectricFee => ElectricAmount ?? ElectricUsage * ElectricRate` (nước tương tự). Hóa đơn cũ có giá trị null nên giữ nguyên số tiền.
- `ElectricRate` / `WaterRate` của hóa đơn hàng loạt = đơn giá bình quân làm tròn 2 số lẻ, chỉ để hiển thị; tiêu thụ 0 thì lấy `FlatRate` nếu đồng giá, ngược lại 0.
- `UtilityChargeDetails`: JSON chụp lại tên biểu giá và từng `TierChargeLine` của điện, nước tại lúc lập. Đọc lỗi thì coi như không có chi tiết, không làm hỏng việc in phiếu.
- Bốn chỗ ánh xạ `BillDto`: 3 chỗ trong `BillService` và `ReportService.cs:326`.

## 3. Nâng cấp CSDL

- `DatabaseSchemaUpgrader`: trong cùng transaction, nếu bảng `Bills` đã có mà thiếu cột (kiểm tra `PRAGMA table_info`) thì `ALTER TABLE "Bills" ADD COLUMN ... TEXT NULL`, chạy trước script `CREATE ... IF NOT EXISTS`.
- `RestoreDatabaseAsync`: nâng cấp **tệp tạm** sau khi kiểm tra toàn vẹn và **trước khi** ghi đè CSDL chính. Nâng cấp lỗi thì trả về false, dữ liệu đang dùng không bị đụng tới. Mở tệp tạm với `Pooling=False` để WAL được gộp trước khi sao chép.
  - Trước khi nâng cấp phải có đủ bảng lõi `Users`, `Rooms`, `Bills`; thiếu thì từ chối, tránh ghi đè bằng một tệp SQLite không liên quan.
  - Nạp luôn biểu giá mặc định nếu bảng trống (tách phần này của `DataSeeder` thành hàm dùng chung), không phải chờ khởi động lại.
  - Khôi phục xong thì xóa bộ theo dõi của context để không đọc lại dữ liệu cũ.
- `App.axaml.cs`: chỉ khi `EnsureCreated` hoặc nâng cấp lược đồ lỗi thì mới dừng: mở một cửa sổ lỗi độc lập làm `MainWindow` (ghi lỗi, đường dẫn CSDL và tệp `.bak`), không khởi động Webhook. Lỗi nạp dữ liệu mẫu vẫn chỉ ghi log như hiện nay.
- Không thêm index duy nhất `(RoomId, Month, Year)` cho `Bills`: dữ liệu cũ có thể đã trùng và làm hỏng việc nâng cấp.

## 4. Dịch vụ

- Interface mới `IBatchBillService` (không sửa `IBillService`, vốn có tác động rộng):
  - `PreviewAsync(month, year, options)` trả về `BatchBillPreview`: các dòng sẽ lập, các dòng bỏ qua kèm lý do, tổng tiền.
  - `GenerateAsync(month, year, options)` trả về `BatchBillGenerationResult`.
- Cài đặt `BatchBillService` ở Infrastructure (dùng `DormitoryDbContext`, như `UtilityTariffService`). Hai hàm dùng chung một hàm tính; `GenerateAsync` tính lại từ CSDL, không tin dữ liệu xem trước.
- Mỗi lần chạy dùng một `DormitoryDbContext` mới. Context hiện tại sống suốt đời ứng dụng, có thể còn giữ thực thể cũ hoặc thực thể lưu lỗi từ thao tác khác.
- Tạo mọi `Bill` và gán `UtilityMeterReading.Bill` rồi gọi **một** `SaveChangesAsync` (EF tự bọc trong một transaction). Lỗi thì bỏ cả context, không còn gì sót lại.
- Mã hóa đơn `HD-{yyyyMM}-{RoomNumber}`; trùng với CSDL hoặc trong cùng lô thì thêm `-R{RoomId}`. So trùng không phân biệt hoa thường (đối soát dùng `ToLower()`); ký tự ngoài `[A-Za-z0-9-]` trong số phòng đổi thành `-` trước khi so trùng.
- Sửa lỗi có sẵn ở `MeterReadingRules.LoadPreviousIndicesAsync`: chỉ số cũ lấy từ kỳ **gần nhất** trong cả chỉ số và hóa đơn, xét riêng điện và nước. Hiện chỉ số luôn thắng, kể cả khi hóa đơn lập tay mới hơn.
  - Bỏ qua chỉ số mới = 0 của hóa đơn (hóa đơn tay chỉ thu tiền phòng để chỉ số 0): nếu không, kỳ sau sẽ tính cả số công tơ. Cũng bỏ qua hóa đơn bắt đầu từ 0 mà thấp hơn số công tơ đã ghi trước đó.
  - Cùng kỳ có cả hai: lấy hóa đơn, vì đó là số đã thu tiền.

## 5. Giao diện

- Màn Điện Nước: nút `🧾 Lập hóa đơn` mở `BatchBillDialogWindow`: hạn nộp, phụ phí, bảng xem trước (phòng, tiền phòng, điện, nước, phụ phí, tổng, lý do bỏ qua), tổng cộng, nút `Lập N hóa đơn` (tắt khi N = 0 hoặc đang chạy). Đổi phụ phí thì tính lại.
- Hộp thoại lập tay lấy đơn giá mặc định từ biểu giá đồng giá đang áp dụng (chưa có biểu giá hoặc đang áp dụng bậc thang thì dùng giá mặc định: điện 3.500đ, nước 15.000đ, chủ dự án chốt 25/12/2026). Nếu điện đang áp dụng bậc thang thì ghi rõ hóa đơn lập tay chỉ tính một đơn giá.
- PDF và email: đơn giá ghi "BQ" khi tính theo bậc, thêm các dòng chi tiết từng bậc; chỉ số và tiêu thụ hiển thị tối đa 2 số lẻ thay vì làm tròn.

## 6. Kiểm thử (viết trước, thấy hỏng rồi mới sửa)

- `Bill`/`BillDto`: null giữ cách tính cũ; có giá trị thì dùng giá trị; tổng tiền đúng ở cả 4 chỗ ánh xạ.
- Nâng cấp: CSDL cũ thiếu cột được thêm cột và giữ dữ liệu; chạy hai lần an toàn; khôi phục bản sao lưu cũ đọc được hóa đơn; nâng cấp lỗi thì CSDL đang dùng nguyên vẹn.
- Lập hàng loạt: từng quy tắc Q1–Q6; biên thời hạn hợp đồng; phòng nhiều hợp đồng vẫn thu một lần tiền phòng; trùng số phòng giữa hai tòa; chạy lần hai không tạo thêm; lỗi giữa chừng không để lại gì; xóa hóa đơn rồi lập lại được.
- PDF, email có chi tiết bậc; hóa đơn cũ không đổi. Đối soát thanh toán khớp số tiền bậc thang.
- E2E: nhập chỉ số → lập hóa đơn → thấy trong màn Hóa đơn; dựng hộp thoại có dữ liệu.

- Bổ sung theo review: hóa đơn tay mới hơn chỉ số; lập hàng loạt sau một lần lưu lỗi và sau khi khôi phục; khôi phục bản v2.6 rồi lập ngay; khôi phục tệp SQLite lạ bị từ chối; kỳ đầu, kỳ sót, đột biến có cảnh báo; số phòng chỉ khác hoa thường hoặc có ký tự lạ.

## 7. Ngoài phạm vi

Chọn từng phòng để lập, chia tiền theo ngày, lập theo tòa. Phát hành v2.7.0 làm riêng và phải được chủ dự án đồng ý.

## 8. Chia đợt làm

**Đợt 1 (đã gộp ở PR #5; không phụ thuộc Q1, Q8; không tạo hóa đơn nào, không đổi số tiền của hóa đơn đã có):**
1. Sửa `MeterReadingRules.LoadPreviousIndicesAsync` lấy kỳ gần nhất (mục 4).
2. Ba cột mới của `Bill`/`BillDto`, bốn chỗ ánh xạ (mục 2).
3. `DatabaseSchemaUpgrader` thêm cột; khôi phục bản sao lưu cũ; báo lỗi nâng cấp khi khởi động (mục 3).
4. PDF và email hiện chỉ số, tiêu thụ tối đa 2 số lẻ thay vì làm tròn (mục 5).

**Đợt 2 (chờ chủ dự án chốt Q1; giá điện mặc định đã làm riêng trước):** `IBatchBillService`, bản chụp chi tiết bậc và phần hiện trên PDF/email, hộp thoại lập hàng loạt, E2E, hướng dẫn sử dụng. (Đơn giá mặc định của hộp thoại lập tay không phụ thuộc Q1 nên làm ở PR riêng.)

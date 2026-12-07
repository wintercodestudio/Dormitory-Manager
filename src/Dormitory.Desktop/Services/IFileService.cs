using System.Threading.Tasks;

namespace Dormitory.Desktop.Services;

/// <summary>
/// Giao diện dịch vụ lưu tệp và tương tác với File Dialog của hệ thống
/// </summary>
public interface IFileService
{
    /// <summary>
    /// Hiển thị hộp thoại lưu tệp và ghi dữ liệu nhị phân vào tệp được chọn
    /// </summary>
    /// <param name="defaultFileName">Tên tệp gợi ý ban đầu (chưa gắn timestamp hay extension)</param>
    /// <param name="extension">Phần mở rộng tệp (ví dụ: xlsx)</param>
    /// <param name="fileTypeFilter">Nhãn hiển thị bộ lọc tệp (ví dụ: Excel Files)</param>
    /// <param name="content">Nội dung byte cần lưu</param>
    /// <returns>True nếu lưu tệp thành công, False nếu người dùng hủy thao tác</returns>
    Task<bool> SaveFileAsync(string defaultFileName, string extension, string fileTypeFilter, byte[] content);

    /// <summary>
    /// Hiển thị hộp thoại chọn tệp để mở và đọc dữ liệu nhị phân của tệp được chọn
    /// </summary>
    /// <param name="title">Tiêu đề hộp thoại mở tệp</param>
    /// <param name="extensions">Danh sách phần mở rộng hợp lệ (ví dụ: new[] { "bak", "db" })</param>
    /// <returns>Mảng byte nội dung tệp nếu chọn thành công, null nếu người dùng hủy</returns>
    Task<byte[]?> OpenFileAsync(string title, string[] extensions);

    /// <summary>
    /// Hiển thị hộp thoại chọn tệp và trả về cả tên tệp lẫn nội dung (dùng khi cần kiểm tra đuôi tệp, ví dụ nhập Excel)
    /// </summary>
    /// <param name="title">Tiêu đề hộp thoại mở tệp</param>
    /// <param name="fileTypeLabel">Nhãn bộ lọc loại tệp (ví dụ: Tệp Excel)</param>
    /// <param name="extensions">Danh sách phần mở rộng hợp lệ (ví dụ: new[] { "xlsx" })</param>
    /// <returns>Tên tệp và nội dung nếu chọn thành công, null nếu người dùng hủy</returns>
    Task<OpenedFile?> OpenFileWithNameAsync(string title, string fileTypeLabel, string[] extensions);
}

/// <summary>
/// Tệp người dùng đã chọn: tên tệp (không kèm thư mục) và nội dung
/// </summary>
/// <param name="FileName">Tên tệp, ví dụ KTX_ChiSo_T11_2026.xlsx</param>
/// <param name="Content">Nội dung nhị phân của tệp</param>
public record OpenedFile(string FileName, byte[] Content);

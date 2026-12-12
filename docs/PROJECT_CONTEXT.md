# Ngữ cảnh dự án: Unity TextAsset Translator

## App dùng để làm gì?

Đây là công cụ dòng lệnh viết bằng .NET 10 để dịch nội dung XML nằm trong trường `m_Script` của các file Unity TextAsset dạng JSON mà người dùng có quyền chỉnh sửa. Công cụ đọc một thư mục đầu vào, giải mã dữ liệu theo cấu hình crypto do người dùng cung cấp, chọn các entry XML cần dịch, rồi ghi kết quả sang thư mục đầu ra riêng. File nguồn không bị sửa.

App hỗ trợ dịch bằng mock cục bộ hoặc các provider Google Cloud Translation, Gemini, DeepL và Copilot CLI. Với provider từ xa, app thông báo dữ liệu nào sẽ được gửi và yêu cầu xác nhận theo luồng CLI. App không tự tải game, không dò tìm file bên ngoài thư mục được chỉ định, và không tự suy đoán khóa/mode mã hóa.

## Luồng xử lý chính

1. Quét file `.json` trong thư mục input và đọc tên sheet từ `m_Name`.
2. Giải mã `m_Script` bằng cấu hình người dùng; mặc định chọn các node `//entry` trong XML.
3. Bảo vệ placeholder, markup, entity và các đoạn điều khiển khi dịch; chỉ nội dung phù hợp được gửi tới provider.
4. Kiểm tra XML/identity, mã hóa lại, giải mã thử đầu ra rồi mới xuất bản file vào output riêng.

Có thể dùng `--list-only` để xem tên sheet mà không giải mã, hoặc `--dry-run` để kiểm tra/đếm mà không gọi provider và không tạo output. `--sheet` chọn chính xác một `m_Name`; `--sheet-filter 'EN_*'` lọc các tên sheet theo mẫu (không phân biệt hoa thường). Dịch nhiều sheet cần chỉ định `--all-sheets`.

## Cập nhật bản dịch từ phiên bản cũ

Chế độ `--update-from-source <thư-mục-nguồn-cũ>` kết hợp `--update-from-translated <thư-mục-bản-dịch-cũ>` để đưa bản dịch cũ sang nguồn mới:

- Ghép sheet theo `m_Name` (không phân biệt hoa thường), entry theo `entry/@name` (so sánh chính xác).
- Chỉ tái sử dụng bản dịch khi nội dung XML bên trong entry của nguồn cũ và nguồn mới giống hệt; placeholder/markup/control được kiểm tra trước khi nhận bản dịch cũ.
- Entry mới, thay đổi, thiếu bản dịch cũ hoặc có protected content không khớp sẽ đi qua quy trình dịch thông thường.
- Entry đã bị xóa khỏi nguồn mới không được xuất ra. Báo cáo có số lượng `reused` và `removed` riêng.
- Các thư mục nguồn mới, nguồn cũ, bản dịch cũ và output cần tách biệt/không chồng lấn. `--dry-run` xem trước các số đếm mà không gọi provider.

## Các giới hạn và lưu ý

- App chỉ xử lý cấu trúc theo selector XML được cấu hình; mặc định là `//entry`, không tự hiểu schema riêng của game.
- Cấu hình codec hiện hỗ trợ AES/Rijndael tương thích AES với block 128-bit, ECB, PKCS7 và UTF-8. Người dùng phải tự cung cấp cấu hình/khóa hợp lệ.
- Entry được chọn cần identity rõ ràng; chế độ update từ chối tên entry thiếu hoặc trùng để tránh ghép nhầm.
- Output phải ở thư mục riêng. File đầu ra được kiểm tra XML, số lượng entry và identity có thứ tự trước khi công bố.
- Cache bản dịch nằm trong output tại `.translation-cache.json` và có thể chứa văn bản đã dịch.

## Vị trí mã chính

- `src/UnityTextAssetTranslator/Program.cs`: CLI, khởi tạo provider và in báo cáo/help.
- `src/UnityTextAssetTranslator/Cli/`: phân tích tham số và `RunOptions`.
- `src/UnityTextAssetTranslator/Processing/TranslationRunner.cs`: luồng chạy, update, consent, cache và ghi output.
- `src/UnityTextAssetTranslator/Processing/TranslationUpdatePlanner.cs`: so khớp nguồn cũ/mới và quyết định tái sử dụng.
- `src/UnityTextAssetTranslator/Processing/OutputValidator.cs`: kiểm tra đầu ra và round-trip.
- `src/UnityTextAssetTranslator/Xml/`: chọn entry và bảo vệ/khôi phục nội dung XML.
- `tests/UnityTextAssetTranslator.Tests/`: kiểm thử đơn vị và tích hợp tổng hợp.
- `README.md`: yêu cầu, cấu hình, lệnh sử dụng, provider và khôi phục output.

## Bắt đầu tìm hiểu

Đọc README để xem hướng dẫn và lệnh đầy đủ. Thử `--list-only`, sau đó `--dry-run` trên một sheet trước khi dịch thật. Với cập nhật bản dịch, bắt đầu bằng một sheet và kiểm tra report trước khi chạy nhiều sheet.

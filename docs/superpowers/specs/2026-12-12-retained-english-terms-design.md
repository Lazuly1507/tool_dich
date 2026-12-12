# Thiết kế: Giữ thuật ngữ tiếng Anh còn nguyên trong bản Việt

## Mục đích

Giữ nhất quán các từ và thuật ngữ tiếng Anh trong ngữ cảnh game mà bản Việt tham khảo `1.0.30-dich` để nguyên, kể cả từ thông thường như `shell`, `needle`, `gate`, tên riêng, dạng viết thường hoặc số nhiều. Quy tắc dùng chung cho mọi translation provider để tránh mỗi provider xử lý khác nhau.

## Mục tiêu

- Tự rút các từ tiếng Anh còn nguyên bằng cách đối chiếu nguồn Anh và bản Việt tham khảo theo `m_Name`, rồi theo entry `name`.
- So khớp không phân biệt hoa/thường; nhận dạng từ theo ranh giới từ và hỗ trợ dạng số nhiều tiếng Anh thông dụng.
- Bảo vệ cụm từ khớp trong nội dung nguồn bằng token trước khi gọi provider, sau đó khôi phục nguyên văn theo cách viết của nguồn.
- Dùng chung cơ chế bảo vệ hiện có trước mọi provider, gồm Google Cloud Translation, Gemini, DeepL, Copilot CLI và mock.
- Không gọi API để phân tích hoặc xây danh sách thuật ngữ.

## Không thuộc phạm vi

- Không tự đánh giá bản dịch đúng/sai hoặc suy luận mọi quy tắc xưng hô.
- Không tự dịch lại hoặc ghép toàn bộ bản dịch cũ vào nguồn mới.
- Không giới hạn ứng viên ở tên riêng hay thuật ngữ viết hoa; từ thường còn nguyên trong bản dịch tham khảo cũng được xem là ứng viên.
- Không gửi nội dung nguồn/dịch tham khảo ra ngoài dịch vụ.

## Các phương án

1. **Danh sách được người dùng duyệt:** tạo glossary có thể chỉnh sửa rồi bảo vệ đúng các mục trong đó. Chính xác và kiểm soát tốt hơn, nhưng cần người dùng rà thuật ngữ trước.
2. **Tự động giữ mọi từ còn nguyên theo cặp entry:** ghép nguồn Anh và bản Việt tham khảo theo `m_Name`/`name`, lấy từ tiếng Anh xuất hiện trong cả hai, rồi bảo vệ chúng. Cần ít thao tác hơn và đúng với lựa chọn hiện tại, nhưng có thể giữ nhầm từ thông thường.

Chọn phương án 2 theo yêu cầu của người dùng. Không lọc bỏ từ thường bằng một danh sách ẩn; nếu một từ tiếng Anh còn nguyên ở entry tương ứng, nó là ứng viên giữ nguyên dù đó là tên riêng, thuật ngữ game hay từ thường được dùng theo nghĩa trong game.

## Thiết kế

Thêm `--reference-source <folder>` và `--reference-translated <folder>` theo cặp, cùng tùy chọn `--reference-crypto-config <file>`; nếu thiếu cấu hình riêng thì dùng `--crypto-config`. Ghép file tham chiếu theo giá trị `m_Name` không phân biệt hoa/thường, không theo tên file hay hậu tố asset. Ghép entry theo `name` chính xác. Chỉ cặp entry có mặt duy nhất ở cả hai bộ mới đóng góp từ khóa.

Từ mỗi cặp, lấy các từ tiếng Anh trong nguồn tham chiếu xuất hiện như từ nguyên vẹn trong text tiếng Việt tham chiếu. Bao gồm cả từ thường được dùng theo nghĩa game, không chỉ proper noun. Chuẩn hóa để gom dạng số ít/số nhiều thông dụng và đối sánh không phân biệt hoa/thường. Ở pipeline dịch, bảo vệ các mục này cùng placeholder/markup hiện có bằng token opaque trước khi coordinator gọi provider; khôi phục nguyên văn từ nguồn sau khi nhận kết quả. Từ đã phát hiện ở một entry có thể được giữ trong các entry khác vì danh sách là glossary dùng chung.

Các thư mục tham chiếu chỉ được đọc cục bộ. Thiếu file hoặc entry tương ứng thì bỏ qua cặp thiếu và báo tổng số cặp không ghép được; không suy đoán theo vị trí. Trùng `m_Name`, trùng `name`, hoặc dữ liệu không giải mã/parse được khiến thao tác thất bại trước khi gọi provider vì glossary khi đó không đáng tin cậy. Dry-run không gọi provider và có thể báo số lượng term được suy ra, nhưng không in text game hay nội dung từ khóa ra log. README giải thích rằng mọi từ tiếng Anh còn nguyên trong bản tham khảo có thể trở thành mục giữ nguyên; nếu người dùng muốn loại một mục cụ thể, cách cấu hình ngoại lệ được để người triển khai khảo sát và chốt tối giản.

## Quyết định còn để người triển khai

- Tái sử dụng cấu trúc scanner, decoder, parser và cơ chế token bảo vệ hiện có.
- Giữ nguyên nội dung tham chiếu; không tạo plaintext hay glossary cạnh file đầu vào.
- Báo lỗi/đếm dữ liệu ghép bất thường mà không in nội dung game hoặc secrets.

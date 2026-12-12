# Kế hoạch triển khai giữ từ tiếng Anh còn nguyên

> **Dành cho tác nhân:** BẮT BUỘC dùng kỹ năng `executing-plans` để triển khai theo từng task. Các bước dùng cú pháp checkbox `- [ ]` để theo dõi.

**Mục tiêu:** Tự phát hiện từ tiếng Anh được giữ trong bản dịch tham khảo rồi bảo vệ các từ đó khỏi bị dịch lại, dùng chung cho mọi provider.

**Kiến trúc:** CLI nhận hai bộ tham chiếu đã mã hóa, giải mã/ghép cục bộ theo `m_Name` và `entry/@name`, rồi lập glossary từ các từ tiếng Anh còn nguyên trong bản Việt tương ứng. Glossary được đưa vào bước bảo vệ nội dung hiện có để thay bằng token trước coordinator và khôi phục lại sau provider.

**Công nghệ:** .NET 10, C#, xUnit, `System.Text.Json`, XML/XPath và pipeline token bảo vệ hiện có.

**Thiết kế:** `docs/superpowers/specs/2026-12-12-retained-english-terms-design.md`

## Ràng buộc chung

- Từ nguồn và bản dịch tham khảo chỉ được đọc cục bộ; không gửi chúng tới provider và không ghi lại plaintext.
- Ghép file theo `m_Name` không phân biệt hoa/thường; ghép entry bằng `name` chính xác.
- Mọi từ tiếng Anh còn nguyên trong text tiếng Việt của entry tương ứng đều là ứng viên, kể cả từ thường mang nghĩa game.
- Nhận dạng không phân biệt hoa/thường và hỗ trợ dạng số nhiều thông dụng; khôi phục cách viết gốc từ nội dung đầu vào.
- Lỗi thiếu cặp file/entry được đếm/báo cáo; định danh trùng hoặc lỗi giải mã/parse làm dừng trước khi gọi provider.
- Glossary phải áp dụng ở pipeline chung cho Google Cloud Translation, Gemini, DeepL, Copilot CLI và mock.

## Các trường hợp cần kiểm tra kỹ

- Từ được giữ ở dạng thường và số nhiều (`pinmaster`, `pinmasters`) phải được nhận ra dù chữ hoa/thường khác nhau.
- Từ tiếng Anh còn nguyên chỉ trong cùng cặp entry mới được thêm vào glossary; không suy ra từ một entry không khớp.
- Token thuật ngữ không được làm hỏng placeholder, markup, entities, CDATA hay khoảng trắng/control hiện được bảo vệ.
- Entry thiếu hoặc file thiếu phải được bỏ qua có đếm; định danh trùng và payload sai phải chặn mọi provider call.
- Cache phải phân biệt nội dung đã bảo vệ bởi glossary với nội dung trước đó để không trả kết quả cũ không theo quy tắc mới.

---

### Task 1: Thêm tùy chọn CLI và mô hình cấu hình tham chiếu

**File:**
- Sửa: `src/UnityTextAssetTranslator/Cli/RunOptions.cs`
- Sửa: `src/UnityTextAssetTranslator/Cli/CommandLineParser.cs`
- Test: `tests/UnityTextAssetTranslator.Tests/Cli/CommandLineParserTests.cs`

**Giao diện:**
- Thêm `ReferenceSourceDirectory`, `ReferenceTranslatedDirectory`, `ReferenceCryptoConfigPath` vào `RunOptions`.
- `--reference-source` và `--reference-translated` phải xuất hiện cùng nhau; `--reference-crypto-config` chỉ hợp lệ khi có cả hai.
- Cho phép các tùy chọn ở chế độ dịch và `--dry-run`, không cho phép ở `--list-only`.

- [ ] **Bước 1: Viết test parser** cho cặp tùy chọn hợp lệ ở chế độ dịch/dry-run, thiếu một thư mục, crypto config tham chiếu đứng riêng và dùng nhầm trong list-only.
- [ ] **Bước 2: Chạy test parser mục tiêu** bằng `dotnet test tests\UnityTextAssetTranslator.Tests\UnityTextAssetTranslator.Tests.csproj --configuration Release --filter "FullyQualifiedName~CommandLineParserTests"` và xác nhận test mới thất bại.
- [ ] **Bước 3: Thêm các giá trị cấu hình và kiểm tra ràng buộc tùy chọn** trong `RunOptions` và `CommandLineParser`.
- [ ] **Bước 4: Chạy lại test parser mục tiêu** và xác nhận thành công.

### Task 2: Trích glossary từ hai bộ tham chiếu

**File:**
- Tạo: `src/UnityTextAssetTranslator/Translation/RetainedTermGlossary.cs`
- Sửa: `src/UnityTextAssetTranslator/Input/TextAssetJsonDocument.cs` (chỉ nếu cần đọc `m_Name`/script qua API hiện có)
- Test: `tests/UnityTextAssetTranslator.Tests/Translation/RetainedTermGlossaryTests.cs`

**Giao diện:**
- Tạo `RetainedTermGlossary.Create(IReadOnlyCollection<ReferenceSheet> sourceSheets, IReadOnlyCollection<ReferenceSheet> translatedSheets) -> GlossaryBuildResult`.
- `GlossaryBuildResult` chứa tập term chuẩn hóa, số file/entry được ghép, và số file/entry bị thiếu; không chứa nội dung game trong thông báo.
- `ReferenceSheet` chứa `string Name` và `XDocument Document`; glossary không truy cập filesystem hay provider.

- [ ] **Bước 1: Viết test thuần bộ nhớ** cho ghép sheet bằng `m_Name` không phân biệt hoa/thường, ghép entry bằng `name` chính xác, và trích `Pinmaster/pinmaster/pinmasters` cùng từ thường còn nguyên như `shell` từ đúng cặp entry.
- [ ] **Bước 2: Viết test lỗi ghép** cho trùng `m_Name`, trùng/mất `name`, entry không có counterpart, và bảo đảm không đưa text/term vào thông báo lỗi.
- [ ] **Bước 3: Chạy test glossary mới** bằng `dotnet test tests\UnityTextAssetTranslator.Tests\UnityTextAssetTranslator.Tests.csproj --configuration Release --filter "FullyQualifiedName~RetainedTermGlossaryTests"` và xác nhận chúng thất bại.
- [ ] **Bước 4: Cài đặt `RetainedTermGlossary.Create`**: bỏ tag/markup trước khi quét từ; trích từ tiếng Anh trong nguồn có cùng dạng từ hoặc dạng số nhiều thông dụng xuất hiện như từ nguyên vẹn trong bản Việt; chuẩn hóa không phân biệt hoa/thường và quy về khóa số ít thông dụng để áp dụng glossary toàn cục.
- [ ] **Bước 5: Chạy lại test glossary** và xác nhận thành công.

### Task 3: Bảo vệ term trong pipeline dùng chung

**File:**
- Sửa: `src/UnityTextAssetTranslator/Xml/ProtectedContent.cs`
- Sửa: `src/UnityTextAssetTranslator/Processing/TranslationRunner.cs`
- Test: `tests/UnityTextAssetTranslator.Tests/Xml/XmlEntryProcessorTests.cs`
- Test: `tests/UnityTextAssetTranslator.Tests/Processing/TranslationRunnerTests.cs`

**Giao diện:**
- Bổ sung overload `ProtectedContent.Prepare(XElement entry, IReadOnlyCollection<string> retainedTerms) -> ProtectedTranslation`.
- Giữ overload hiện tại để bảo toàn hành vi khi không truyền glossary.
- `TranslationRunner` nạp glossary trước consent/provider; nội dung được bảo vệ đi qua cùng `TranslationCoordinator` với mọi provider.

- [ ] **Bước 1: Viết test bảo vệ term** cho khớp giữa hoa/thường và số ít/số nhiều; xác nhận `Restore` trả về chính xác cách viết nguồn và term không bị dịch.
- [ ] **Bước 2: Viết test hồi quy** chứng minh placeholders, markup/entity, CDATA và điều khiển vẫn được bảo vệ khi glossary rỗng hoặc có term trùng lặp.
- [ ] **Bước 3: Chạy test XML mục tiêu** bằng `dotnet test tests\UnityTextAssetTranslator.Tests\UnityTextAssetTranslator.Tests.csproj --configuration Release --filter "FullyQualifiedName~XmlEntryProcessorTests"` và xác nhận test mới thất bại.
- [ ] **Bước 4: Cài overload `ProtectedContent.Prepare`** để thay term khớp bằng token opaque trong cùng lượt quét với các token hiện có, giữ nguyên substring nguồn khi restore.
- [ ] **Bước 5: Chạy lại test XML mục tiêu** và xác nhận thành công.

### Task 4: Nạp tham chiếu an toàn, chạy dry-run và tài liệu hóa

**File:**
- Sửa: `src/UnityTextAssetTranslator/Processing/TranslationRunner.cs`
- Sửa: `src/UnityTextAssetTranslator/Processing/RunReport.cs`
- Sửa: `src/UnityTextAssetTranslator/Program.cs`
- Sửa: `README.md`
- Test: `tests/UnityTextAssetTranslator.Tests/Processing/TranslationRunnerTests.cs`

**Giao diện:**
- Runner dùng `RetainedTermGlossary.Create` từ Task 2 và overload `ProtectedContent.Prepare` từ Task 3.
- Báo cáo thêm số cặp tham chiếu được ghép, cặp bị thiếu và số term được phát hiện; không in từ khóa, text hay secrets.

- [ ] **Bước 1: Viết test runner** cho dry-run tạo glossary mà không gọi provider; provider mock nhận text có token thay cho term; output khôi phục đúng term; file/entry thiếu được đếm; trùng định danh và payload sai khiến provider không được gọi; input tham chiếu không bị sửa.
- [ ] **Bước 2: Viết test đường dẫn** xác nhận output không nằm trong/bao quanh input hoặc hai thư mục tham chiếu.
- [ ] **Bước 3: Chạy test runner mục tiêu** bằng `dotnet test tests\UnityTextAssetTranslator.Tests\UnityTextAssetTranslator.Tests.csproj --configuration Release --filter "FullyQualifiedName~TranslationRunnerTests"` và xác nhận test mới thất bại.
- [ ] **Bước 4: Thêm bước nạp hai thư mục tham chiếu** bằng scanner/parser/decoder hiện có; dùng crypto config riêng nếu có, nếu không dùng cấu hình hiện tại; chặn lỗi trùng hoặc decode/parse trước consent và provider; tích hợp glossary vào dry-run và dịch.
- [ ] **Bước 5: Thêm số liệu glossary/cặp ghép vào báo cáo tổng** mà không in nội dung game hoặc term.
- [ ] **Bước 6: Cập nhật trợ giúp CLI và README** với ví dụ một sheet, lưu ý mọi từ tiếng Anh còn nguyên trong bản tham khảo (kể cả từ thường) có thể được giữ ở mọi provider, cùng giới hạn nhận dạng số nhiều.
- [ ] **Bước 7: Chạy lại test runner mục tiêu**, sau đó chạy `dotnet test UnityTextAssetTranslator.slnx --configuration Release`; xác nhận toàn bộ test thành công và không có provider thật nào được gọi.

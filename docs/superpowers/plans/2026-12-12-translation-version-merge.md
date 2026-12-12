# Kế hoạch triển khai ghép bản dịch phiên bản

> **Dành cho tác nhân:** BẮT BUỘC dùng kỹ năng `executing-plans` để triển khai theo từng task. Các bước dùng cú pháp checkbox `- [ ]` để theo dõi.

**Mục tiêu:** Tái sử dụng bản dịch an toàn từ phiên bản cũ bằng cách ghép file và entry XML, đồng thời dịch nội dung mới hoặc đã thay đổi.

**Kiến trúc:** Bổ sung đầu vào nguồn cũ và bản dịch cũ vào runner hiện có. Một bộ xử lý ghép riêng ghép entry bằng `entry/@name`, so sánh nội dung nguồn đã chuẩn hóa để bảo vệ placeholder/markup, rồi áp dụng bản dịch có thể tái sử dụng lên bản sao XML của nguồn mới; coordinator hiện tại xử lý phần còn lại.

**Công nghệ:** .NET 10, C#, xUnit và các thành phần XML/crypto/provider hiện có.

**Thiết kế:** `docs/superpowers/specs/2026-12-12-translation-version-merge-design.md`

## Ràng buộc chung

- Ba thư mục đầu vào chỉ đọc, tách biệt nhau từng đôi một và tách biệt với thư mục output.
- Chỉ tái sử dụng bản dịch khi nguồn cũ trùng nội dung với nguồn mới và nội dung được bảo vệ hợp lệ với entry mới.
- Thiếu hoặc trùng `entry/@name` không rỗng, hoặc tên file không thể ghép duy nhất, thì dừng sheet; tuyệt đối không ghép theo thứ tự dòng.
- Mặc định chỉ chạy một sheet; phải truyền `--all-sheets` mới chạy nhiều sheet.
- Chỉ dùng dữ liệu tổng hợp và mock provider trong test; không gọi dịch vụ dịch bên ngoài.
- Cấu hình crypto của hai thư mục phiên bản cũ dùng chung; nếu không truyền cấu hình riêng thì dùng cấu hình crypto hiện tại.

## Các trường hợp cần kiểm tra kỹ

- Cùng `name` nhưng nội dung nguồn đã đổi thì phải gọi provider, không tái sử dụng bản dịch cũ.
- Entry đổi thứ tự nhưng giữ `name` phải nhận đúng bản dịch và giữ nguyên thứ tự của nguồn mới.
- `name` thiếu hoặc trùng phải làm sheet thất bại, không ghép theo vị trí.
- Placeholder hoặc markup thay đổi phải khiến bản dịch cũ không được tái sử dụng và nội dung nguồn mới được chuyển cho provider.
- Thiếu file hoặc entry tương ứng ở phiên bản cũ thì phải dịch entry hiện tại; basename trùng gây mơ hồ thì phải dừng.

---

### Task 1: Bổ sung tùy chọn CLI cho ghép phiên bản

**File:**
- Sửa: `src/UnityTextAssetTranslator/Cli/RunOptions.cs`
- Sửa: `src/UnityTextAssetTranslator/Cli/CommandLineParser.cs`
- Test: `tests/UnityTextAssetTranslator.Tests/Cli/CommandLineParserTests.cs`

**Giao diện:**
- Thêm các giá trị tùy chọn `PreviousSourceDirectory`, `PreviousTranslatedDirectory` và `PreviousCryptoConfigPath` vào `RunOptions`.
- Hai thư mục phiên bản cũ phải được truyền cùng nhau. `PreviousCryptoConfigPath` chỉ hợp lệ khi có cả hai thư mục.
- Chấp nhận các tùy chọn ghép phiên bản ở chế độ dịch và dry-run, không chấp nhận ở chế độ list-only.

- [ ] **Bước 1: Viết test parser** cho tùy chọn đủ ba thư mục ở chế độ dịch và dry-run; từ chối khi thiếu một trong hai thư mục cũ, khi chỉ có cấu hình crypto cũ, và khi dùng ở chế độ list-only.
- [ ] **Bước 2: Chạy test parser mục tiêu** bằng `dotnet test tests\UnityTextAssetTranslator.Tests\UnityTextAssetTranslator.Tests.csproj --configuration Release --filter "FullyQualifiedName~CommandLineParserTests"` và xác nhận các test mới thất bại.
- [ ] **Bước 3: Thêm ba giá trị vào `RunOptions` và phân tích/kiểm tra `--previous-source`, `--previous-translated`, `--previous-crypto-config`** trong `CommandLineParser`.
- [ ] **Bước 4: Chạy lại test parser mục tiêu** và xác nhận chúng thành công.

### Task 2: Ghép entry XML an toàn

**File:**
- Tạo: `src/UnityTextAssetTranslator/Processing/VersionMergeProcessor.cs`
- Test: `tests/UnityTextAssetTranslator.Tests/Processing/VersionMergeProcessorTests.cs`

**Giao diện:**
- Tạo `VersionMergeProcessor.ApplyReusableTranslations(XDocument previousSourceXml, XDocument previousTranslatedXml, XDocument currentXml, string entryXPath) -> VersionMergeResult`.
- `VersionMergeResult` cung cấp `IReadOnlyList<XmlEntry> EntriesRemaining` và `int EntriesReused`. Phương thức áp dụng inner XML có thể tái sử dụng vào `currentXml`; `EntriesRemaining` chứa các entry hiện tại chưa được tái sử dụng, kể cả entry không có text cần dịch để runner tính là bỏ qua.
- Dùng `XmlEntryProcessor.Select`, `ProtectedContent.Prepare`, `ProtectedContent.Restore` và `XmlEntryProcessor.Apply` hiện có.

- [ ] **Bước 1: Viết test trọng tâm** cho nội dung không đổi được tái sử dụng theo `name` dù thứ tự thay đổi; nội dung mới/đã đổi được giữ lại để provider dịch; từ chối `name` thiếu/trùng; và từ chối bản dịch cũ khi placeholder hoặc markup của entry mới không tương thích.
- [ ] **Bước 2: Chạy test processor mới** bằng `dotnet test tests\UnityTextAssetTranslator.Tests\UnityTextAssetTranslator.Tests.csproj --configuration Release --filter "FullyQualifiedName~VersionMergeProcessorTests"` và xác nhận chúng thất bại.
- [ ] **Bước 3: Cài đặt `VersionMergeProcessor.ApplyReusableTranslations`** với `name` không rỗng, duy nhất, không namespace và so sánh chính xác nội dung nguồn đã chuẩn hóa; chỉ áp dụng bản dịch cũ nếu `ProtectedContent.Restore` thành công theo cấu trúc bảo vệ của entry hiện tại.
- [ ] **Bước 4: Chạy lại test processor** và xác nhận chúng thành công.

### Task 3: Tích hợp ghép ba thư mục vào runner

**File:**
- Sửa: `src/UnityTextAssetTranslator/Processing/TranslationRunner.cs`
- Sửa: `src/UnityTextAssetTranslator/Processing/RunReport.cs`
- Sửa: `src/UnityTextAssetTranslator/Processing/OutputValidator.cs`
- Sửa: `src/UnityTextAssetTranslator/Program.cs`
- Test: `tests/UnityTextAssetTranslator.Tests/Processing/TranslationRunnerTests.cs`
- Test: `tests/UnityTextAssetTranslator.Tests/Processing/OutputValidatorTests.cs`

**Giao diện:**
- Dùng `VersionMergeProcessor.ApplyReusableTranslations` từ Task 2.
- Thêm `EntriesReused` vào báo cáo từng file và báo cáo tổng. `EntriesEligible` là số entry còn cần provider dịch; `EntriesTranslated` là số entry provider đã dịch xong; số entry tái sử dụng và bỏ qua được báo riêng.

- [ ] **Bước 1: Viết test runner** chứng minh entry đã đổi và entry mới được gửi tới mock provider trong khi entry không đổi được tái sử dụng theo `name`. Đồng thời kiểm tra file cũ bị thiếu thì dịch bình thường; basename trùng gây thất bại an toàn; `name` thiếu/trùng làm sheet thất bại; dry-run báo số entry tái sử dụng mà không gọi provider; và bytes của cả ba bộ dữ liệu không thay đổi.
- [ ] **Bước 2: Viết test output validator** từ chối khi `name` hiện tại bị thay đổi, bị thiếu hoặc sai thứ tự.
- [ ] **Bước 3: Chạy test runner và validator mục tiêu** bằng `dotnet test tests\UnityTextAssetTranslator.Tests\UnityTextAssetTranslator.Tests.csproj --configuration Release --filter "FullyQualifiedName~TranslationRunnerTests|FullyQualifiedName~OutputValidatorTests"` và xác nhận các test mới thất bại.
- [ ] **Bước 4: Nạp và lập chỉ mục file cũ theo basename không phân biệt hoa/thường, từ chối ghép mơ hồ, giải mã bằng `--previous-crypto-config` hoặc cấu hình hiện tại, rồi tích hợp processor ghép** trước bước dịch và tính số liệu dry-run. Kiểm tra ba thư mục đầu vào tách biệt từng đôi một và tách biệt với output.
- [ ] **Bước 5: Thêm số entry tái sử dụng vào `FileRunResult`, `RunReport` và `Program.PrintReport`; kiểm tra thứ tự `name` hiện tại trong `OutputValidator`.**
- [ ] **Bước 6: Chạy lại test runner và validator mục tiêu** và xác nhận chúng thành công.

### Task 4: Tài liệu hóa cách dịch nối phiên bản và chạy toàn bộ test

**File:**
- Sửa: `README.md`
- Sửa: `src/UnityTextAssetTranslator/Program.cs`

- [ ] **Bước 1: Thêm ví dụ CLI cho một sheet với ba thư mục** và giải thích cách ghép basename/name, xử lý nội dung đã đổi, `name` thiếu/trùng, cấu hình crypto, quyền riêng tư và khôi phục.
- [ ] **Bước 2: Cập nhật trợ giúp CLI** với ba tùy chọn phiên bản cũ và nói rõ chỉ các entry không thể tái sử dụng an toàn mới có thể được gửi tới provider đã cấu hình.
- [ ] **Bước 3: Chạy `dotnet test UnityTextAssetTranslator.slnx --configuration Release`** và xác nhận toàn bộ test thành công, không gọi provider bên ngoài.

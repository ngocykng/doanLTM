# EnglishFlashcard3D (C# WPF)

Ứng dụng desktop WPF học từ vựng Anh–Việt, kết nối với server TCP standalone tại địa chỉ/cổng cấu hình trong `appsettings.json`.

## F2 — Quản lý chủ đề

Đăng nhập bằng tài khoản **student** để:

- Tạo chủ đề TCP với tên tối đa 80 ký tự và chọn trình độ CEFR từ A1 đến C2.
- Tạo chủ đề sinh 15 flashcard và sinh thêm 15 từ bằng AI; client WPF gửi yêu cầu qua TCP, server gọi Gemini hoặc Groq HTTPS khi tạo nội dung.
- Xem danh sách chủ đề cùng trình độ và số lượng thẻ; mở chủ đề để học.
- Xóa chủ đề sau khi xác nhận; các thẻ thuộc chủ đề đó cũng bị xóa.

Khởi động server TCP độc lập trước khi đăng nhập hoặc quản lý chủ đề. Các phân hệ khác chưa được chuyển đổi sẽ báo chưa hỗ trợ TCP.

## Tính năng đã chuyển
- Hiển thị flashcard (mặt trước/mặt sau)
- Lật thẻ bằng nút hoặc phím `Space`
- Điều hướng thẻ bằng `←` `→`
- Phát âm từ bằng TTS (phím `P`)
- Đánh dấu đã thuộc (phím `M`)
- Dữ liệu mẫu từ `Assets/Data/default_cards.json`

## Chạy ứng dụng

Chạy từ thư mục gốc repository. Mở một terminal để chạy server TCP:

```bash
dotnet run --project BilingualVocabApi/BilingualVocabApi.csproj
```

Sau đó, mở terminal thứ hai để chạy ứng dụng desktop:

```bash
dotnet run --project EnglishFlashcard3D/EnglishFlashcard3D.csproj
```

## Build
```bash
dotnet build EnglishFlashcard3D/EnglishFlashcard3D.csproj
```

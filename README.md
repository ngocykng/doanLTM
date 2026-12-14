# LTM – Ứng dụng học từ vựng tiếng Anh

Project gồm hai thành phần C#:

- **Server (project hiện mang tên BilingualVocabApi)**: server TCP standalone, lưu dữ liệu mặc định trong `BilingualVocabApi/vocab_database.json`.
- **EnglishFlashcard3D**: ứng dụng desktop WPF học từ vựng bằng flashcard, giao tiếp với server qua TCP.

## Chức năng tài khoản

Server TCP hỗ trợ đăng nhập và đăng ký tài khoản sinh viên bằng các gói lệnh `auth.login` và `auth.register`. Trong ứng dụng desktop, chọn **Đăng nhập** hoặc tạo tài khoản mới tại màn hình tài khoản; cần khởi động server TCP trước.

## Quản lý chủ đề

Đăng nhập bằng tài khoản **student** để:

- Tạo chủ đề và sinh 15 flashcard tiếng Anh–Việt bằng AI theo cấp CEFR A1–C2.
- Tải lại danh sách chủ đề, xem cấp độ và số thẻ, rồi mở chủ đề để học bằng flashcard.
- Sinh thêm 15 từ mới bằng AI cho chủ đề đang chọn; các từ hiện có sẽ bị loại trừ.
- Xóa chủ đề sau khi xác nhận; các flashcard thuộc chủ đề đó cũng bị xóa.

Tên chủ đề không được trùng trong cùng tài khoản (không phân biệt chữ hoa/thường).

## Yêu cầu

- Windows 10/11.
- Git.
- .NET SDK 10 để chạy server TCP.
- .NET SDK 8 để chạy ứng dụng WPF.

## Clone project

Mở PowerShell hoặc Terminal:

```powershell
git clone https://github.com/ngocykng/doanLTM.git
cd doanLTM
```

## Chạy project

Backend chạy TCP standalone, độc lập với ứng dụng WPF. Trong Visual Studio, chọn project server `BilingualVocabApi`, chọn profile `tcp` trên thanh công cụ rồi bấm Start (không mở trình duyệt). Có thể chạy tương đương từ thư mục gốc bằng:

```powershell
dotnet run --project BilingualVocabApi/BilingualVocabApi.csproj
```

Server mặc định bind `0.0.0.0:5050`; có thể đổi `TcpServerHost`/`TcpServerPort` trong `BilingualVocabApi/appsettings.json`. Gói tin client-server là JSON UTF-8 có tiền tố độ dài 4 byte big-endian (tối đa 1 MiB), gồm `operation`, `token` và `payload`. TCP hỗ trợ giám sát, đăng nhập/đăng ký, quản lý flashcard và sinh đề/flashcard. Khi cần sinh nội dung, server gọi Gemini qua HTTPS và tự chuyển sang Groq khi Gemini quá tải/lỗi tạm thời; WPF không gọi AI provider trực tiếp. Cấu hình `GEMINI_API_KEY`/`GEMINI_MODEL` và `GROQ_API_KEY`/`GROQ_MODEL` trong `.env` trên máy server rồi khởi động lại server. Có thể chỉ cấu hình Groq để dùng riêng provider này. Không commit hoặc chia sẻ khóa API. MySQL vẫn cần cấu hình trong `.env` (chỉ dùng JSON trong môi trường kiểm thử với `DISABLE_MYSQL=true`). TCP không mã hóa dữ liệu, nên chỉ thử trên mạng tin cậy.

### Chạy ứng dụng desktop

Khởi động server TCP ở terminal riêng bằng lệnh trên, sau đó chạy client từ thư mục gốc:

```powershell
dotnet run --project EnglishFlashcard3D/EnglishFlashcard3D.csproj
```

WPF không tự khởi động hoặc dừng server. Client TCP mặc định kết nối `127.0.0.1:5050`. Để kết nối từ máy khác, đặt `TcpServerHost` của server thành `0.0.0.0`, đặt `TcpServerHost` trong `EnglishFlashcard3D/appsettings.json` thành IPv4 LAN của máy server, rồi cho phép cổng TCP 5050 qua firewall. Các phân hệ chưa được migrate sẽ báo chưa hỗ trợ TCP. Ứng dụng WPF chỉ chạy trên Windows.

Có thể mở solution `LTM.slnx` bằng Visual Studio 2022 có hỗ trợ .NET để chạy hoặc debug từng project. Giao tiếp giữa desktop và server sử dụng TCP socket; server không mở HTTP/HTTPS listener hay Web API. Riêng tác vụ AI, server chủ động gọi HTTPS tới Gemini hoặc Groq khi người dùng yêu cầu sinh nội dung.

### AI generation providers

Các yêu cầu sinh flashcard, bài tập và đề thi đi từ WPF tới server qua TCP. Server ưu tiên Gemini; nếu Gemini quá tải (HTTP 429/5xx), timeout hoặc không truy cập được, server tự thử lại bằng Groq. Cấu hình `GEMINI_API_KEY` và `GROQ_API_KEY` trong `.env` để bật dự phòng; model tùy chọn là `GEMINI_MODEL` và `GROQ_MODEL` (mặc định Groq: `openai/gpt-oss-120b`). Nếu không có Gemini key nhưng có Groq key, server dùng Groq trực tiếp. Khi giảng viên sinh đề cho một sinh viên, AI nhận toàn bộ chủ đề của sinh viên đó và tất cả flashcard gồm từ, nghĩa và ví dụ. Các khóa chỉ được đọc từ biến môi trường/`.env` cục bộ và không được ghi vào log hoặc source control.

## Làm việc nhóm bằng branch

Mỗi thành viên làm trên branch riêng. Không push trực tiếp lên `main`. Ví dụ tạo branch cho module đăng nhập:

```powershell
git switch main
git pull origin main
git switch -c feature/login
```

Thay `feature/login` bằng tên phù hợp, chẳng hạn `feature/flashcards` hoặc `feature/tcp-vocab`.

Sau khi sửa code, commit và push branch lần đầu:

```powershell
git add .
git commit -m "Add login module"
git push -u origin feature/login
```

Ở những lần sau trên cùng branch:

```powershell
git add .
git commit -m "Update login module"
git push
```

`git add .` thêm các thay đổi trong thư mục hiện tại. Trước khi commit, có thể xem các file sẽ được ghi nhận bằng `git status`.

## Cập nhật code khi thành viên khác đã push

### Trước khi bắt đầu một công việc mới

Cập nhật `main`, rồi tạo branch mới từ phiên bản mới nhất:

```powershell
git switch main
git pull origin main
git switch -c feature/ten-module
```

### Khi đang làm trên branch riêng

Commit công việc hiện tại trước, sau đó lấy thay đổi mới nhất từ `main` về branch của mình:

```powershell
git add .
git commit -m "Save current work"
git fetch origin
git rebase origin/main
```

Nếu Git báo conflict, mở các file được báo, sửa những đoạn có dấu `<<<<<<<`, `=======`, `>>>>>>>`, lưu lại, rồi chạy:

```powershell
git add .
git rebase --continue
git push
```

Nếu muốn hủy rebase để quay lại trạng thái trước đó:

```powershell
git rebase --abort
```

## Gộp code vào main

Sau khi push branch, thành viên mở repository trên GitHub và tạo **Pull Request**:

1. Chọn branch của mình làm nhánh nguồn (**compare**) và `main` làm nhánh đích (**base**).
2. Mô tả ngắn phần đã làm và kiểm tra danh sách file thay đổi.
3. Trưởng nhóm hoặc thành viên được giao review Pull Request.
4. Khi thống nhất, chọn **Merge pull request** để gộp vào `main`.

Sau khi merge, mọi người cập nhật bản chính trên máy bằng:

```powershell
git switch main
git pull origin main
```

Nếu chưa có quyền push, nhờ chủ repository thêm tài khoản GitHub của bạn vào **Settings → Collaborators**.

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

## Cấu trúc dự án

Repository gồm hai ứng dụng chạy độc lập, giao tiếp với nhau qua TCP socket:

```text
doanLTM/
├── BilingualVocabApi/                 # Server TCP standalone (.NET 10)
│   ├── Models/                        # Domain models và cấu trúc lưu trữ
│   ├── Services/
│   │   ├── TcpSocketServer.cs         # Lắng nghe TCP, xác thực và dispatch operations
│   │   ├── JsonDatabase.cs            # Nghiệp vụ dữ liệu và chọn storage
│   │   ├── MySqlPersistence.cs        # Kết nối MySQL/schema
│   │   ├── GeminiGenerationService.cs # Sinh flashcard/đề bằng Gemini, fallback Groq
│   │   └── TokenService.cs            # Token đăng nhập
│   ├── mysql_schema.sql               # Khởi tạo bảng MySQL
│   ├── appsettings.json               # Địa chỉ bind và cổng TCP
│   └── BilingualVocabApi.csproj
├── EnglishFlashcard3D/                # Ứng dụng desktop WPF (.NET 8, Windows)
│   ├── Models/                        # Models và DTO giao tiếp
│   ├── Services/                      # TCP client, âm thanh và học lặp lại
│   ├── ViewModels/                    # Trạng thái và logic giao diện
│   ├── Views/                         # Giao diện Student, Expert, Admin
│   ├── appsettings.json               # IP/cổng server TCP mà desktop kết nối
│   └── EnglishFlashcard3D.csproj
├── .env.example                       # Mẫu cấu hình; sao chép thành .env
├── LTM.slnx                           # Solution Visual Studio
└── README.md
```

Các thao tác desktop–server chỉ dùng TCP (JSON có tiền tố độ dài), không có HTTP API hay microservice. Server cần Internet chỉ khi gọi nhà cung cấp AI qua HTTPS. Dữ liệu production được lưu trong MySQL; chế độ JSON chỉ dành cho kiểm thử.

## Yêu cầu cài đặt

- Windows 10/11.
- Git.
- .NET SDK 8 và .NET SDK 10 (kiểm tra bằng `dotnet --list-sdks`). WPF cần Windows Desktop Runtime tương ứng để chạy ngoài môi trường SDK/Visual Studio.
- MySQL Server đang chạy; tài khoản cấu hình cần quyền tạo database/bảng. Schema được server khởi tạo tự động.
- Khóa Gemini và/hoặc Groq nếu cần chức năng sinh nội dung AI.

## Clone project

Mở PowerShell và clone nhánh chính:

```powershell
git clone --branch main https://github.com/ngocykng/doanLTM.git
Set-Location doanLTM
```

Nếu đã clone repository trước đó, cập nhật mã nguồn bằng `git switch main` rồi `git pull origin main`.

## Cấu hình server

Tạo file `.env` từ mẫu ở thư mục gốc repository:

```powershell
Copy-Item .env.example .env
```

Mở `.env`, điền thông tin MySQL thực tế (`DB_HOST`, `DB_PORT`, `DB_USER`, `DB_PASSWORD`, `DB_NAME`) và ít nhất một khóa AI (`GEMINI_API_KEY` hoặc `GROQ_API_KEY`). Có thể đặt `GEMINI_MODEL`/`GROQ_MODEL`; model Groq mặc định là `openai/gpt-oss-120b`. Không commit/chia sẻ `.env` hay khóa API.

Nếu chỉ muốn chạy thử không cần MySQL, đặt `DISABLE_MYSQL=true` trong `.env`; server sẽ dùng `BilingualVocabApi/vocab_database.json`. Đây là chế độ thử nghiệm cục bộ, không dùng thay cho database production.

## Chạy project

### 1. Khởi động server TCP

Đảm bảo MySQL đang chạy và `.env` đã cấu hình. Mở terminal thứ nhất tại thư mục gốc repository:

```powershell
dotnet run --project .\BilingualVocabApi\BilingualVocabApi.csproj
```

Server mặc định bind `0.0.0.0:5050`. Trong Visual Studio, mở `LTM.slnx`, chọn project `BilingualVocabApi` và profile `tcp` để chạy server (không mở trình duyệt).

### 2. Khởi động ứng dụng desktop

Giữ server đang chạy, mở terminal thứ hai tại thư mục gốc:

```powershell
dotnet run --project .\EnglishFlashcard3D\EnglishFlashcard3D.csproj
```

Client mặc định kết nối `127.0.0.1:5050`. Đăng nhập hoặc đăng ký tài khoản trong ứng dụng. WPF không tự khởi động/dừng server.

Để chạy từng project trong Visual Studio, mở `LTM.slnx`, chọn project cần chạy và bấm **Start**. Có thể build riêng bằng `dotnet build .\BilingualVocabApi\BilingualVocabApi.csproj` hoặc `dotnet build .\EnglishFlashcard3D\EnglishFlashcard3D.csproj`.

Gói tin client-server là JSON UTF-8 có tiền tố độ dài 4 byte big-endian (tối đa 1 MiB), gồm `operation`, `token` và `payload`. TCP hỗ trợ giám sát, đăng nhập/đăng ký, quản lý flashcard, bài tập và khảo thí. Server không mở HTTP/HTTPS listener hay Web API; riêng tác vụ AI, server chủ động gọi HTTPS tới Gemini hoặc Groq.

Để kết nối client từ máy khác, đặt `TcpServerHost` server thành `0.0.0.0`, đặt `TcpServerHost` trong `EnglishFlashcard3D\appsettings.json` thành IPv4 LAN của máy server, rồi cho phép cổng TCP 5050 qua firewall. TCP không mã hóa dữ liệu, nên chỉ kết nối qua mạng tin cậy.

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

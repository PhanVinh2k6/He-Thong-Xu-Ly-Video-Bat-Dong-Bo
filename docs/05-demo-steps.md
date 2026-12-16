# Hướng dẫn thực hiện và demo

## Cách A — Chạy toàn hệ thống bằng Docker (khuyến nghị)

### 1. Chuẩn bị

Cài Docker Desktop/Engine có Docker Compose v2. Mở terminal tại thư mục dự án và xác nhận:

```bash
docker --version
docker compose version
```

Nếu muốn build/test source trực tiếp trên máy, cài .NET SDK 10.0.403 và xác nhận:

```bash
dotnet --version
```

Kết quả SDK cần là `10.0.403`. File `global.json` của repo pin version này.

### 2. Lấy source và build/run

```bash
git clone https://github.com/PhanVinh2k6/He-Thong-Xu-Ly-Video-Bat-Dong-Bo.git
cd He-Thong-Xu-Ly-Video-Bat-Dong-Bo
docker compose up --build
```

Lần đầu Docker sẽ tải .NET 10 runtime/SDK, RabbitMQ và FFmpeg, sau đó build hai service. Đợi API healthy và RabbitMQ báo healthy:

```bash
docker compose ps
```

Swagger: <http://localhost:8080/swagger>. RabbitMQ dashboard: <http://localhost:15672> (`media` / `media-dev-password` mặc định demo).

### 3. Upload một video

Mở terminal thứ hai. Thay đường dẫn bằng video nhỏ của bạn (MP4/MOV/MKV/WEBM/AVI, tối đa 500 MB).

Linux/macOS:

```bash
curl -sS -F 'file=@./sample.mp4' http://localhost:8080/videos
```

Windows PowerShell:

```powershell
curl.exe -sS -F "file=@C:\Videos\sample.mp4" http://localhost:8080/videos
```

Copy trường `id` từ JSON response — đó là `VIDEO_ID`.

### 4. Tạo tác vụ

Chọn `metadata`, `thumbnail` hoặc `transcode`:

```bash
curl -sS -X POST 'http://localhost:8080/videos/VIDEO_ID/jobs' \
  -H 'Content-Type: application/json' \
  -d '{"taskType":"thumbnail"}'
```

Windows PowerShell:

```powershell
curl.exe -sS -X POST "http://localhost:8080/videos/VIDEO_ID/jobs" -H "Content-Type: application/json" -d '{"taskType":"thumbnail"}'
```

Response HTTP 202 trả `jobId`; job được đưa vào RabbitMQ và xử lý bất đồng bộ.

### 5. Xem trạng thái và kết quả

```bash
curl -sS 'http://localhost:8080/jobs/JOB_ID'
```

Poll endpoint đến khi `status` là `Completed` hoặc `Failed`. `metadata` trả JSON từ ffprobe; `thumbnail` trả `outputPath` JPG; `transcode` trả `outputPath` MP4. Đường dẫn output nội bộ nằm trong volume dùng chung `video_storage`, không phải URL tải xuống.

Các truy vấn khác:

```bash
curl -sS http://localhost:8080/videos
curl -sS http://localhost:8080/videos/VIDEO_ID
curl -sS http://localhost:8080/health
```

### 6. Xem log và dừng

```bash
docker compose logs -f api worker rabbitmq
```

Dừng container nhưng giữ database, file và RabbitMQ data:

```bash
docker compose down
```

`docker compose down -v` sẽ xóa tất cả named volumes (database/video/queue); chỉ dùng nếu chủ động muốn xóa dữ liệu demo.

## Cách B — Build/test source trực tiếp

Cài .NET SDK 10.0.403, FFmpeg/ffprobe, và RabbitMQ; tạo tài khoản broker local hoặc dùng `guest` trên localhost. Sau đó tại thư mục repo:

```bash
dotnet restore VideoProcessing.sln
dotnet build VideoProcessing.sln -c Release --no-restore
dotnet test VideoProcessing.sln -c Release --no-build
```

Integration test `VideoProcessorTests` gọi binary `ffmpeg` và `ffprobe` trực tiếp, nên cần cả hai trong `PATH`. Mở hai terminal để chạy API và Worker với cùng `ConnectionStrings__MediaDb`; bảo đảm path lưu video từ API cũng được Worker nhìn thấy. Tham khảo biến cấu hình ở phần “Chạy API/Worker ngoài Docker” trong README.

## Nếu gặp lỗi thường gặp

- `dotnet` chọn SDK khác: kiểm tra `dotnet --version`, cài SDK 10.0.403 và chạy lệnh tại folder chứa `global.json`.
- API không lên: xem `docker compose logs api`; kiểm tra port 8080 chưa bị ứng dụng khác dùng.
- RabbitMQ credentials lỗi: volume cũ giữ credential cũ. Dùng giá trị đã dùng khi volume được tạo; đừng xóa volume nếu cần giữ dữ liệu.
- Job chuyển `Failed`: xem `error` từ `GET /jobs/{id}` và `docker compose logs worker`; thử một video hợp lệ, codec được FFmpeg hỗ trợ.
- Output chưa có: chờ job `Completed`; output path là đường dẫn trong container/volume, không phải đường dẫn host trực tiếp.

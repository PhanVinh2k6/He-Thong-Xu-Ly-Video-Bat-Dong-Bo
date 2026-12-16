# Tuần 4 — API tối thiểu và kiểm thử luồng đầu cuối

Base URL khi chạy Compose: `http://localhost:8080`. OpenAPI UI: `/swagger`.

`taskType` hỗ trợ `metadata`, `thumbnail`, `transcode`; Worker dùng ffprobe/FFmpeg thực tế. Cài FFmpeg/ffprobe nếu chạy test suite trên host, hoặc chạy `docker compose up --build` để dùng FFmpeg trong worker container.

## Endpoint contract

| Method | Path | Input | Kết quả thành công |
|---|---|---|---|
| `POST` | `/videos` | `multipart/form-data`, field `file` | `201 Created`, trả `id`, tên, dung lượng và thời điểm upload |
| `POST` | `/videos/{id}/jobs` | JSON `{"taskType":"metadata"}` | `202 Accepted`, trả `jobId` và `Queued` |
| `GET` | `/videos` | — | `200 OK`, danh sách video và số job |
| `GET` | `/videos/{id}` | — | `200 OK`, chi tiết video và lịch sử job |
| `GET` | `/jobs/{id}` | — | `200 OK`, trạng thái/kết quả/lỗi job |
| `GET` | `/jobs/{id}/output` | — | `200 OK`, tải file sau khi job tạo file đã `Completed` |
| `GET` | `/health` | — | `200 OK` khi API sống |

## Smoke test thủ công

Khởi chạy hệ thống:

```bash
docker compose up --build
```

Trong terminal khác, upload một video hợp lệ:

```bash
curl -sS -F 'file=@sample.mp4' http://localhost:8080/videos
```

Lấy `id` từ JSON trả về rồi tạo job:

```bash
curl -sS -X POST 'http://localhost:8080/videos/VIDEO_ID/jobs' \
  -H 'Content-Type: application/json' \
  -d '{"taskType":"metadata"}'
```

Lấy `id` job trong response (HTTP 202), poll trạng thái:

```bash
curl -sS 'http://localhost:8080/jobs/JOB_ID'
```

Job ban đầu có thể là `Queued` hoặc `Processing`; kết thúc là `Completed` với `resultJson` hoặc `Failed` với `error`. Kiểm tra danh sách và chi tiết video:

```bash
curl -sS 'http://localhost:8080/videos'
curl -sS 'http://localhost:8080/videos/VIDEO_ID'
```

## Ca kiểm tra âm tính

- Upload rỗng: mong đợi HTTP 400.
- Upload đuôi file không hỗ trợ: mong đợi HTTP 400.
- Tạo job với video UUID không tồn tại: HTTP 404.
- Tạo job với task type ngoài danh sách cho phép: HTTP 400.
- Tra job/video UUID không tồn tại: HTTP 404.
- Tắt RabbitMQ rồi tạo job: API đánh dấu job lỗi và trả HTTP 503.

## Build trước khi demo

```bash
dotnet restore VideoProcessing.sln
dotnet build VideoProcessing.sln --configuration Release --no-restore
dotnet test VideoProcessing.sln --configuration Release --no-build
```

Đã xác minh bằng SDK 10.0.403: Release build thành công, 0 warning/0 error; 9 tests pass, trong đó 1 test chạy FFmpeg/ffprobe thật. Ngoài ra đã chạy API, RabbitMQ, Worker trên cùng host với SQLite thật: upload một MP4 mẫu, tạo ba loại job; metadata hoàn tất, thumbnail tạo JPG, transcode tạo MP4 và cả ba file kết quả đều tồn tại. Docker image/Compose chưa được build/chạy trong sandbox do không có Docker daemon; hãy chạy `docker compose up --build` trên máy có Docker để xác nhận đúng môi trường container.

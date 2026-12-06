# Hệ thống xử lý video bất đồng bộ (C# / .NET 8)

Bài tập môn Phát triển ứng dụng phân tán – kiến trúc: Client → Media API → RabbitMQ → Media Worker → File Storage; API và Worker cùng đọc/ghi trạng thái vào SQLite.

## Thành phần

- `Media.Api`: nhận upload, tạo job, truy vấn video/job; Swagger tại `/swagger`.
- `Media.Worker`: lấy job từ queue durable `video-jobs`, cập nhật trạng thái và kết quả.
- `Media.Contracts`: message contract dùng chung.
- RabbitMQ 3 Management và SQLite; file upload lưu trong volume dùng chung.

**Giới hạn hiện tại:** ba loại tác vụ `metadata`, `thumbnail`, `transcode-simulation` đang trả metadata/mô phỏng. Chưa tích hợp FFmpeg để tạo thumbnail/chuyển mã video thật. Đây là hạng mục mở rộng tuần 7.

## Chạy bằng Docker

Cần Docker Engine và Docker Compose v2:

```bash
docker compose up --build
```

- API: http://localhost:8080/swagger
- Health: http://localhost:8080/health
- RabbitMQ Management: http://localhost:15672 (guest / guest)

Upload video (multipart field tên `file`):

```bash
curl -F 'file=@sample.mp4' http://localhost:8080/videos
```

Tạo job (thay `<video-id>`):

```bash
curl -X POST http://localhost:8080/videos/<video-id>/jobs \\
  -H 'Content-Type: application/json' \\
  -d '{"taskType":"metadata"}'
```

Tra job/video:

```bash
curl http://localhost:8080/jobs/<job-id>
curl http://localhost:8080/videos
curl http://localhost:8080/videos/<video-id>
```

Job có trạng thái `Queued`, `Processing`, `Completed`, `Failed`. Queue dùng durable message và worker ack sau khi xử lý. API lưu job trước khi publish; nếu RabbitMQ lỗi, job được đánh dấu Failed và API trả 503.

## Phát triển không dùng Docker

Cài .NET 8 SDK và RabbitMQ, cấu hình `RabbitMq:Host` cùng `ConnectionStrings:MediaDb`, rồi chạy hai process:

```bash
dotnet run --project src/Media.Api
dotnet run --project src/Media.Worker
```

Khi chạy local, bảo đảm Worker có quyền truy cập file tại đường dẫn được API ghi. Mặc định database SQLite nằm trong thư mục chạy từng tiến trình; vì vậy cần cấu hình cùng một đường dẫn tuyệt đối cho cả hai ứng dụng.

## Kế hoạch 9 tuần và commit đề xuất

Do hiện đang ở tuần 4 nhưng chưa có phần nào hoàn tất, không nên tạo commit giả với ngày trong quá khứ để thể hiện tiến độ không có thật. Hãy commit từng mốc khi phần tương ứng thực sự được hoàn thành; từ tuần 4 có thể bắt đầu bằng các commit dưới đây và ghi chú trung thực rằng các mốc trước được hoàn thiện bù.

| Tuần | Mục tiêu / kết quả | Commit message đề xuất |
|---|---|---|
| 1 | Khảo sát yêu cầu, use case, kiến trúc và sơ đồ luồng | `docs: define requirements and system architecture` |
| 2 | Tạo solution, cấu trúc API/Worker/Contracts, cấu hình cơ bản | `chore: scaffold .NET solution and service projects` |
| 3 | Thiết kế model Video/Job và lưu trữ SQLite | `feat: add video and job persistence models` |
| 4 | Upload API và tạo job, validate file/tác vụ | `feat: implement video upload and job API` |
| 5 | RabbitMQ publisher, queue durable, worker consumer | `feat: dispatch and consume video jobs via RabbitMQ` |
| 6 | Cập nhật trạng thái, kết quả, lỗi và truy vấn | `feat: persist job lifecycle and expose status endpoints` |
| 7 | Tác vụ video thực qua FFmpeg (thumbnail/metadata/transcode) | `feat: add FFmpeg-based video processing` |
| 8 | Kiểm thử unit/integration, retry/idempotency, sửa lỗi | `test: cover API worker and queue processing` |
| 9 | Docker hoá, tài liệu, demo và hoàn thiện báo cáo | `docs: finalize deployment guide and project report` |

Mốc hiện tại đã có nhiều phần từ tuần 2–6 ở dạng baseline; các commit đề xuất là cấu trúc lịch sử lý tưởng, không phải lịch sử đã xảy ra. Khi nộp, nên trình bày rõ phần nào đã làm bù và bổ sung các kiểm thử/thực nghiệm thật.

## API tối thiểu

| Method | Endpoint | Tác dụng |
|---|---|---|
| POST | `/videos` | Upload video, multipart `file` |
| POST | `/videos/{id}/jobs` | Tạo job JSON `{"taskType":"metadata"}` |
| GET | `/videos` | Liệt kê video |
| GET | `/videos/{id}` | Chi tiết video và các job |
| GET | `/jobs/{id}` | Trạng thái/kết quả job |

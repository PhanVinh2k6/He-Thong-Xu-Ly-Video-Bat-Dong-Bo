# Asynchronous Video Processing System (.NET 10)

Dự án bài tập môn **Phát triển ứng dụng phân tán**. Client upload video qua ASP.NET Core API; API ghi metadata/job, publish message vào RabbitMQ; Worker dùng FFmpeg/ffprobe xử lý nền và cập nhật trạng thái/kết quả trong SQLite.

## Kiến trúc

```text
Client -> Media API -> RabbitMQ -> Media Worker -> FFmpeg/ffprobe
             |                           |
             +------ SQLite + Shared File Volume ------+
```

Các thành phần API và Worker là hai service/container độc lập. RabbitMQ dùng durable queue `video-jobs`; message được publish persistent và chờ publisher confirm. Message lỗi định dạng/consumer lỗi ngoài luồng nghiệp vụ chuyển vào `video-jobs-dead`. Worker nhận message theo kiểu at-least-once. Kết quả được đặt tên theo job ID để việc chạy lại thường ghi đè cùng output, nhưng chưa có distributed claim/lease bảo vệ khỏi hai bản sao xử lý đồng thời.

## Yêu cầu

- .NET SDK **10.0.403** (được pin bằng `global.json`)
- Docker Engine + Docker Compose v2 để chạy toàn bộ hệ thống
- Hoặc RabbitMQ và FFmpeg/ffprobe cài cục bộ nếu chạy API/Worker ngoài Docker

## Chạy toàn hệ thống bằng Docker

Từ thư mục repo:

```bash
docker compose up --build
```

- API/Swagger: <http://localhost:8080/swagger>
- Health check: <http://localhost:8080/health>
- RabbitMQ Management: <http://localhost:15672>

Các port Compose chỉ bind vào `127.0.0.1`. API hiện chưa có đăng nhập/phân quyền; cấu hình này chỉ dành cho demo local, không mở port ra mạng Internet.

Thông tin RabbitMQ mặc định cho môi trường demo là `media` / `media-dev-password`. Có thể đổi trước khi chạy:

```bash
export RABBITMQ_USER=myuser
export RABBITMQ_PASSWORD='a-strong-local-password'
docker compose up --build
```

Upload video (field multipart phải tên `file`):

```bash
curl -F 'file=@./sample.mp4' http://localhost:8080/videos
```

Tạo job; các task hợp lệ: `metadata`, `thumbnail`, `transcode`:

```bash
curl -X POST 'http://localhost:8080/videos/VIDEO_ID/jobs' \
  -H 'Content-Type: application/json' \
  -d '{"taskType":"thumbnail"}'
```

Tra trạng thái/kết quả, danh sách và chi tiết video:

```bash
curl http://localhost:8080/jobs/JOB_ID
curl http://localhost:8080/videos
curl http://localhost:8080/videos/VIDEO_ID
```

Task `metadata` gọi ffprobe và trả JSON stream/format. `thumbnail` tạo ảnh JPG tại shared storage; `transcode` tạo H.264/AAC MP4. Kết quả JSON có đường dẫn nội bộ volume (`outputPath`); file có thể tải qua `GET /jobs/{id}/output` sau khi job `Completed`.

## Chạy build và tests với SDK 10.0.403

```bash
dotnet --version
dotnet restore VideoProcessing.sln
dotnet build VideoProcessing.sln --configuration Release
dotnet test VideoProcessing.sln --configuration Release
```

## Chạy API/Worker ngoài Docker

Cài .NET SDK 10.0.403, RabbitMQ và FFmpeg/ffprobe; đảm bảo API và Worker dùng cùng file SQLite và cùng đường dẫn storage. Thiết lập biến môi trường:

```bash
export ConnectionStrings__MediaDb='Data Source=/absolute/path/media.db'
export RabbitMq__Host=localhost
export RabbitMq__User=media
export RabbitMq__Password='your-password'
export VideoProcessing__FfmpegPath=ffmpeg
export VideoProcessing__FfprobePath=ffprobe
```

Chạy hai terminal riêng:

```bash
dotnet run --project src/Media.Api
dotnet run --project src/Media.Worker
```

Khi chạy local, file path API gửi trong message phải truy cập được từ Worker. Nếu API và Worker chạy trên hai máy khác nhau, cần thay shared local path bằng object storage và message chứa object key.

## API

| Method | Endpoint | Tác dụng |
|---|---|---|
| `POST` | `/videos` | Upload video (multipart `file`, tối đa 500 MB) |
| `POST` | `/videos/{id}/jobs` | Tạo job, JSON `{"taskType":"metadata"}` |
| `GET` | `/videos` | Danh sách video |
| `GET` | `/videos/{id}` | Chi tiết video cùng job |
| `GET` | `/jobs/{id}` | Trạng thái/kết quả/lỗi job |
| `GET` | `/jobs/{id}/output` | Tải thumbnail/video đầu ra sau khi job hoàn thành |
| `GET` | `/health` | Liveness API |

Job lifecycle: `Queued -> Processing -> Completed` hoặc `Failed`. API hỗ trợ file đuôi `.mp4`, `.mov`, `.mkv`, `.webm`, `.avi`; FFmpeg sẽ kiểm tra nội dung thực khi xử lý.

## Bố cục source

- `src/Media.Api`: REST API, SQLite persistence và RabbitMQ publisher.
- `src/Media.Worker`: RabbitMQ consumer, trạng thái job và FFmpeg processor.
- `src/Media.Contracts`: message contract giữa các service.
- `tests/Media.Tests`: API integration tests với SQLite thật/fake publisher và FFmpeg/ffprobe integration test thật.
- `docs/`: yêu cầu, kiến trúc, data model và API walkthrough tuần 1–4.
- [Hướng dẫn từng bước cài đặt, chạy và demo](docs/05-demo-steps.md).

## Giới hạn/việc cần cân nhắc khi đưa production

Đây là project học tập có thể chạy end-to-end bằng Compose, không phải hệ thống production-ready. API không có đăng nhập/phân quyền; chỉ bind localhost cho demo. Worker chạy dưới user không đặc quyền, có memory/CPU/time limits trong Compose, nhưng chưa có antivirus/content scanning hoặc sandbox isolation chuyên dụng. Chưa có object storage, HTTPS ingress, transactional outbox, retry policy có giới hạn, distributed job lease, metrics/tracing, cleanup/retention hoặc quota theo người dùng. SQLite chỉ phù hợp demo/triển khai một host; production nên dùng PostgreSQL và object storage. Đổi schema sau phiên bản demo nên dùng EF Core migrations thay cho `EnsureCreated`.

## Mốc dự án 9 tuần

| Tuần | Kết quả |
|---|---|
| 1 | Phân tích yêu cầu, use case và phạm vi |
| 2 | Kiến trúc dịch vụ và luồng message |
| 3 | Mô hình Video/Job và persistence |
| 4 | API upload, tạo job, tra cứu |
| 5 | RabbitMQ publisher/consumer |
| 6 | Lifecycle, kết quả, lỗi, truy vấn |
| 7 | FFmpeg/ffprobe metadata, thumbnail, transcode |
| 8 | Integration tests và kiểm thử lỗi |
| 9 | Docker, tài liệu, hướng dẫn demo/báo cáo |

Các mốc được thực hiện và commit tại thời điểm làm việc thực tế; không giả lập ngày commit trong quá khứ.

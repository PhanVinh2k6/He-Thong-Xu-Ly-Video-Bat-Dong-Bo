# Tuần 2 — Kiến trúc và phân rã dịch vụ

## Sơ đồ triển khai / luồng dữ liệu

```mermaid
flowchart LR
    C[Client] -->|POST video| API[Media API / ASP.NET Core]
    API -->|video file| FS[(Shared file volume)]
    API -->|video + job records| DB[(SQLite volume)]
    API -->|persistent message: video-jobs| MQ[RabbitMQ]
    MQ -->|manual ack consumer| W[Media Worker / BackgroundService]
    W -->|read source| FS
    W -->|status + result| DB
    C -->|GET status / videos| API
```

> API và Worker cần cùng mount đường dẫn `/app/storage` để truy cập tệp. SQLite được mount ở `/data/media.db` cho cả hai dịch vụ. Trong cấu hình Compose, các volume này dùng chung giữa các container.

## Luồng xử lý chính

1. Client gửi multipart form với field `file` tới `POST /videos`.
2. API kiểm tra file, tạo ID, ghi file vào storage và lưu metadata video.
3. Client gửi `POST /videos/{videoId}/jobs` với `taskType`.
4. API xác nhận video tồn tại, ghi job trạng thái `Queued`, rồi publish message JSON vào queue durable `video-jobs`.
5. Worker nhận message với manual acknowledgement, cập nhật job `Processing`, gọi ffprobe/FFmpeg và lưu kết quả/trạng thái cuối.
6. Worker ACK sau khi lưu xong; message lỗi ngoài luồng xử lý được NACK và chuyển vào queue `video-jobs-dead`. Client poll `GET /jobs/{jobId}` để xem kết quả.

## Thành phần và trách nhiệm

| Thành phần | Trách nhiệm | Công nghệ |
|---|---|---|
| `Media.Api` | REST API, validation, lưu video/job, publish job | ASP.NET Core Web API, EF Core |
| `Media.Worker` | Consume queue, xử lý nền, lưu trạng thái | .NET Worker Service, RabbitMQ.Client |
| `Media.Contracts` | Message contract dùng chung API–Worker | .NET class library |
| RabbitMQ | Buffer và phân phối job | Queue durable `video-jobs` |
| SQLite | Video/job metadata và result JSON | EF Core SQLite |
| Shared volume | File video gốc dùng chung giữa API và Worker | Docker named volume |

## Cấu trúc source

```text
src/
├── Media.Contracts/   # DTO/message contract
├── Media.Api/         # Controllers, Data, Models, Services, startup
└── Media.Worker/      # BackgroundService, DB mapping cho worker
Dockerfile.api
Dockerfile.worker
docker-compose.yml
VideoProcessing.sln
```

## Quyết định kỹ thuật / đánh đổi

- RabbitMQ tách vòng đời tiếp nhận request khỏi thời gian xử lý dài.
- Message chứa ID job/video, path file, loại tác vụ và thời điểm tạo; không đưa binary video vào queue.
- SQLite thích hợp cho demo một host; khi chạy nhiều host/production nên cân nhắc PostgreSQL và object storage.
- Worker dùng manual ACK và prefetch 1; API publisher bật confirms. Poison messages có durable dead-letter queue; retry tự động có giới hạn và Transactional Outbox chưa được triển khai.

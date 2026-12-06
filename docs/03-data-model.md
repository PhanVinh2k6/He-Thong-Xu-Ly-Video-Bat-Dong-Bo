# Tuần 3 — Mô hình dữ liệu và lưu trạng thái

## ERD

```mermaid
erDiagram
    VIDEOS ||--o{ JOBS : has
    VIDEOS {
        uuid Id PK
        string FileName
        string StoredPath
        long SizeBytes
        datetime UploadedAtUtc
    }
    JOBS {
        uuid Id PK
        uuid VideoId FK
        string TaskType
        string Status
        string ResultJson
        string Error
        datetime CreatedAtUtc
        datetime StartedAtUtc
        datetime CompletedAtUtc
    }
```

## Quy tắc dữ liệu

| Bảng | Trường | Mục đích |
|---|---|---|
| `Videos` | `Id` | UUID định danh video |
| `Videos` | `FileName` | Tên file gốc đã được lấy bằng `Path.GetFileName` |
| `Videos` | `StoredPath` | Đường dẫn file trong storage dùng chung |
| `Videos` | `SizeBytes` | Dung lượng file upload |
| `Videos` | `UploadedAtUtc` | Thời điểm upload theo UTC |
| `Jobs` | `Id` | UUID định danh job |
| `Jobs` | `VideoId` | Khóa ngoại tới video nguồn |
| `Jobs` | `TaskType` | `metadata`, `thumbnail`, `transcode-simulation` |
| `Jobs` | `Status` | `Queued`, `Processing`, `Completed`, `Failed` |
| `Jobs` | `ResultJson` | Kết quả serialize JSON nếu thành công |
| `Jobs` | `Error` | Nội dung lỗi nếu thất bại |
| `Jobs` | `CreatedAtUtc`, `StartedAtUtc`, `CompletedAtUtc` | Dấu thời gian vòng đời job |

Quan hệ là một Video có thể có không hoặc nhiều Job; mỗi Job thuộc về đúng một Video. Trường `Jobs.Status` được đánh index để hỗ trợ truy vấn trạng thái. Hiện tại schema được tạo bằng `EnsureCreated`; khi cần nâng cấp schema có quản lý nên chuyển sang EF Core Migrations.

## State machine

```mermaid
stateDiagram-v2
    [*] --> Queued: API tạo job / publish
    Queued --> Processing: Worker nhận message
    Processing --> Completed: xử lý và lưu result
    Processing --> Failed: tác vụ lỗi
```

## Lưu ý đồng bộ DB

API và Worker khai báo các mapping EF Core riêng trên cùng schema `Jobs`. Cả hai dùng chung `ConnectionStrings:MediaDb`; cấu hình Compose đặt SQLite tại `/data/media.db` cho cả hai container. Không mở mỗi process với database tương đối khác nhau khi chạy local, vì như vậy API và Worker sẽ đọc hai database khác nhau.

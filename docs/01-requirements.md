# Tuần 1 — Khảo sát yêu cầu và phạm vi

## 1. Bối cảnh

Ứng dụng nhận video từ client. Việc xử lý video có thể tốn thời gian, vì vậy API không giữ kết nối chờ xử lý xong. API lưu video, tạo một job, đưa thông điệp vào RabbitMQ và trả về mã job. Worker độc lập nhận job, xử lý nền, ghi trạng thái/kết quả vào cơ sở dữ liệu. Client tra cứu trạng thái qua API.

## 2. Mục tiêu

- Tách tiếp nhận yêu cầu khỏi xử lý video để API phản hồi nhanh.
- Phân phối công việc qua message broker để có thể tăng số Worker.
- Lưu metadata video, trạng thái vòng đời job và kết quả xử lý.
- Hỗ trợ tra cứu video, job và kết quả một cách nhất quán.
- Cho phép chạy các thành phần bằng Docker Compose để demo kiến trúc phân tán.

## 3. Vai trò và use case

| Vai trò | Use case | Kết quả mong đợi |
|---|---|---|
| Client | Upload video | Nhận `videoId`; metadata file được lưu |
| Client | Tạo job xử lý cho video | Nhận `jobId` và trạng thái ban đầu `Queued` |
| Worker | Nhận job từ queue | Chuyển trạng thái sang `Processing`, thực hiện tác vụ |
| Worker | Kết thúc thành công/thất bại | Ghi `Completed` + kết quả hoặc `Failed` + lỗi |
| Client | Tra danh sách/chi tiết video | Xem metadata video và các job liên quan |
| Client | Tra job | Xem trạng thái, thời điểm xử lý, kết quả hoặc lỗi |

## 4. Yêu cầu chức năng

- **FR-01:** nhận file video qua `POST /videos` và trả mã video.
- **FR-02:** chỉ chấp nhận tệp không rỗng có đuôi `.mp4`, `.mov`, `.mkv`, `.webm` hoặc `.avi`; dung lượng tối đa cấu hình là 500 MB.
- **FR-03:** tạo job cho video tồn tại qua `POST /videos/{id}/jobs`.
- **FR-04:** loại tác vụ gồm `metadata`, `thumbnail`, `transcode`; Worker dùng ffprobe/FFmpeg thực tế.
- **FR-05:** API publish thông điệp job lên queue `video-jobs`.
- **FR-06:** Worker cập nhật vòng đời `Queued → Processing → Completed|Failed` và ghi kết quả.
- **FR-07:** hỗ trợ truy vấn danh sách/chi tiết video và trạng thái job.

## 5. Yêu cầu phi chức năng và lựa chọn

- **Bất đồng bộ:** client không cần chờ tác vụ xử lý kết thúc.
- **Tách dịch vụ:** API và Worker là hai tiến trình/container riêng.
- **Bền vững ở mức demo:** queue durable, message persistent; DB SQLite và file storage dùng volume Docker.
- **Khả năng mở rộng:** có thể chạy nhiều Worker cạnh tranh cùng queue; phiên bản hiện tại giới hạn prefetch = 1.
- **Tính nhất quán:** job được ghi vào DB trước khi publish; lỗi publish được phản ánh bằng `Failed`/HTTP 503. Publisher chờ RabbitMQ confirm. Đây chưa phải Transactional Outbox nên còn khoảng hở giữa ghi DB và publish.
- **Xử lý media:** Worker chạy ffprobe/FFmpeg qua process arguments an toàn, có timeout; lỗi media được ghi thành `Failed`. Message poison được dead-letter; retry tự động có giới hạn chưa được cài đặt.

## 6. Ngoài phạm vi giai đoạn đầu

Đăng nhập/phân quyền, lưu object storage đám mây, CDN, virus scanning, transactional outbox, retry policy có giới hạn và giám sát metrics chưa nằm trong baseline. Các mục này không được trình bày như tính năng đã hoàn tất.

## 7. Tiêu chí nghiệm thu baseline

1. API khởi động và `/health` trả HTTP 200.
2. Upload file hợp lệ tạo video record và trả `videoId`.
3. Tạo job cho video hợp lệ trả HTTP 202 cùng `jobId`.
4. Worker đọc job từ RabbitMQ và cập nhật kết quả.
5. `GET /jobs/{id}` phản ánh trạng thái/kết quả sau xử lý.
6. Video/job không tồn tại trả HTTP 404; extension hoặc task type không hợp lệ trả HTTP 400.
7. API và Worker cùng đọc được file/database khi chạy qua Compose.

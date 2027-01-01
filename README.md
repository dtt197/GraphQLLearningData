# Hệ thống tra cứu dữ liệu học tập bằng GraphQL (Đề tài 19)

## Kiến trúc dự kiến

```
Client -> GraphQL API
            |  gRPC        gRPC
     Student Service   Course Service
            |               |
        Student DB      Course DB
```

## Trạng thái hiện tại
- [x] Student.Service (cổng 5101): dữ liệu sinh viên, SQLite riêng
- [x] Course.Service (cổng 5102): học phần và đăng ký học, SQLite riêng
- [x] Dockerfile cho từng service và docker-compose.yml
- [x] GraphQL.Api (cổng 5100): gateway gọi Student/Course bằng HttpClient, gộp dữ liệu, ánh xạ lỗi
- [x] SignalR hub `/hubs/learning` trên gateway: đẩy thông báo đăng ký học mới và đổi trạng thái sinh viên theo nhóm `student:{id}`, `course:{id}`
- [x] Learning.Client (console): gọi gateway, nhận thông báo thời gian thực, tự theo dõi lại và đồng bộ bằng REST sau khi kết nối lại
- [x] `POST /graphql` (Hot Chocolate 16): schema Student, Course, Enrollment; query lồng nhau; lọc theo học kỳ, học phần, trạng thái; mutation `enrollStudent`, `updateStudentStatus`; lỗi service được ánh xạ thành `errors[].extensions.code`
- [ ] GraphQL API
- [x] Giao tiếp gRPC giữa GraphQL API và hai service: hợp đồng `protos/student.proto`, `protos/course.proto`; deadline mặc định 5 giây; lỗi `StatusCode` được ánh xạ về mã lỗi nghiệp vụ
- [x] RabbitMQ (hàng đợi bền vững `learning.enrollment.requests`) và `Enrollment.Worker`: đăng ký học bất đồng bộ, trả `202 Accepted` với trạng thái `Processing`; ack thủ công; chạy được nhiều worker cạnh tranh
- [x] Pub/sub với RabbitMQ topic exchange `learning.events`: worker phát `enrollment.completed` / `enrollment.failed`, gateway phát `enrollment.requested`; gateway (cầu nối SignalR) và `Analytics.Worker` là hai subscriber độc lập, mỗi bên một queue bền vững
- [x] Vận hành (chương 8): health check Docker và `/health/ready`, retry gRPC (backoff mũ + jitter) cho thao tác đọc/lũy đẳng, `Idempotency-Key`, dừng êm worker, log JSON, phòng thí nghiệm lỗi một phần

## Công nghệ
C#, .NET 10, ASP.NET Core Minimal API, EF Core SQLite, Docker Compose.

## Chạy hệ thống

```
docker compose up --build -d
docker compose ps
docker compose logs -f
docker compose down
```

Hoặc chạy trực tiếp từng service:

```
dotnet run --project src/Student.Service --urls http://localhost:5101
dotnet run --project src/Course.Service --urls http://localhost:5102
```

## Chạy client

```
dotnet run --project src/Learning.Client -- http://localhost:5100
```

Các lệnh: `students`, `student <id>`, `course <id>`, `watch student <id>`, `watch course <id>`, `enroll <maSV> <maHP>`, `status <maSV> <trangThai>`, `connect`, `help`, `quit`.
Mở hai client để quan sát thông báo: client 1 `watch student 2`, client 2 `enroll 2 3`.

Chuỗi kết nối được đọc từ cấu hình (`appsettings.json`) và ghi đè bằng biến môi trường
`ConnectionStrings__StudentDb`, `ConnectionStrings__CourseDb` trong `docker-compose.yml`.

## Endpoint hiện có

| Service | Endpoint | Mô tả |
|---|---|---|
| Student (5101) | GET /health | Kiểm tra trạng thái |
| Student (5101) | GET /api/students?status= | Danh sách, lọc theo trạng thái |
| Student (5101) | GET /api/students/{id} | Chi tiết sinh viên |
| Student (5101) | GET /api/students/by-ids?ids=1,2 | Lấy nhiều sinh viên |
| Student (5101) | PATCH /api/students/{id}/status | Cập nhật trạng thái |
| Course (5102) | GET /health | Kiểm tra trạng thái |
| Course (5102) | GET /api/courses?semester= | Danh sách học phần |
| Course (5102) | GET /api/courses/{id} | Chi tiết học phần |
| Course (5102) | GET /api/enrollments?studentId=&courseId=&semester=&status= | Danh sách  đăng ký học |
| Course (5102) | POST /api/enrollments | Đăng ký học phần |
| GraphQL.Api (5100) | GET /api/students/{id}/overview?semester=&status= | Sinh viên + đăng ký học + học phần (gộp 2 service) |
| GraphQL.Api (5100) | GET /api/courses/{id}/overview?semester=&status= | Học phần + sinh viên đã đăng ký (gộp 2 service) |
| GraphQL.Api (5100) | POST /api/enrollments | Đăng ký học phần (kiểm tra sinh viên đang học trước) |
| GraphQL.Api (5100) | PATCH /api/students/{id}/status | Cập nhật trạng thái sinh viên |

Các endpoint REST của gateway chỉ dùng để kiểm thử logic gộp dữ liệu, sẽ được thay bằng `POST /graphql` ở tuần sau.

Mã lỗi dùng chung dạng `{ "code": "...", "message": "..." }` với các mã HTTP 400, 404, 409.

## Ghi chú
- Cảnh báo NuGet NU1903 (GHSA-2m69-gcr7-jv3q) từ gói SQLitePCLRaw.lib.e_sqlite3 2.1.11, phụ thuộc gián tiếp của EF Core SQLite. Rủi ro thấp trong môi trường học tập, theo dõi bản vá từ upstream.
- `Enrollment` chỉ lưu `StudentId` làm tham chiếu logic, không có khóa ngoại sang DB của Student.Service.
## GraphQL

Điểm cuối: `POST http://localhost:5100/graphql` (mở bằng trình duyệt để dùng Nitro). Schema SDL: `docs/schema.graphql`.

| Loại | Trường | Mô tả |
|---|---|---|
| Query | `students(status)` | Danh sách sinh viên, lọc theo trạng thái |
| Query | `student(id)` | Một sinh viên; có thể lồng `enrollments(semester, status)` |
| Query | `courses(semester)` / `course(id)` | Học phần; `course` có thể lồng `enrollments` |
| Query | `enrollments(studentId, courseId, semester, status)` | Đăng ký học, kèm `student` và `course` |
| Mutation | `enrollStudent(studentId, courseId)` | Kiểm tra sinh viên đang học, ghi đăng ký, đẩy thông báo SignalR |
| Mutation | `updateStudentStatus(studentId, status)` | Đổi trạng thái sinh viên, đẩy thông báo SignalR |

Ví dụ truy vấn tổng hợp từ cả hai service:

```graphql
query {
  student(id: 1) {
    fullName
    enrollments(semester: "2026-1") {
      status
      course { code name }
    }
  }
}
```

Lỗi từ service nội bộ được ánh xạ: `STUDENT_NOT_FOUND`, `STUDENT_NOT_ACTIVE`, `COURSE_NOT_FOUND`, `ALREADY_ENROLLED`, `INVALID_STATUS`, `SERVICE_UNAVAILABLE`, `SERVICE_TIMEOUT`.
Mã HTTP là 200 với lỗi trong resolver; lỗi sai cú pháp hoặc sai schema trả 4xx.

### Thiết kế

- REST và GraphQL cùng tồn tại trên gateway (chương 4.1.4): REST cho kiểm thử logic gộp dữ liệu, GraphQL cho truy vấn linh hoạt.
- Mỗi resolver lồng nhau gom dữ liệu bằng các lời gọi theo lô (`by-ids`), nên một danh sách N đăng ký chỉ tốn 2 lời gọi chứ không phải N+1 (vấn đề N+1 ở chương 4.1.3).
- Giới hạn độ sâu truy vấn là 8 để chống truy vấn lồng vô hạn (`Student -> Enrollment -> Course -> Enrollment -> ...`).
- Giao tiếp gateway với hai service hiện dùng HttpClient; tuần sau thay bằng gRPC, resolver giữ nguyên vì chỉ phụ thuộc interface.

### Hạn chế đã biết
- Truy vấn lồng qua nhiều cấp (ví dụ `student.enrollments.course.enrollments`) vẫn có thể gọi service nhiều lần ở cấp sâu; cách xử lý triệt để là DataLoader.
- Chưa giới hạn độ phức tạp truy vấn ngoài độ sâu, chưa có xác thực.
## gRPC nội bộ

Gateway (`GraphQL.Api`) gọi hai service bằng gRPC. Hợp đồng dùng chung nằm ở thư mục `protos/`: server dùng `GrpcServices="Server"`, gateway dùng `GrpcServices="Client"`, cả hai sinh mã từ cùng một file.

| Service | Cổng REST (HTTP/1.1) | Cổng gRPC (HTTP/2) | Hợp đồng |
|---|---|---|---|
| Student.Service | 5101 (container 8080) | 6101 (container 8081) | `protos/student.proto` |
| Course.Service | 5102 (container 8080) | 6102 (container 8081) | `protos/course.proto` |

Mỗi service mở hai cổng vì gRPC cần HTTP/2 còn REST dùng HTTP/1.1; REST giữ lại để kiểm thử bên ngoài (`curl`), gRPC dành cho giao tiếp nội bộ (bảng 5.1 của giáo trình).

Luồng dữ liệu: client gửi GraphQL (JSON) tới `POST /graphql` → gateway chuyển thành thông điệp protobuf → gọi gRPC tới Student/Course → kết quả được gộp và trả về dạng JSON.

### Xử lý lỗi và deadline
- Mỗi lời gọi gRPC có deadline mặc định 5 giây (`Services:GrpcDeadlineSeconds`) và nhận `CancellationToken` từ tầng trên.
- Ánh xạ: `NotFound` → 404, `InvalidArgument` → 400, `AlreadyExists` → 409, `Unavailable` → `SERVICE_UNAVAILABLE` (503), `DeadlineExceeded` → `SERVICE_TIMEOUT` (504). Mã lỗi nghiệp vụ (`STUDENT_NOT_FOUND`, `ALREADY_ENROLLED`...) được server gửi trong metadata `error-code`.

### Đổi cách gọi nội bộ
`Services:Transport` nhận `grpc` (mặc định) hoặc `http`. Trong Docker: `$env:GATEWAY_TRANSPORT="http"; docker compose up -d graphql-api`. Schema và resolver GraphQL không đổi vì chỉ phụ thuộc `IStudentClient` và `ICourseClient`.

### Chạy kiểm thử deadline
`$env:GRPC_DEADLINE_SECONDS="0.001"; docker compose up -d graphql-api` rồi gửi một truy vấn GraphQL: nhận lỗi `SERVICE_TIMEOUT`.

## Xử lý bất đồng bộ với RabbitMQ

Luồng: `POST /api/enrollment-requests` (hoặc mutation `requestEnrollment`) → gateway kiểm tra nhanh sinh viên, học phần, đăng ký trùng → gửi `EnrollmentRequestMessage` vào hàng đợi bền vững `learning.enrollment.requests` → trả ngay `202 Accepted` với `status = Processing` → `Enrollment.Worker` nhận, gọi `Course.Service.Enroll` qua gRPC, ack.

| Thành phần | Vai trò |
|---|---|
| `src/Messaging.Contracts` | Tên hàng đợi và kiểu thông điệp dùng chung |
| `GraphQL.Api` (`RabbitMqPublisher`) | Producer: một kết nối dùng lâu, mở kênh ngắn hạn cho mỗi lần gửi; thông điệp `Persistent` |
| `src/Enrollment.Worker` | Consumer: `autoAck: false`, `prefetch = 1`, tự kết nối lại RabbitMQ |
| RabbitMQ (cổng 5672, quản trị 15672) | Broker, dữ liệu lưu trong volume `rabbitmq-data` |

Xử lý ack/nack: thành công → ack; thông điệp hỏng hoặc lỗi vĩnh viễn → `nack requeue=false`; lỗi tạm thời (`Unavailable`, `DeadlineExceeded`) → `nack requeue=true` sau 5 giây; yêu cầu trùng → ack (idempotent).
Trạng thái: `Processing` cho đến khi đăng ký xuất hiện ở Course.Service rồi `Completed`.

Chạy nhiều worker: `docker compose up -d --scale enrollment-worker=3`.
Kéo dài thời gian xử lý để quan sát: `$env:WORKER_DELAY_SECONDS="20"; docker compose up -d enrollment-worker`.

### Hạn chế đã biết
- Trạng thái yêu cầu lưu trong bộ nhớ của gateway, mất khi gateway khởi động lại; trạng thái `Completed` được suy ra, chưa do worker thông báo (sẽ có sự kiện hoàn tất ở chương 7).
- Chưa có publisher confirms và dead-letter queue: thông điệp lỗi vĩnh viễn bị loại bỏ.
- Tài khoản RabbitMQ `guest` chỉ dùng cho học tập.

## Kiến trúc hướng sự kiện (pub/sub)

| Sự kiện (routing key) | Ai phát | Ai nhận |
|---|---|---|
| `enrollment.requested` | Gateway, sau khi đưa job vào hàng đợi | Analytics (`enrollment.*`) |
| `enrollment.completed` | Enrollment.Worker, sau khi đăng ký xong | Gateway (cập nhật trạng thái, SignalR), Analytics |
| `enrollment.failed` | Enrollment.Worker, khi lỗi nghiệp vụ vĩnh viễn | Gateway, Analytics |

Exchange `learning.events` (topic, bền vững). Mỗi subscriber có queue riêng: `learning.gateway.enrollment-results`, `learning.analytics.enrollment-events`. Thêm một dịch vụ mới chỉ cần tạo queue và bind, không sửa worker hay gateway.

### Bốn mức phụ thuộc trong hệ thống

| Ranh giới | Mô hình | Bên gửi biết gì về bên nhận | Chạy đồng thời? |
|---|---|---|---|
| Client ↔ Gateway | REST, GraphQL | URL | Có |
| Gateway ↔ Student/Course | gRPC | Hợp đồng `.proto` | Có |
| Gateway → Worker | Hàng đợi | Tên hàng đợi | Không |
| Worker → Gateway, Analytics | Pub/sub | Không biết ai nhận | Không (queue bền vững) |
| Gateway → Client | SignalR | Tên nhóm | Có |

### Chạy nhiều kịch bản
- Client: `arequest <maSV> <maHP>` rồi quan sát `[Ket qua]`.
- Tạm dừng subscriber: `docker compose stop analytics-worker`, gửi vài yêu cầu, bật lại và xem backlog được xử lý.
- Đổi mẫu đăng ký: `$env:ANALYTICS_PATTERN="enrollment.completed"; docker compose up -d analytics-worker`.

### Hạn chế đã biết
- Khử trùng lặp theo `EventId` lưu trong bộ nhớ nên mất khi subscriber khởi động lại; hệ thống thật lưu trong cơ sở dữ liệu hoặc Redis kèm TTL.
- Chưa có transactional outbox: gửi job và phát `enrollment.requested` là hai thao tác riêng; phát sự kiện phụ thất bại chỉ được ghi log.
- Chưa có dead-letter queue và retry có backoff; sự kiện không xử lý được bị loại bỏ.
- Sự kiện phát trước khi queue của subscriber được khai báo lần đầu sẽ mất (topic exchange không có binding thì bỏ sự kiện). Compose cho worker chạy sau gateway để tránh trường hợp này.
- Trạng thái yêu cầu lưu trong bộ nhớ gateway; sau khi khởi động lại gateway chỉ khôi phục được những yêu cầu có sự kiện kết quả đến sau đó.
## Vận hành và chịu lỗi (chương 8)

### Ba mức quan sát
| Mức | Công cụ | Ví dụ |
|---|---|---|
| Container | `docker compose ps`, `docker stats --no-stream` | `student-service (healthy)` |
| Ứng dụng | `GET /health` (liveness), `GET /health/ready` (readiness, kiểm tra sâu) | `rabbitmq: unhealthy` thì `status = degraded` |
| Hệ thống | Log JSON tổng hợp, lọc theo `RequestId` | `$env:LOG_FORMAT="json"; docker compose up -d` rồi `docker compose logs --no-log-prefix | Select-String <RequestId>` |

Docker `HEALTHCHECK` chỉ gọi `/health` (nhẹ, không phụ thuộc dịch vụ khác) để một dịch vụ phụ thuộc bị hỏng không làm cả chuỗi container bị đánh dấu lỗi.

### Chính sách giao tiếp theo ngữ nghĩa RPC
| Thao tác | Ngữ nghĩa | Cơ chế |
|---|---|---|
| Đọc dữ liệu, `updateStudentStatus` | at-least-once | gRPC tự gửi lại khi `Unavailable`: tối đa 4 lần, backoff 200 ms nhân đôi đến 2 giây, có jitter; chung deadline 5 giây |
| `enrollStudent` (đồng bộ) | at-most-once | Không gửi lại, lỗi trả thẳng cho người dùng |
| `requestEnrollment` / worker | at-least-once + xử lý lũy đẳng | `RequestId`, `Idempotency-Key`, `AlreadyExists` được coi là hoàn tất, `EventId` xác định |

`DeadlineExceeded` (dịch vụ chậm) cố ý không được gửi lại: thử lại một dịch vụ đang quá tải chỉ làm nó tệ hơn.

### Cấu hình phân lớp
`appsettings.json` (giá trị mặc định cho chạy cục bộ, ví dụ `Services:StudentGrpcUrl = http://localhost:6101`) bị ghi đè bởi biến môi trường trong Compose (`Services__StudentGrpcUrl = http://student-service:8081`); đối số dòng lệnh có ưu tiên cao nhất. Cùng một mã nguồn chạy được ở máy phát triển và trong container.

### Dừng êm
`enrollment-worker` nhận SIGTERM thì hủy consumer (không nhận việc mới), làm xong việc đang dở, phát sự kiện, ack rồi thoát. `stop_grace_period: 30s` trong Compose khớp với `ShutdownTimeout` 30 giây của host. `docker compose kill` (SIGKILL) thì việc dở được RabbitMQ giao lại.

### Lỗi một phần: bảng thí nghiệm
| Dạng lỗi (Tanenbaum) | Cách mô phỏng | Quan sát |
|---|---|---|
| Crash | `docker compose stop student-service` | `SERVICE_UNAVAILABLE` nhanh sau khi gRPC thử lại; `/health/ready` = 503 |
| Timing | `docker compose pause course-service` | `SERVICE_TIMEOUT` sau đúng 5 giây, không gửi lại; container `unhealthy` |
| Send-omission (xử lý rồi mất phản hồi) | Gửi lại cùng `Idempotency-Key` | Cùng `requestId`, không công việc thừa |
| Hạ tầng trung gian | `docker compose stop rabbitmq` | `QUEUE_UNAVAILABLE`; truy vấn đọc vẫn chạy; tự phục hồi khi RabbitMQ lên lại |

### Hạn chế đã biết
- `Idempotency-Key` lưu trong bộ nhớ và dùng một khóa tuần tự hóa toàn cục: hệ thống thật dùng bảng cơ sở dữ liệu có ràng buộc UNIQUE.
- Hai worker nền không có health check cấp container; có thể quan sát qua số `consumers` của hàng đợi trong RabbitMQ.
- Chưa có circuit breaker, giới hạn tốc độ và distributed tracing (OpenTelemetry).
- Docker Compose chạy trên một máy: chưa có tự phục hồi theo node, rolling update hay cân bằng tải đa máy (cần công cụ điều phối như Kubernetes).
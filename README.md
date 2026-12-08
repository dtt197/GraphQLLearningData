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
- [ ] GraphQL API
- [ ] Giao tiếp gRPC giữa GraphQL API và hai service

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
| Course (5102) | GET /api/enrollments?studentId=&courseId=&semester=&status= | Danh sách đăng ký học |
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
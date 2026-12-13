using System.Net.Http.Json;
using System.Text.Json;

// Cac lenh dung GraphQL: gui van ban truy van (kem variables) toi POST /graphql.
// Du lieu tra ve doc bang JsonElement vi hinh dang do may khach quyet dinh (giao trinh 4.2.5).
static class GraphqlCommands
{
    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true };

    public static async Task StudentAsync(string[] parts, HttpClient http)
    {
        if (parts.Length < 2 || !int.TryParse(parts[1], out var id))
        {
            Console.WriteLine("Cu phap: gstudent <id> [hocKy]");
            return;
        }

        var semester = parts.Length > 2 ? parts[2] : null;

        const string query = """
            query StudentScreen($id: Int!, $semester: String) {
              student(id: $id) {
                code
                fullName
                status
                enrollments(semester: $semester) {
                  semester
                  status
                  grade
                  course { code name credits }
                }
              }
            }
            """;

        await SendAsync(http, "Man hinh sinh vien", query, new { id, semester });
    }

    public static async Task CoursesAsync(string[] parts, HttpClient http)
    {
        var semester = parts.Length > 1 ? parts[1] : null;

        const string query = """
            query CourseList($semester: String) {
              courses(semester: $semester) {
                code
                name
                credits
              }
            }
            """;

        await SendAsync(http, "Danh sach hoc phan (rut gon)", query, new { semester });
    }

    public static async Task CourseAsync(string[] parts, HttpClient http)
    {
        if (parts.Length < 2 || !int.TryParse(parts[1], out var id))
        {
            Console.WriteLine("Cu phap: gcourse <id>");
            return;
        }

        const string query = """
            query CourseScreen($id: Int!) {
              course(id: $id) {
                code
                name
                enrollments {
                  status
                  grade
                  student { code fullName }
                }
              }
            }
            """;

        await SendAsync(http, "Man hinh hoc phan", query, new { id });
    }

    public static async Task EnrollAsync(string[] parts, HttpClient http)
    {
        if (parts.Length < 3 || !int.TryParse(parts[1], out var studentId) || !int.TryParse(parts[2], out var courseId))
        {
            Console.WriteLine("Cu phap: genroll <maSV> <maHP>");
            return;
        }

        const string query = """
            mutation Enroll($studentId: Int!, $courseId: Int!) {
              enrollStudent(studentId: $studentId, courseId: $courseId) {
                id
                semester
                status
                student { code fullName }
                course { code name }
              }
            }
            """;

        await SendAsync(http, "Mutation dang ky hoc phan", query, new { studentId, courseId });
    }

    public static async Task StatusAsync(string[] parts, HttpClient http)
    {
        if (parts.Length < 3 || !int.TryParse(parts[1], out var studentId))
        {
            Console.WriteLine("Cu phap: gstatus <maSV> <active|suspended|graduated>");
            return;
        }

        const string query = """
            mutation UpdateStatus($studentId: Int!, $status: String!) {
              updateStudentStatus(studentId: $studentId, status: $status) {
                code
                fullName
                status
              }
            }
            """;

        await SendAsync(http, "Mutation doi trang thai", query, new { studentId, status = parts[2] });
    }

    // Gui truy van, in loi (neu co) va du lieu. GraphQL co the tra ca data lan errors trong cung mot phan hoi.
    private static async Task SendAsync(HttpClient http, string title, string query, object? variables)
    {
        Console.WriteLine();
        Console.WriteLine(title);
        Console.WriteLine(new string('-', title.Length));

        using var response = await http.PostAsJsonAsync("/graphql", new { query, variables });

        JsonElement body;
        try
        {
            body = await response.Content.ReadFromJsonAsync<JsonElement>();
        }
        catch (JsonException)
        {
            Console.WriteLine($"Phan hoi khong phai JSON (HTTP {(int)response.StatusCode}).");
            return;
        }

        if (body.ValueKind != JsonValueKind.Object)
        {
            Console.WriteLine($"Phan hoi khong hop le (HTTP {(int)response.StatusCode}).");
            return;
        }

        if (body.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Array)
        {
            foreach (var error in errors.EnumerateArray())
            {
                var message = error.TryGetProperty("message", out var m) ? m.GetString() : "(khong co thong diep)";
                var code = error.TryGetProperty("extensions", out var ext) && ext.TryGetProperty("code", out var c)
                    ? c.GetString()
                    : null;
                Console.WriteLine($"[Loi GraphQL] {code}: {message}");
            }
        }

        if (body.TryGetProperty("data", out var data) && data.ValueKind != JsonValueKind.Null)
        {
            Console.WriteLine(JsonSerializer.Serialize(data, Pretty));
        }
    }
}
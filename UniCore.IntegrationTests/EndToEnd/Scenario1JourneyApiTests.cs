using Microsoft.Extensions.DependencyInjection;
using UniCore.Infrastructure.Modules.Outbox;
using UniCore.IntegrationTests.Infrastructure;

namespace UniCore.IntegrationTests.EndToEnd
{
    // Final simulation, scenario 1: Applicant -> Admission -> Student -> Program -> Study Plan -> Course -> Offering -> Registration
    // -> Attendance -> Exam -> Grade -> GPA -> Graduation -> Transcript, for ONE person from the first record to the last.
    // Nothing is created through a shortcut: the student exists because an application was accepted.
    [Collection(ApiCollection.Name)]
    public sealed class Scenario1JourneyApiTests(ApiFixture fixture)
    {
        private readonly TestApi _api = fixture.Api;
        private readonly ApiFixture _fixture = fixture;

        private ApiClient Client => _api.Client;

        private static DateOnly Today => AdmitSpec.Today;

        private OutboxProcessor Processor => fixture.Services.GetRequiredService<OutboxProcessor>();

        private static string Short() => Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();

        // An application for the program, accepted by the registrar. Returns the applicant's email.
        private async Task<string> AcceptedApplicationAsync(string admin, Guid programId, Guid yearId)
        {
            var email = $"{Short().ToLowerInvariant()}@mail.test";
            var applicant = await Client.PostAsync("/api/v1/applicants", new { fullName = $"Salma Hassan {Short()}", email, phone = "0100000000", dateOfBirth = new DateOnly(2005, 5, 5) }, admin);
            Assert.Equal(201, applicant.Code);

            Assert.Equal(201, (await Client.PostAsync("/api/v1/admission-requirements", new { academicProgramId = programId, code = $"S{Short()}", name = "Certificate", description = "x", isMandatory = true }, admin)).Code);

            var created = await Client.PostAsync("/api/v1/admission-applications", new { applicantId = applicant.GuidOf("id"), academicProgramId = programId, academicYearId = yearId }, admin);
            Assert.Equal(201, created.Code);
            var path = $"/api/v1/admission-applications/{created.Prop("application").GetProperty("id").GetGuid()}";

            var requirements = created.Prop("requirements").EnumerateArray().Where(r => r.GetProperty("isMandatory").GetBoolean()).Select(r => r.GetProperty("id").GetGuid()).ToList();
            foreach (var requirement in requirements)
            {
                Assert.Equal(200, (await Client.PutAsync($"{path}/requirements/{requirement}/document", new { documentId = Guid.NewGuid() }, admin)).Code);
            }

            Assert.Equal(200, (await Client.PostAsync($"{path}/submit", null, admin)).Code);
            Assert.Equal(200, (await Client.PostAsync($"{path}/start-review", null, admin)).Code);

            foreach (var requirement in requirements)
            {
                Assert.Equal(200, (await Client.PostAsync($"{path}/requirements/{requirement}/review", new { approve = true, note = "ok" }, admin)).Code);
            }

            Assert.Equal(200, (await Client.PostAsync($"{path}/accept", new { reason = "Good grades" }, admin)).Code);

            return email;
        }

        // The student appears when the outbox delivers the acceptance to the Students module.
        private async Task<(Guid Id, string Number)> WaitForStudentAsync(string admin, string email, string prefix)
        {
            var deadline = DateTime.UtcNow.AddSeconds(30);

            while (true)
            {
                await Processor.ProcessBatchAsync(200);

                var people = await Client.GetAsync($"/api/v1/people?search={email}", admin);
                Assert.Equal(200, people.Code);
                var person = people.Prop("items").EnumerateArray().FirstOrDefault(p => p.GetProperty("email").GetString() == email);

                if (person.ValueKind != System.Text.Json.JsonValueKind.Undefined)
                {
                    var personId = person.GetProperty("id").GetGuid();
                    var students = await Client.GetAsync($"/api/v1/students?search={prefix}&pageSize=100", admin);
                    Assert.Equal(200, students.Code);

                    var student = students.Prop("items").EnumerateArray().FirstOrDefault(s => s.GetProperty("personProfileId").GetGuid() == personId);
                    if (student.ValueKind != System.Text.Json.JsonValueKind.Undefined)
                    {
                        return (student.GetProperty("id").GetGuid(), student.GetProperty("studentNumber").GetString()!);
                    }
                }

                Assert.True(DateTime.UtcNow < deadline, "The accepted applicant never became a student.");
                await Task.Delay(300);
            }
        }

        [Fact]
        public async Task Scenario_1_one_applicant_goes_from_admission_to_graduation_and_an_official_transcript()
        {
            var admin = await _api.AdminTokenAsync();

            // 1. Program, study plan, course and offering exist (one 3 credit course that is the whole plan).
            var setup = await AcademicScenario.BuildAsync(_api, admin, courseCount: 1, credits: 3, capacity: 30);
            var sectionId = setup.Courses[0].SectionId;
            var course = setup.Courses[0].CourseId;

            // 2. Applicant -> admission -> student with an account, on the program's active plan.
            var email = await AcceptedApplicationAsync(admin, setup.ProgramId, setup.Calendar.YearId);

            var year = await Client.GetAsync($"/api/v1/academic-years/{setup.Calendar.YearId}", admin);
            Assert.Equal(200, year.Code);
            var prefix = $"{DateOnly.Parse(year.Str("startDate")).Year}{setup.ProgramCode}";

            var (studentId, number) = await WaitForStudentAsync(admin, email, prefix);

            var record = await Client.GetAsync($"/api/v1/students/{studentId}", admin);
            Assert.Equal(200, record.Code);
            Assert.Equal("Active", record.Prop("summary").GetProperty("status").GetString());

            await _api.SetPasswordAsync(email, TestApi.DefaultPassword);
            var studentToken = await _api.LoginTokenAsync(number, TestApi.DefaultPassword);

            // 3. Registration: the registrar registers the student in the offered section; the student sees it.
            var registered = await Client.PostAsync("/api/v1/registrations", new { studentId, academicSemesterId = setup.Calendar.SemesterId, courseSectionId = sectionId }, admin, TestApi.NewIdempotencyKey());
            Assert.Equal(201, registered.Code);

            var mine = await Client.GetAsync($"/api/v1/registrations/me?semesterId={setup.Calendar.SemesterId}", studentToken);
            Assert.Equal(200, mine.Code);

            // 4. Attendance: a policy that blocks the exam under 80 percent, one session where the student is present.
            Assert.Equal(201, (await Client.PostAsync("/api/v1/attendance/policies", new { courseId = course, minimumPercentage = 80m, warningPercentage = 90m, lateThresholdMinutes = 10, isExamBlocking = true }, admin)).Code);

            var session = await Client.PostAsync("/api/v1/attendance/sessions", new { courseSectionId = sectionId, sessionDate = Today.AddDays(-40), startTime = "09:00:00" }, admin);
            Assert.Equal(201, session.Code);
            var sessionId = session.GuidOf("id");
            Assert.Equal(200, (await Client.PostAsync($"/api/v1/attendance/sessions/{sessionId}/marks", new { marks = new[] { new { studentId, status = "Present" } } }, admin)).Code);
            Assert.Equal(200, (await Client.PostAsync($"/api/v1/attendance/sessions/{sessionId}/close", null, admin)).Code);

            var attendance = await Client.GetAsync($"/api/v1/attendance/reports/students/{studentId}/sections/{sectionId}", admin);
            Assert.Equal(200, attendance.Code);
            Assert.Equal(100m, attendance.Prop("percentage").GetDecimal());
            Assert.False(attendance.Prop("isExamBlocked").GetBoolean());

            // 5. Exam: session, exam, time, room, chief invigilator, published. The student sits it.
            var examSession = await Client.PostAsync("/api/v1/exam-sessions", new { academicSemesterId = setup.Calendar.SemesterId, name = $"S1 finals {Short()}", examType = "Final", startDate = Today.AddDays(-20), endDate = Today.AddDays(-10) }, admin);
            Assert.Equal(201, examSession.Code);

            var exam = await Client.PostAsync("/api/v1/exams", new { courseSectionId = sectionId, examSessionId = examSession.GuidOf("id"), examType = "Final", maxScore = 100m, durationMinutes = 120 }, admin);
            Assert.Equal(201, exam.Code);
            var examId = exam.GuidOf("id");

            Assert.Equal(200, (await Client.PutAsync($"/api/v1/exams/{examId}/schedule", new { examDate = Today.AddDays(-15), startTime = "09:00", endTime = "12:00" }, admin)).Code);

            var room = await RoomSeed.RoomAsync(_fixture, _api, admin, capacity: 40);
            Assert.Equal(200, (await Client.PostAsync($"/api/v1/exams/{examId}/rooms", new { roomId = room }, admin)).Code);

            var invigilator = await AcademicScenario.CreateInstructorAsync(_api, admin, setup.DepartmentId);
            Assert.Equal(200, (await Client.PostAsync($"/api/v1/exams/{examId}/invigilators", new { roomId = room, instructorId = invigilator, role = "Chief" }, admin)).Code);
            Assert.Equal(200, (await Client.PostAsync($"/api/v1/exams/{examId}/publish", null, admin)).Code);

            var roster = await Client.GetAsync($"/api/v1/exams/{examId}/roster", admin);
            Assert.Equal(200, roster.Code);
            Assert.Contains(studentId, roster.Prop("eligibleStudentIds").EnumerateArray().Select(e => e.GetGuid()));

            // 6. Grade: grading scheme (quiz 40, final 60), scores 20/20 and 100/100, through the whole chain and published.
            var assessment = await Client.PostAsync("/api/v1/assessments", new { courseSectionId = sectionId }, admin);
            Assert.Equal(201, assessment.Code);
            var assessmentId = assessment.GuidOf("id");

            Assert.Equal(200, (await Client.PostAsync($"/api/v1/assessments/{assessmentId}/components", new { name = "Quiz 1", type = "Quiz", weight = 40m, maxScore = 20m, dueDate = Today.AddDays(-80) }, admin)).Code);
            var withFinal = await Client.PostAsync($"/api/v1/assessments/{assessmentId}/components", new { name = "Final exam", type = "Final", weight = 60m, maxScore = 100m, dueDate = Today.AddDays(-15) }, admin);
            Assert.Equal(200, withFinal.Code);
            var components = withFinal.Prop("components").EnumerateArray().ToList();
            var quizId = components.Single(c => c.GetProperty("name").GetString() == "Quiz 1").GetProperty("id").GetGuid();
            var finalId = components.Single(c => c.GetProperty("name").GetString() == "Final exam").GetProperty("id").GetGuid();
            Assert.Equal(200, (await Client.PostAsync($"/api/v1/assessments/{assessmentId}/publish", null, admin)).Code);

            var entered = await Client.PutAsync($"/api/v1/grades/sections/{sectionId}/students/{studentId}", new { scores = new[] { new { componentId = quizId, score = 20m }, new { componentId = finalId, score = 100m } } }, admin);
            Assert.Equal(200, entered.Code);

            var reviewer = await GradingScenario.ReviewerAsync(_api, setup.DepartmentId);
            var approver = await GradingScenario.ApproverAsync(_api, setup.DepartmentId);
            Assert.Equal(200, (await Client.PostAsync($"/api/v1/grades/sections/{sectionId}/submit", null, admin)).Code);
            Assert.Equal(200, (await Client.PostAsync($"/api/v1/grades/sections/{sectionId}/review", null, reviewer)).Code);
            Assert.Equal(200, (await Client.PostAsync($"/api/v1/grades/sections/{sectionId}/approve", null, approver)).Code);
            Assert.Equal(200, (await Client.PostAsync($"/api/v1/grades/sections/{sectionId}/publish", null, admin)).Code);

            // 7. GPA: the published 100 percent is an A+ worth 4.0, and the student sees it in their own history.
            var gpa = await Client.GetAsync($"/api/v1/transcripts/students/{studentId}/gpa", studentToken);
            Assert.Equal(200, gpa.Code);
            Assert.Equal(4.0m, gpa.Prop("cumulative").GetProperty("gpa").GetDecimal());
            Assert.Equal(3, gpa.Prop("cumulative").GetProperty("earnedCredits").GetInt32());

            // 8. Graduation: the program asks for 3 credits (the scenario default is 140), so the one course is the whole program.
            var program = await Client.PutAsync($"/api/v1/academic-programs/{setup.ProgramId}", new { name = "Test Program", degreeType = "Bachelor", durationYears = 4, totalRequiredCredits = 3 }, admin);
            Assert.Equal(200, program.Code);

            var eligibility = await Client.GetAsync($"/api/v1/graduation/students/{studentId}/eligibility", studentToken);
            Assert.Equal(200, eligibility.Code);
            Assert.True(eligibility.Prop("isEligible").GetBoolean());

            var applied = await Client.PostAsync($"/api/v1/graduation/students/{studentId}/applications", null, studentToken);
            Assert.Equal(201, applied.Code);

            var approved = await Client.PostAsync($"/api/v1/graduation/applications/{applied.GuidOf("id")}/approve", new { note = "Congratulations" }, admin);
            Assert.Equal(200, approved.Code);
            Assert.Equal("Approved", approved.Str("status"));
            Assert.Equal(4.0m, approved.Prop("cumulativeGpa").GetDecimal());

            var graduated = await Client.GetAsync($"/api/v1/students/{studentId}", admin);
            Assert.Equal("Graduated", graduated.Prop("summary").GetProperty("status").GetString());

            // 9. Transcript: the registrar issues the official transcript of the graduate, and the graduate can read it.
            var issued = await Client.PostAsync($"/api/v1/transcripts/students/{studentId}/snapshots", null, admin);
            Assert.Equal(200, issued.Code);

            var snapshot = await Client.GetAsync($"/api/v1/transcripts/snapshots/{issued.GuidOf("snapshotId")}", studentToken);
            Assert.Equal(200, snapshot.Code);
            Assert.Equal(100m, snapshot.Prop("semesters")[0].GetProperty("courses")[0].GetProperty("percentage").GetDecimal());
        }
    }
}

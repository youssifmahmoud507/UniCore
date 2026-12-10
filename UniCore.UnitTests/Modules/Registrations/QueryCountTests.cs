using UniCore.UnitTests.Modules.Transcripts;

namespace UniCore.UnitTests.Modules.Registrations
{
    // Week 23. The number of catalog round trips must not grow with the size of the plan or of the transcript. Before the change each
    // course of the plan (registration, graduation) or of the transcript meant its own lookup; now the whole set is read in one batch.
    public class QueryCountTests
    {
        private static async Task<(int Batch, int Single)> RegistrationCallsAsync(int planCourses)
        {
            var env = new RegistrationsTestEnv();
            var student = env.SeedStudent();
            var planned = env.SeedSection("CS101");

            for (var i = 0; i < planCourses; i++)
            {
                env.SeedSection("PLAN" + i);
            }

            // Not listed in the plan itself: accepted through the course, which is the path that used to look every plan course up one by one.
            var newer = env.SeedSection("CS101", inPlan: false, courseId: planned.CourseId);

            await env.RegisterOkAsync(student, newer);

            return (env.Catalog.BatchVersionCalls, env.Catalog.SingleVersionCalls);
        }

        [Fact]
        public async Task Registering_through_a_newer_course_version_reads_the_plan_versions_in_one_batch_whatever_the_plan_size()
        {
            var small = await RegistrationCallsAsync(3);
            var large = await RegistrationCallsAsync(40);

            Assert.Equal(0, small.Single);
            Assert.Equal(0, large.Single);
            Assert.True(small.Batch >= 1);
            Assert.Equal(small.Batch, large.Batch);
        }

        private static async Task<(int Batch, int Single)> TranscriptCallsAsync(int courses)
        {
            var env = new TranscriptsTestEnv();
            var student = env.SeedStudent();
            var semester = env.SeedSemester(new DateOnly(2026, 9, 1));

            for (var i = 0; i < courses; i++)
            {
                env.AddGrade(env.SeedCourse("C" + i), semester.Id, 3, 3.0m);
            }

            env.AsRegistrar();
            var transcript = await env.Query.GetTranscriptAsync(student.Id);
            Assert.True(transcript.IsSuccess, transcript.Error?.Code);

            return (env.Catalog.BatchCourseCalls, env.Catalog.SingleCourseCalls);
        }

        [Fact]
        public async Task A_transcript_reads_its_courses_in_one_batch_whatever_the_number_of_courses()
        {
            var small = await TranscriptCallsAsync(2);
            var large = await TranscriptCallsAsync(25);

            Assert.Equal(0, small.Single);
            Assert.Equal(0, large.Single);
            Assert.True(small.Batch >= 1);
            Assert.Equal(small.Batch, large.Batch);
        }
    }
}

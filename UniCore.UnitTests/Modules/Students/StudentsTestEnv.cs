using UniCore.Application.Common.Abstractions;
using UniCore.Application.Modules.Students;
using UniCore.Domain.Common.Results;
using UniCore.Domain.Modules.Identity;
using UniCore.Domain.Modules.Students;
using UniCore.UnitTests.Common;
using UniCore.UnitTests.Modules.Admissions;
using UniCore.UnitTests.Modules.Identity;

namespace UniCore.UnitTests.Modules.Students
{
    internal sealed class FakePlacementVerifier : IAcademicPlacementVerifier
    {
        public Error? AdmissionError { get; set; }
        public Error? ProgramChangeError { get; set; }
        public List<AdmissionPlacement> Admissions { get; } = [];
        public List<(Guid ProgramId, Guid PlanVersionId, Guid? LevelId)> ProgramChanges { get; } = [];

        public Task<Result> VerifyAdmissionAsync(AdmissionPlacement placement, CancellationToken cancellationToken = default)
        {
            Admissions.Add(placement);

            return Task.FromResult(AdmissionError is null ? Result.Ok() : Result.Fail(AdmissionError));
        }

        public Task<Result> VerifyProgramChangeAsync(Guid academicProgramId, Guid studyPlanVersionId, Guid? academicLevelId, CancellationToken cancellationToken = default)
        {
            ProgramChanges.Add((academicProgramId, studyPlanVersionId, academicLevelId));

            return Task.FromResult(ProgramChangeError is null ? Result.Ok() : Result.Fail(ProgramChangeError));
        }
    }

    // 2026 + program code + a running number: 2026CS0001, 2026CS0002, ...
    internal sealed class FakeNumberGenerator : IStudentNumberGenerator
    {
        private int _last;

        public Error? FailWith { get; set; }
        public List<(int Year, string? ProgramCode)> Calls { get; } = [];

        public Task<Result<string>> NextAsync(int admissionYear, string? programCode, CancellationToken cancellationToken = default)
        {
            Calls.Add((admissionYear, programCode));

            if (FailWith is not null)
            {
                return Task.FromResult(Result<string>.Fail(FailWith));
            }

            _last++;

            return Task.FromResult(Result<string>.Ok($"{admissionYear}{programCode}{_last:0000}"));
        }
    }

    internal sealed class FakeAccountProvisioner : IStudentAccountProvisioner
    {
        public Error? FailWith { get; set; }
        public List<(string UserName, string Email)> Calls { get; } = [];
        public Guid LastUserId { get; private set; }

        public Task<Result<Guid>> ProvisionAsync(string userName, string email, DateTimeOffset now, CancellationToken cancellationToken = default)
        {
            Calls.Add((userName, email));

            if (FailWith is not null)
            {
                return Task.FromResult(Result<Guid>.Fail(FailWith));
            }

            LastUserId = Guid.NewGuid();

            return Task.FromResult(Result<Guid>.Ok(LastUserId));
        }
    }

    // The real StudentAdmissionService and StudentManagementHandler with the real PermissionAuthorizer, wired to in-memory fakes.
    // The clock is 12 Oct 2026; students are admitted on 1 Sep 2026.
    internal sealed class StudentsTestEnv
    {
        public static readonly DateTimeOffset Start = new(2026, 10, 12, 9, 0, 0, TimeSpan.Zero);
        public static readonly DateOnly AdmissionDate = new(2026, 9, 1);
        public static readonly RequestInfo Request = new("127.0.0.1", "tests");

        public FakeClock Clock { get; } = new(Start);
        public RbacTestEnv Rbac { get; } = new();

        public FakeAggregateRepository<Student> Students { get; } = new();
        public FakePlacementVerifier Verifier { get; } = new();
        public FakeNumberGenerator Numbers { get; } = new();
        public FakeAccountProvisioner Accounts { get; } = new();

        public StudentAdmissionService Admission { get; }
        public StudentManagementHandler Handler { get; }

        public Guid ProgramId { get; } = Guid.NewGuid();
        public Guid PlanVersionId { get; } = Guid.NewGuid();
        public Guid YearId { get; } = Guid.NewGuid();
        public Guid LevelId { get; } = Guid.NewGuid();

        public StudentsTestEnv()
        {
            Admission = new StudentAdmissionService(Students, Verifier, Numbers, Accounts, Rbac.Uow, Clock, Rbac.Emails, Rbac.Settings, Rbac.Audit, Rbac.User);
            Handler = new StudentManagementHandler(Rbac.Authorizer, Rbac.User, Students, Admission, Verifier, Rbac.Uow, Clock, Rbac.Audit);
        }

        // ---------- who is calling ----------

        // Staff access to students needs a Global scope.
        public Guid AsStaff(params string[] permissions)
        {
            var userId = Guid.NewGuid();
            Rbac.SignIn(userId, TestGrants.Role(RoleNames.Registrar, permissions, new ScopeGrant(ScopeType.Global, null)));

            return userId;
        }

        // The same permissions, but only inside one department: denied by design.
        public void AsDepartmentStaff(params string[] permissions)
            => Rbac.SignIn(Guid.NewGuid(), TestGrants.Role(RoleNames.Registrar, permissions, new ScopeGrant(ScopeType.Department, Guid.NewGuid())));

        public void AsUser(Guid userId)
            => Rbac.SignIn(userId, TestGrants.Role(RoleNames.Student, [], new ScopeGrant(ScopeType.Department, Guid.NewGuid())));

        public void SignOut() => Rbac.User.UserId = null;

        // ---------- seed ----------

        public Student SeedStudent(string number = "2026CS0001", Guid? userId = null)
        {
            var student = ResultAssert.Succeeded(Student.Create(Guid.NewGuid(), number, AdmissionDate, new DateOnly(2030, 6, 30), YearId, ProgramId, PlanVersionId, LevelId, Start));

            if (userId is { } id)
            {
                ResultAssert.Succeeded(student.LinkAccount(id, Start));
            }

            Students.Items.Add(student);

            return student;
        }

        public AdmitStudentCommand Command(Guid? personId = null, string? email = "mona@example.edu", bool createAccount = true)
            => new(personId ?? Guid.NewGuid(), email, AdmissionDate, new DateOnly(2030, 6, 30), ProgramId, "CS", PlanVersionId, YearId, 2026, LevelId, createAccount);
    }
}

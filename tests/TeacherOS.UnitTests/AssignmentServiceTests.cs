using TeacherOS.Application.Assessments;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Assessments;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Students;
using Xunit;

namespace TeacherOS.UnitTests;

public class AssignmentServiceTests : IDisposable
{
    private readonly TestDb _db;
    private readonly FakeClock _clock = new();
    private readonly FakeFileStorage _files = new();
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Student _student;
    private readonly User _studentUser;
    private readonly Assignment _assignment;
    private readonly AssignmentService _studentService;
    private readonly AssignmentService _teacherService;

    public AssignmentServiceTests()
    {
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenantId });

        var subject = new Subject { TenantId = _tenantId, Name = "Physics" };
        var course = new Course { TenantId = _tenantId, SubjectId = subject.Id, Title = "Physics 11" };
        var group = new Group { TenantId = _tenantId, CourseId = course.Id, Name = "Group A" };
        _studentUser = new User { TenantId = _tenantId, FirstName = "Ali", LastName = "Ahmed", Email = "ali@x.local", PasswordHash = "x" };
        _student = new Student
        {
            TenantId = _tenantId, UserId = _studentUser.Id, FirstName = "Ali", LastName = "Ahmed",
            EnrollmentDateUtc = _clock.UtcNow
        };
        _assignment = new Assignment
        {
            TenantId = _tenantId, CourseId = course.Id, GroupId = group.Id,
            Title = "HW 1", MaxScore = 10, Status = AssessmentStatus.Published,
            DueDateUtc = _clock.UtcNow.AddDays(2)
        };

        _db.Context.AddRange(subject, course, group, _studentUser, _student, _assignment);
        _db.Context.GroupStudents.Add(new GroupStudent { GroupId = group.Id, StudentId = _student.Id, EnrolledAtUtc = _clock.UtcNow });
        _db.Context.SaveChanges();

        AssignmentService Create(FakeCurrentUser user) => new(
            _db.Repo<Assignment>(), _db.Repo<AssignmentSubmission>(), _db.Repo<Course>(),
            _db.Repo<GroupStudent>(), _db.Repo<Student>(), new TeacherOS.Application.Mastery.TopicService(_db.Repo<TeacherOS.Domain.QuestionBank.Topic>(), _db.Repo<Course>()), _db.AnswerPhotos(user, _files), _db.UnitOfWork,
            user, _clock, new AssignmentPayloadValidator());

        _studentService = Create(new FakeCurrentUser { TenantId = _tenantId, UserId = _studentUser.Id, Roles = [RoleNames.Student] });
        _teacherService = Create(new FakeCurrentUser { TenantId = _tenantId, Roles = [RoleNames.Teacher] });
    }

    [Fact]
    public async Task Submit_BeforeDueDate_IsOnTime()
    {
        await _studentService.SubmitAsync(_assignment.Id, new SubmitAssignmentRequest("My answer"));

        var roster = await _teacherService.GetSubmissionsAsync(_assignment.Id);
        var entry = roster.Single();
        Assert.Equal(SubmissionStatus.Submitted, entry.Status);
        Assert.Equal("My answer", entry.TextAnswer);
    }

    [Fact]
    public async Task Submit_AfterDueDate_IsMarkedLate()
    {
        _clock.UtcNow = _clock.UtcNow.AddDays(3);
        await _studentService.SubmitAsync(_assignment.Id, new SubmitAssignmentRequest("Sorry, late"));

        var roster = await _teacherService.GetSubmissionsAsync(_assignment.Id);
        Assert.Equal(SubmissionStatus.Late, roster.Single().Status);
    }

    [Fact]
    public async Task Resubmit_BeforeGrading_Overwrites_AfterGrading_Fails()
    {
        await _studentService.SubmitAsync(_assignment.Id, new SubmitAssignmentRequest("v1"));
        await _studentService.SubmitAsync(_assignment.Id, new SubmitAssignmentRequest("v2"));

        var roster = await _teacherService.GetSubmissionsAsync(_assignment.Id);
        Assert.Equal("v2", roster.Single().TextAnswer);

        await _teacherService.GradeAsync(_assignment.Id, _student.Id, new GradeSubmissionRequest(8, "Good"));
        await Assert.ThrowsAsync<ConflictException>(() =>
            _studentService.SubmitAsync(_assignment.Id, new SubmitAssignmentRequest("v3")));
    }

    [Fact]
    public async Task Grade_AboveMaxScore_IsRejected()
    {
        await _studentService.SubmitAsync(_assignment.Id, new SubmitAssignmentRequest("answer"));
        await Assert.ThrowsAsync<ConflictException>(() =>
            _teacherService.GradeAsync(_assignment.Id, _student.Id, new GradeSubmissionRequest(11, null)));
    }

    [Fact]
    public async Task Submit_ToDraftAssignment_IsRejected()
    {
        _assignment.Status = AssessmentStatus.Draft;
        _db.Context.SaveChanges();

        await Assert.ThrowsAsync<ForbiddenAccessException>(() =>
            _studentService.SubmitAsync(_assignment.Id, new SubmitAssignmentRequest("answer")));
    }

    [Fact]
    public async Task Roster_IncludesNonSubmittingStudents_AsMissing()
    {
        var other = new Student { TenantId = _tenantId, FirstName = "Mona", LastName = "S", EnrollmentDateUtc = _clock.UtcNow };
        _db.Context.Students.Add(other);
        _db.Context.GroupStudents.Add(new GroupStudent
        {
            GroupId = _assignment.GroupId!.Value, StudentId = other.Id, EnrolledAtUtc = _clock.UtcNow
        });
        _db.Context.SaveChanges();

        await _studentService.SubmitAsync(_assignment.Id, new SubmitAssignmentRequest("answer"));
        var roster = await _teacherService.GetSubmissionsAsync(_assignment.Id);

        Assert.Equal(2, roster.Count);
        Assert.Single(roster, r => r.SubmissionId is null); // Mona is missing
    }

    // --- Photo answers ---

    [Fact]
    public async Task Submit_WithOnlyPhotos_IsAnAnswer_AndTheTeacherSeesThem()
    {
        var photo = await _studentService.AddAnswerPhotoAsync(_assignment.Id, TestPhotos.Jpeg());

        await _studentService.SubmitAsync(_assignment.Id, new SubmitAssignmentRequest(null));

        var entry = (await _teacherService.GetSubmissionsAsync(_assignment.Id)).Single();
        Assert.Equal(SubmissionStatus.Submitted, entry.Status);
        Assert.Null(entry.TextAnswer);
        Assert.Equal(photo.Id, Assert.Single(entry.AnswerPhotos).Id);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public async Task Submit_WithNeitherTextNorPhotos_IsRejected(string? text)
    {
        await Assert.ThrowsAsync<ConflictException>(() =>
            _studentService.SubmitAsync(_assignment.Id, new SubmitAssignmentRequest(text)));
    }

    [Fact]
    public async Task AnswerPhotos_StayADraftUntilSubmitted()
    {
        await _studentService.AddAnswerPhotoAsync(_assignment.Id, TestPhotos.Jpeg());

        var entry = (await _teacherService.GetSubmissionsAsync(_assignment.Id)).Single();
        Assert.Null(entry.SubmissionId); // still missing for the teacher
        Assert.Empty(entry.AnswerPhotos);
    }

    [Fact]
    public async Task AnswerPhotos_FreezeOnceTheSubmissionIsGraded()
    {
        var photo = await _studentService.AddAnswerPhotoAsync(_assignment.Id, TestPhotos.Jpeg());
        await _studentService.SubmitAsync(_assignment.Id, new SubmitAssignmentRequest("answer"));
        await _teacherService.GradeAsync(_assignment.Id, _student.Id, new GradeSubmissionRequest(8, "Good"));

        await Assert.ThrowsAsync<ConflictException>(() =>
            _studentService.AddAnswerPhotoAsync(_assignment.Id, TestPhotos.Jpeg()));
        await Assert.ThrowsAsync<ConflictException>(() =>
            _studentService.RemoveAnswerPhotoAsync(_assignment.Id, photo.Id));
        Assert.Single(_files.Files);
    }

    [Fact]
    public async Task AnswerPhotos_Remove_DeletesTheFile_AndTheLimitHolds()
    {
        var first = await _studentService.AddAnswerPhotoAsync(_assignment.Id, TestPhotos.Jpeg());
        for (var i = 1; i < AnswerPhotoStore.MaxPerAssignment; i++)
            await _studentService.AddAnswerPhotoAsync(_assignment.Id, TestPhotos.Jpeg());
        await Assert.ThrowsAsync<ConflictException>(() =>
            _studentService.AddAnswerPhotoAsync(_assignment.Id, TestPhotos.Jpeg()));

        await _studentService.RemoveAnswerPhotoAsync(_assignment.Id, first.Id);

        Assert.Single(_files.Deleted);
        Assert.Equal(AnswerPhotoStore.MaxPerAssignment - 1, _files.Files.Count);
        await _studentService.AddAnswerPhotoAsync(_assignment.Id, TestPhotos.Jpeg()); // room again
    }

    [Fact]
    public async Task AnswerPhotos_NeedAnEnrolledStudent_OnAPublishedAssignment()
    {
        // The teacher has no student profile; a draft takes no answers at all.
        await Assert.ThrowsAsync<ForbiddenAccessException>(() =>
            _teacherService.AddAnswerPhotoAsync(_assignment.Id, TestPhotos.Jpeg()));
        _assignment.Status = AssessmentStatus.Draft;
        _db.Context.SaveChanges();
        await Assert.ThrowsAsync<ForbiddenAccessException>(() =>
            _studentService.AddAnswerPhotoAsync(_assignment.Id, TestPhotos.Jpeg()));
        Assert.Empty(_files.Files);
    }

    public void Dispose() => _db.Dispose();
}

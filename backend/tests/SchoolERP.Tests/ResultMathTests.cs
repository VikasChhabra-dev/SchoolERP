using SchoolERP.Application.Configuration;
using SchoolERP.Application.Exams;

namespace SchoolERP.Tests;

public class ResultMathTests
{
    private static readonly IReadOnlyList<GradeBand> Bands = GradePresets.ForBoard(SchoolERP.Domain.Enums.Board.CBSE).Bands;
    private static readonly Guid P1 = Guid.NewGuid(), P2 = Guid.NewGuid(), P3 = Guid.NewGuid();
    private static readonly ResultMath.Paper[] Papers =
        [new(P1, Guid.NewGuid(), 80, 20, 33), new(P2, Guid.NewGuid(), 100, 0, 33), new(P3, Guid.NewGuid(), 50, 0, 17)];

    [Fact]
    public void Totals_percentage_grade_and_pass()
    {
        var o = ResultMath.Compute(Papers, new Dictionary<Guid, ResultMath.Mark>
        {
            [P1] = new(70, 18, false, false), [P2] = new(91, null, false, false), [P3] = new(40, null, false, false),
        }, Bands);
        Assert.Equal((219m, 250m, 87.6m, "A2", true, 0), (o.Obtained, o.Max, o.Percentage, o.Grade!.Grade, o.Passed, o.Failed));
        Assert.Equal(["A2", "A1", "B1"], o.Subjects.Select(s => s.Grade));
    }

    [Fact]
    public void Absent_fails_the_subject_and_exempt_is_left_out()
    {
        var o = ResultMath.Compute(Papers, new Dictionary<Guid, ResultMath.Mark>
        {
            [P1] = new(null, null, true, false), [P2] = new(60, null, false, false), [P3] = new(null, null, false, true),
        }, Bands);
        Assert.Equal((60m, 200m, 30m, false, 1), (o.Obtained, o.Max, o.Percentage, o.Passed, o.Failed));
        Assert.Equal("AB", o.Subjects[0].Grade);
        Assert.True(o.Subjects[2].Exempt && o.Subjects[2].Passed);
    }

    [Fact]
    public void Missing_marks_count_as_absent_and_passing_marks_decide_pass()
    {
        var o = ResultMath.Compute(Papers, new Dictionary<Guid, ResultMath.Mark> { [P1] = new(30, 3, false, false), [P2] = new(32, null, false, false) }, Bands);
        Assert.True(o.Subjects[0].Passed);           // 33 of 100 = exactly passing
        Assert.False(o.Subjects[1].Passed);          // 32 < 33
        Assert.True(o.Subjects[2].Absent);           // nothing recorded
        Assert.Equal(2, o.Failed);
    }

    [Fact]
    public void Competition_ranking_shares_ties()
    {
        Guid a = Guid.NewGuid(), b = Guid.NewGuid(), c = Guid.NewGuid(), d = Guid.NewGuid();
        var r = ResultMath.Rank([(a, 90), (b, 95), (c, 90), (d, 70)]);
        Assert.Equal((1, 2, 2, 4), (r[b], r[a], r[c], r[d]));
    }
}

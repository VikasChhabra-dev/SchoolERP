using SchoolERP.Application.Admissions;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Tests;

public class AdmissionMathTests
{
    [Theory]
    [InlineData("9876543210", "9876543210")]
    [InlineData("+91 98765 43210", "9876543210")]
    [InlineData("09876543210", "9876543210")]
    [InlineData("919876543210", "9876543210")]
    [InlineData("5876543210", null)]
    [InlineData("98765", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Mobile_normalises_indian_numbers(string? input, string? expected) => Assert.Equal(expected, AdmissionMath.Mobile(input));

    [Fact]
    public void Age_in_years_with_one_decimal()
    {
        var on = new DateOnly(2027, 3, 31);
        Assert.Equal(3.0m, AdmissionMath.AgeYears(new DateOnly(2024, 3, 31), on));
        Assert.Equal(2.9m, AdmissionMath.AgeYears(new DateOnly(2024, 4, 30), on));
        Assert.Equal(5.4m, AdmissionMath.AgeYears(new DateOnly(2021, 9, 30), on));
        Assert.Equal(0m, AdmissionMath.AgeYears(new DateOnly(2028, 1, 1), on));
        // 29 February birthdays
        Assert.Equal(4.0m, AdmissionMath.AgeYears(new DateOnly(2020, 2, 29), new DateOnly(2024, 2, 29)));
    }

    [Fact]
    public void Age_rule_min_inclusive_max_means_under_max_plus_one()
    {
        var on = new DateOnly(2027, 3, 31);
        Assert.Null(AdmissionMath.AgeProblem(new DateOnly(2024, 3, 31), on, 3, 3, "Nursery"));           // exactly 3
        Assert.Null(AdmissionMath.AgeProblem(new DateOnly(2023, 4, 1), on, 3, 3, "Nursery"));            // 3.99
        Assert.Contains("at least 3 years", AdmissionMath.AgeProblem(new DateOnly(2024, 4, 1), on, 3, 3, "Nursery"));
        Assert.Contains("under 4 years", AdmissionMath.AgeProblem(new DateOnly(2023, 3, 31), on, 3, 3, "Nursery"));
        Assert.Contains("at least 5.5 years", AdmissionMath.AgeProblem(new DateOnly(2022, 1, 1), on, 5.5m, null, "Class 1"));
        Assert.Null(AdmissionMath.AgeProblem(new DateOnly(2010, 1, 1), on, null, null, "Class 11"));
    }

    [Fact]
    public void Application_numbers_and_sequences()
    {
        Assert.Equal("APP/2027/0042", AdmissionMath.ApplicationNumber("app", 2027, 42));
        Assert.Equal("ADM/2027/12345", AdmissionMath.ApplicationNumber("ADM", 2027, 12345));
        Assert.Equal(42, AdmissionMath.SequenceOf("APP/2027/0042"));
        Assert.Null(AdmissionMath.SequenceOf("APP/2027/X"));
    }

    [Fact]
    public void Tracking_codes_are_readable_and_typing_tolerant()
    {
        var codes = Enumerable.Range(0, 200).Select(_ => AdmissionMath.NewTrackingCode()).ToList();
        Assert.All(codes, c =>
        {
            Assert.Matches("^[A-Z2-9]{5}-[A-Z2-9]{5}$", c);
            Assert.DoesNotContain('O', c); Assert.DoesNotContain('I', c); Assert.DoesNotContain('L', c);
            Assert.DoesNotContain('0', c); Assert.DoesNotContain('1', c);
        });
        Assert.True(codes.Distinct().Count() > 195);
        Assert.Equal("ABCDE23456", AdmissionMath.NormaliseCode(" abcde-23456 "));
    }

    [Fact]
    public void Seats_and_portal_window()
    {
        Assert.Null(AdmissionMath.SeatsLeft(null, 5, 5));
        Assert.Equal(2, AdmissionMath.SeatsLeft(10, 5, 3));
        Assert.Equal(0, AdmissionMath.SeatsLeft(3, 3, 1));
        var today = new DateOnly(2026, 12, 11);
        Assert.NotNull(AdmissionMath.ClosedReason(false, null, null, today));
        Assert.Contains("open on", AdmissionMath.ClosedReason(true, today.AddDays(1), null, today));
        Assert.Contains("closed on", AdmissionMath.ClosedReason(true, null, today.AddDays(-1), today));
        Assert.Null(AdmissionMath.ClosedReason(true, today, today, today));
    }

    [Fact]
    public void Office_actions_follow_the_status()
    {
        Assert.Contains("approve", AdmissionMath.Actions(AdmissionStatus.Submitted));
        Assert.Equal(["enrol", "waitlist", "reject", "withdraw"], AdmissionMath.Actions(AdmissionStatus.Approved));
        Assert.Equal(["reopen"], AdmissionMath.Actions(AdmissionStatus.Rejected));
        Assert.Empty(AdmissionMath.Actions(AdmissionStatus.Enrolled));
        Assert.Equal(AdmissionStatus.UnderReview, AdmissionMath.Target("reopen"));
        Assert.True(AdmissionMath.IsOpen(AdmissionStatus.Waitlisted));
        Assert.False(AdmissionMath.IsOpen(AdmissionStatus.Enrolled));
    }

    [Fact]
    public void Form_validation_requires_a_main_contact_with_mobile()
    {
        var v = new ApplicationFormValidator();
        ApplicationForm F(params ApplicantParent[] p) => new("Asha", null, new DateOnly(2021, 5, 1), Gender.Female, null, null, null, null, null, null, null, null, null, null, null, null, p, "en");
        Assert.True(v.Validate(F(new ApplicantParent("Mother", "Rita", "9876543210", null, null, null, true))).IsValid);
        Assert.False(v.Validate(F(new ApplicantParent("Mother", "Rita", null, null, null, null, true))).IsValid);
        Assert.False(v.Validate(F(new ApplicantParent("Mother", "Rita", "9876543210", null, null, null, false))).IsValid);
        Assert.False(v.Validate(F(new ApplicantParent("Aunt", "Rita", "9876543210", null, null, null, true))).IsValid);
        Assert.False(v.Validate(F()).IsValid);
        Assert.True(v.Validate(F(new ApplicantParent("Father", "Raj", "9876543210", null, null, null, true), new ApplicantParent("Mother", "Rita", null, "rita@example.in", null, null, false))).IsValid);
    }

    [Fact]
    public void Settings_validation()
    {
        var v = new AdmissionSettingsValidator();
        var ok = AdmissionSettings.Default;
        Assert.True(v.Validate(ok).IsValid);
        Assert.False(v.Validate(ok with { NumberPrefix = "A/B" }).IsValid);
        Assert.False(v.Validate(ok with { OpensOn = new DateOnly(2027, 1, 2), ClosesOn = new DateOnly(2027, 1, 1) }).IsValid);
        var c = Guid.NewGuid();
        Assert.False(v.Validate(ok with { Classes = [new(c, true, 10, 5, 4)] }).IsValid);
        Assert.False(v.Validate(ok with { Classes = [new(c, true, 10, null, null), new(c, false, null, null, null)] }).IsValid);
        Assert.False(v.Validate(ok with { Documents = [new("Birth Cert", "Birth", true)] }).IsValid);
    }
}

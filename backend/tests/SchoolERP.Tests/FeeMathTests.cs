using SchoolERP.Application.Fees;
using SchoolERP.Application.Payroll;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Tests;

public class FeeMathTests
{
    [Fact]
    public void Split_adds_up_exactly_and_charges_annual_heads_once()
    {
        var quarters = FeeMath.EqualShares(4);
        Assert.Equal(100m, quarters.Sum());
        var tuition = FeeMath.HeadPerInstallment(1650, FeeFrequency.Monthly, quarters);    // 19,800 a year
        Assert.Equal([4950m, 4950m, 4950m, 4950m], tuition);
        var monthly12 = FeeMath.HeadPerInstallment(1001, FeeFrequency.Monthly, FeeMath.EqualShares(12));
        Assert.Equal(12012m, monthly12.Sum());
        Assert.Equal([5000m, 0m, 0m, 0m], FeeMath.HeadPerInstallment(5000, FeeFrequency.Annual, quarters));
        Assert.Equal([300m, 300m, 300m, 300m], FeeMath.HeadPerInstallment(600, FeeFrequency.HalfYearly, quarters));
        Assert.Equal([3333m, 3333m, 3334m], FeeMath.Split(10000, [33.33m, 33.33m, 33.34m]));
    }

    [Fact]
    public void Concessions_percentage_per_head_and_fixed_spread_never_below_zero()
    {
        Guid t = Guid.NewGuid(), a = Guid.NewGuid();
        var lines = new List<FeeMath.DemandLine> { new(Guid.NewGuid(), t, 4950), new(Guid.NewGuid(), t, 4950), new(Guid.NewGuid(), a, 5000) };
        var pct = FeeMath.Discounts(lines, [new(t, DiscountType.Percentage, 10)]);
        Assert.Equal([495m, 495m, 0m], lines.Select(l => pct[l.Id]));
        var fix = FeeMath.Discounts(lines, [new(null, DiscountType.Fixed, 6000)]);
        Assert.Equal(6000m, fix.Values.Sum());
        Assert.Equal(2014m, fix[lines[2].Id]);                                   // in proportion to gross (takes the rounding remainder)
        var huge = FeeMath.Discounts(lines, [new(a, DiscountType.Fixed, 99999)]);
        Assert.Equal(5000m, huge[lines[2].Id]);
        var both = FeeMath.Discounts(lines, [new(t, DiscountType.Percentage, 80), new(t, DiscountType.Percentage, 50)]);
        Assert.Equal(4950m, both[lines[0].Id]);                                  // capped at gross
    }

    [Fact]
    public void Late_fee_rules()
    {
        var due = new DateOnly(2026, 7, 10);
        Assert.Equal(0, FeeMath.LateFee(LateFeeType.PerDay, 10, 500, 10, due, 10000, 10000, new(2026, 7, 20)));   // still in grace
        Assert.Equal(10, FeeMath.LateFee(LateFeeType.PerDay, 10, 500, 10, due, 10000, 10000, new(2026, 7, 21)));
        Assert.Equal(500, FeeMath.LateFee(LateFeeType.PerDay, 10, 500, 10, due, 10000, 10000, new(2026, 12, 1)));  // capped
        Assert.Equal(100, FeeMath.LateFee(LateFeeType.Fixed, 100, null, 0, due, 10000, 1, new(2026, 7, 11)));
        Assert.Equal(200, FeeMath.LateFee(LateFeeType.Percentage, 2, null, 0, due, 10000, 5000, new(2026, 8, 1)));
        Assert.Equal(0, FeeMath.LateFee(LateFeeType.Fixed, 100, null, 0, due, 10000, 0, new(2026, 8, 1)));         // fee paid
    }

    [Fact]
    public void Allocation_is_oldest_first_and_refuses_overpayment()
    {
        Guid q1 = Guid.NewGuid(), q2 = Guid.NewGuid(), q1b = Guid.NewGuid();
        var open = new List<FeeMath.OpenDemand> { new(q2, 5000, new(2026, 7, 10), 0), new(q1, 3000, new(2026, 4, 10), 1), new(q1b, 1000, new(2026, 4, 10), 2) };
        var plan = FeeMath.Allocate(3500, open);
        Assert.Equal([(q1, 3000m), (q1b, 500m)], plan);
        Assert.Throws<InvalidOperationException>(() => FeeMath.Allocate(9001, open));
        Assert.Equal(DemandStatus.PartiallyPaid, FeeMath.StatusOf(1000, 500, 0, DemandStatus.Unpaid));
        Assert.Equal(DemandStatus.Paid, FeeMath.StatusOf(1000, 1000, 0, DemandStatus.PartiallyPaid));
        Assert.Equal(DemandStatus.Waived, FeeMath.StatusOf(0, 0, 1000, DemandStatus.Unpaid));
    }

    [Fact]
    public void Amount_in_words_uses_indian_grouping()
    {
        Assert.Equal("Twelve Thousand Five Hundred Rupees Only", FeeMath.InWords(12500));
        Assert.Equal("One Lakh Twenty-Three Thousand Four Hundred Fifty-Six Rupees and Fifty Paise Only", FeeMath.InWords(123456.50m));
        Assert.Equal("Two Crore Rupees Only", FeeMath.InWords(20000000));
    }

    [Fact]
    public void Payroll_prorates_for_loss_of_pay_and_applies_deductions()
    {
        var comps = new List<SalaryComponent>
        {
            new("HRA", SalaryComponentKind.Earning, true, 40), new("Conveyance", SalaryComponentKind.Earning, false, 1600),
            new("PF", SalaryComponentKind.Deduction, true, 12), new("Professional tax", SalaryComponentKind.Deduction, false, 200)
        };
        var full = PayrollMath.Compute(30000, comps, 30, 30, 0, []);
        Assert.Equal((30000m, 13600m, 43600m, 3800m, 39800m), (full.Basic, full.Allowances, full.Gross, full.Deductions, full.Net));
        var lop = PayrollMath.Compute(30000, comps, 30, 30, 3, [("Bonus", 1000), ("Advance recovery", -500)]);
        Assert.Equal(27000m, lop.Basic);                       // 27 of 30 days
        Assert.Equal(27000m + 10800 + 1440 + 1000, lop.Gross);
        Assert.Equal(3240m + 200 + 500, lop.Deductions);       // PF on earned basic
        Assert.Equal(4360m, lop.LopAmount);                    // 3 days of the full 43,600
        var joined = PayrollMath.Compute(30000, comps, 31, 0, 0, []);
        Assert.Equal((0m, 0m, 0m), (joined.Gross, joined.Deductions, joined.Net));
    }
}

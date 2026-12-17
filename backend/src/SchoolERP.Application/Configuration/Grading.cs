using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Configuration;

/// <summary>Pure grade engine. The only place a percentage becomes a grade (used by exams in Phase 8).</summary>
public static class GradeCalculator
{
    public static decimal Percentage(decimal obtained, decimal max) =>
        max <= 0 ? 0 : Math.Round(obtained / max * 100m, 2, MidpointRounding.AwayFromZero);

    public static GradeResult Grade(decimal percent, IReadOnlyList<GradeBand> bands)
    {
        if (bands.Count == 0) throw new BusinessRuleException("The grading scale has no bands.");
        var p = Math.Clamp(percent, 0, 100);
        var band = bands.Where(b => b.MinPercent <= p).OrderByDescending(b => b.MinPercent).First();
        return new GradeResult(band.Grade, band.GradePoint, band.Remark, band.IsFail);
    }

    /// <summary>Bands ordered high→low with their computed upper bounds, for display ("91–100").</summary>
    public static IReadOnlyList<(GradeBand Band, decimal MaxPercent)> WithRanges(IReadOnlyList<GradeBand> bands)
    {
        var ordered = bands.OrderByDescending(b => b.MinPercent).ToList();
        return ordered.Select((b, i) => (b, i == 0 ? 100m : ordered[i - 1].MinPercent - 0.01m)).ToList();
    }
}

public static class GradePresets
{
    public static readonly IReadOnlyList<GradePreset> All =
    [
        new("cbse-8-point", "CBSE 8-point scale", Board.CBSE,
        [
            new(91, "A1", 10, "Outstanding"), new(81, "A2", 9, "Excellent"), new(71, "B1", 8, "Very Good"),
            new(61, "B2", 7, "Good"), new(51, "C1", 6, "Above Average"), new(41, "C2", 5, "Average"),
            new(33, "D", 4, "Pass"), new(0, "E", 0, "Needs Improvement", true)
        ]),
        new("icse-percentage", "ICSE percentage bands", Board.ICSE,
        [
            new(90, "A+", null, "Excellent"), new(75, "A", null, "Very Good"), new(60, "B", null, "Good"),
            new(45, "C", null, "Satisfactory"), new(35, "D", null, "Pass"), new(0, "E", null, "Fail", true)
        ]),
        new("state-board-division", "State board divisions", Board.StateBoard,
        [
            new(75, "Distinction", null, "First Division with Distinction"), new(60, "I", null, "First Division"),
            new(45, "II", null, "Second Division"), new(33, "III", null, "Pass"), new(0, "F", null, "Fail", true)
        ]),
        new("primary-descriptive", "Primary descriptive (classes 1–5)", Board.Other,
        [
            new(80, "A", null, "Excellent"), new(60, "B", null, "Very Good"), new(40, "C", null, "Good"),
            new(0, "D", null, "Needs Support")
        ]),
    ];

    public static GradePreset ForBoard(Board board) => All.FirstOrDefault(p => p.Board == board) ?? All[0];
}

public sealed class GradingService(IAppDbContext db)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public IReadOnlyList<GradePreset> Presets() => GradePresets.All;

    public async Task<IReadOnlyList<GradeConfigItem>> ListAsync(CancellationToken ct) =>
        (await db.GradeConfigurations.AsNoTracking().OrderByDescending(g => g.IsDefault).ThenBy(g => g.Name).ToListAsync(ct))
        .Select(ToItem).ToList();

    public async Task<GradeConfigItem> GetAsync(Guid id, CancellationToken ct) =>
        ToItem(await db.GradeConfigurations.AsNoTracking().FirstOrDefaultAsync(g => g.Id == id, ct)
               ?? throw new NotFoundException("Grading scale"));

    public async Task<GradeConfigItem> CreateAsync(SaveGradeConfigRequest req, CancellationToken ct)
    {
        await EnsureUniqueNameAsync(null, req.Name, ct);
        var hasAny = await db.GradeConfigurations.AnyAsync(ct);
        var cfg = new GradeConfiguration { Name = req.Name.Trim(), Board = req.Board, BandsJson = Serialize(req.Bands) };
        db.GradeConfigurations.Add(cfg);
        await ApplyDefaultAsync(cfg, req.IsDefault || !hasAny, ct);
        await db.SaveChangesAsync(ct);
        return ToItem(cfg);
    }

    public async Task<GradeConfigItem> CreateFromPresetAsync(string key, CancellationToken ct)
    {
        var preset = GradePresets.All.FirstOrDefault(p => p.Key == key) ?? throw new NotFoundException("Grading preset");
        var name = preset.Name;
        for (var i = 2; await db.GradeConfigurations.AnyAsync(g => g.Name == name, ct); i++) name = $"{preset.Name} ({i})";
        return await CreateAsync(new SaveGradeConfigRequest(name, preset.Board, false, preset.Bands), ct);
    }

    public async Task<GradeConfigItem> UpdateAsync(Guid id, SaveGradeConfigRequest req, CancellationToken ct)
    {
        var cfg = await db.GradeConfigurations.FirstOrDefaultAsync(g => g.Id == id, ct) ?? throw new NotFoundException("Grading scale");
        await EnsureUniqueNameAsync(id, req.Name, ct);
        if (await db.Examinations.AnyAsync(e => e.GradeConfigurationId == id && e.ResultStatus == ResultStatus.Published, ct))
            throw new BusinessRuleException("This scale is used by published results. Create a new scale instead of editing it.");
        if (cfg.IsDefault && !req.IsDefault)
            throw new BusinessRuleException("Choose another default scale first, then this one stops being the default.");

        cfg.Name = req.Name.Trim();
        cfg.Board = req.Board;
        cfg.BandsJson = Serialize(req.Bands);
        await ApplyDefaultAsync(cfg, req.IsDefault, ct);
        await db.SaveChangesAsync(ct);
        return ToItem(cfg);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        var cfg = await db.GradeConfigurations.FirstOrDefaultAsync(g => g.Id == id, ct) ?? throw new NotFoundException("Grading scale");
        if (cfg.IsDefault) throw new BusinessRuleException("The default scale cannot be deleted.");
        if (await db.Examinations.AnyAsync(e => e.GradeConfigurationId == id, ct))
            throw new BusinessRuleException("This scale is used by examinations.");
        db.GradeConfigurations.Remove(cfg);
        await db.SaveChangesAsync(ct);
    }

    public async Task<GradeResult> PreviewAsync(Guid id, decimal percent, CancellationToken ct) =>
        GradeCalculator.Grade(percent, (await GetAsync(id, ct)).Bands);

    private async Task ApplyDefaultAsync(GradeConfiguration cfg, bool makeDefault, CancellationToken ct)
    {
        if (!makeDefault) return;
        foreach (var other in await db.GradeConfigurations.Where(g => g.IsDefault && g.Id != cfg.Id).ToListAsync(ct))
            other.IsDefault = false;
        cfg.IsDefault = true;
    }

    private async Task EnsureUniqueNameAsync(Guid? id, string name, CancellationToken ct)
    {
        var n = name.Trim();
        if (await db.GradeConfigurations.AnyAsync(g => g.Id != id && g.Name == n, ct))
            throw new ConflictException($"A grading scale named '{n}' already exists.");
    }

    internal static string Serialize(IEnumerable<GradeBand> bands) =>
        JsonSerializer.Serialize(bands.OrderByDescending(b => b.MinPercent)
            .Select(b => b with { Grade = b.Grade.Trim(), Remark = string.IsNullOrWhiteSpace(b.Remark) ? null : b.Remark.Trim() }), Json);

    internal static IReadOnlyList<GradeBand> Deserialize(string json) =>
        JsonSerializer.Deserialize<List<GradeBand>>(json, Json) ?? [];

    private static GradeConfigItem ToItem(GradeConfiguration g) => new(g.Id, g.Name, g.Board, g.IsDefault, Deserialize(g.BandsJson));
}

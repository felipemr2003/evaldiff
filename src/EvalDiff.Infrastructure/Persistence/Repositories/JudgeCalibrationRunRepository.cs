using EvalDiff.Application.Calibration;
using EvalDiff.Domain.Calibration;
using Microsoft.EntityFrameworkCore;

namespace EvalDiff.Infrastructure.Persistence.Repositories;

public sealed class JudgeCalibrationRunRepository(AppDbContext db) : IJudgeCalibrationRunRepository
{
    public async Task AddAsync(JudgeCalibrationRun run, CancellationToken cancellationToken = default) =>
        await db.JudgeCalibrationRuns.AddAsync(run, cancellationToken);

    public Task<JudgeCalibrationRun?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        db.JudgeCalibrationRuns
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == id, cancellationToken);

    public async Task<(IReadOnlyList<JudgeCalibrationRunSummaryDto> Items, int TotalCount)> ListSummariesAsync(
        int limit,
        int offset,
        string? judgeModel = null,
        CancellationToken cancellationToken = default)
    {
        var query = db.JudgeCalibrationRuns.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(judgeModel))
        {
            query = query.Where(r => r.JudgeModel == judgeModel);
        }

        var totalCount = await query.CountAsync(cancellationToken);
        // Project directly to summary columns so PostgreSQL never TOAST-decompresses SamplesJson on list calls.
        var items = await query
            .OrderByDescending(r => r.CreatedAt)
            .Skip(offset)
            .Take(limit)
            .Select(r => new JudgeCalibrationRunSummaryDto(
                r.Id,
                r.DatasetName,
                r.JudgeModel,
                r.MinKappaThreshold,
                r.TotalSamples,
                r.TruePositives,
                r.FalsePositives,
                r.TrueNegatives,
                r.FalseNegatives,
                r.ObservedAgreement,
                r.ExpectedAgreement,
                r.CohensKappa,
                r.Precision,
                r.Recall,
                r.F1Score,
                r.AgreementBand.ToString(),
                r.IsDegenerateDistribution,
                r.PassedCalibrationGate,
                r.TotalCostUsd,
                r.P95LatencyMs,
                r.CreatedAt))
            .ToListAsync(cancellationToken);

        return (items, totalCount);
    }
}

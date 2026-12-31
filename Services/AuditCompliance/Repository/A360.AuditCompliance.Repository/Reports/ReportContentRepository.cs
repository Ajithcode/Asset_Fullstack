using A360.AuditCompliance.Domain.Reports;
using MongoDB.Driver;

namespace A360.AuditCompliance.Repository.Reports;

public sealed class ReportContentRepository(IMongoDatabase database)
{
    private readonly IMongoCollection<ReportContent> _contents = database.GetCollection<ReportContent>("compliance_report_contents");

    public Task AddAsync(ReportContent content, CancellationToken cancellationToken = default) => _contents.InsertOneAsync(content, cancellationToken: cancellationToken);

    public async Task<ReportContent?> GetAsync(string id, CancellationToken cancellationToken = default) => await _contents.Find(c => c.Id == id).FirstOrDefaultAsync(cancellationToken);

    public Task DeleteAsync(string id, CancellationToken cancellationToken = default) => _contents.DeleteOneAsync(c => c.Id == id, cancellationToken);
}

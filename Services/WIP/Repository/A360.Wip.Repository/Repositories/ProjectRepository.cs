using A360.Repository.Repositories;
using A360.Wip.Domain.Entities;
using MongoDB.Driver;

namespace A360.Wip.Repository.Repositories;

public interface IProjectRepository : IMongoRepository<Project>
{
    Task<Project?> GetByCodeAsync(string code, CancellationToken cancellationToken = default);
}

public sealed class ProjectRepository(IMongoDatabase database)
    : MongoRepository<Project>(database.GetCollection<Project>(CollectionName)), IProjectRepository, IMongoIndexConfigurator
{
    public const string CollectionName = "projects";

    public async Task<Project?> GetByCodeAsync(string code, CancellationToken cancellationToken = default) =>
        await Find(Builders<Project>.Filter.Eq(x => x.ProjectCode, code) & Builders<Project>.Filter.Ne(x => x.IsDeleted, true))
            .FirstOrDefaultAsync(cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(new CreateIndexModel<Project>(
            Builders<Project>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.ProjectCode),
            new CreateIndexOptions { Name = "ix_project_code" }), cancellationToken: cancellationToken);
}

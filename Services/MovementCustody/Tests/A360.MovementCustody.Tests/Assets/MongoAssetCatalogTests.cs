using A360.MovementCustody.Integration;
using A360.MovementCustody.Integration.Assets;
using A360.MovementCustody.Tests.Infrastructure;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.MovementCustody.Tests.Assets;

[Collection(MongoCollection.Name)]
public sealed class MongoAssetCatalogTests(MongoFixture mongo)
{
    [Fact]
    public async Task Finds_an_asset_by_id_registration_id_or_tag_with_current_master_data()
    {
        var database = mongo.NewDatabase();
        var id = await Seed.AssetAsync(database, "AR000001", "Drill 1", tag: "DRL-001");
        var catalog = new MongoAssetCatalog(database);

        foreach (var reference in new[] { id, "AR000001", "drl-001" })
        {
            var asset = await catalog.GetAsync(reference);
            Assert.NotNull(asset);
            Assert.Equal(id, asset!.Id);
            Assert.Equal("AR000001", asset.Code);
            Assert.Equal("Drill 1", asset.Name);
            Assert.Equal("SN-AR000001", asset.SerialNumber);
            Assert.Equal("M1", asset.Model);
            Assert.Equal("Tools", asset.Category);
            Assert.Equal("Drill", asset.AssetType);
            Assert.Equal("https://media/x.png", asset.ImageUrl);
            Assert.Equal(AssetLifecycle.Active, asset.Lifecycle);
            Assert.Equal("AR000001 · Drill 1", asset.DisplayName);
        }
    }

    [Fact]
    public async Task Deleted_assets_are_not_found()
    {
        var database = mongo.NewDatabase();
        await Seed.AssetAsync(database, "AR000002", deleted: true);

        Assert.Null(await new MongoAssetCatalog(database).GetAsync("AR000002"));
    }

    [Fact]
    public async Task Reads_the_current_value_each_time_so_renames_show_immediately()
    {
        var database = mongo.NewDatabase();
        var id = await Seed.AssetAsync(database, "AR000003", "Old name");
        var catalog = new MongoAssetCatalog(database);
        await database.GetCollection<BsonDocument>("AssetRegistration").UpdateOneAsync(
            Builders<BsonDocument>.Filter.Eq("_id", ObjectId.Parse(id)),
            Builders<BsonDocument>.Update.Set("basic_information.asset_name", "New name"));

        Assert.Equal("New name", (await catalog.GetAsync(id))!.Name);
    }

    [Theory]
    [InlineData("Active", "In Use", AssetLifecycle.Active)]
    [InlineData("Under Maintenance", "Under Maintenance", AssetLifecycle.Active)]
    [InlineData("Disposed", "In Use", AssetLifecycle.Disposed)]
    [InlineData("Active", "Disposed", AssetLifecycle.Disposed)]
    [InlineData("Active", "Retired", AssetLifecycle.Retired)]
    [InlineData("Lost", null, AssetLifecycle.Lost)]
    [InlineData("Stolen", "Retired", AssetLifecycle.Lost)]
    [InlineData("Disposed", "Retired", AssetLifecycle.Disposed)]
    [InlineData(null, null, AssetLifecycle.Active)]
    public void Lifecycle_maps_status_and_stage_most_final_wins(string? status, string? stage, AssetLifecycle expected) =>
        Assert.Equal(expected, AssetLifecycleMapping.From(status, stage));

    [Fact]
    public async Task Parent_children_and_kit_contents_come_from_relationships_and_components()
    {
        var database = mongo.NewDatabase();
        var main = await Seed.AssetAsync(database, "AR000010", "Main");
        var child = await Seed.AssetAsync(database, "AR000011", "Child");
        var charger = await Seed.AssetAsync(database, "AR000012", "Charger");
        await database.GetCollection<BsonDocument>("AssetRelationship").InsertOneAsync(new BsonDocument
        {
            { "main_asset_registration_id", "AR000010" },
            { "is_deleted", false },
            { "sub_assets", new BsonArray
                {
                    new BsonDocument { { "asset_registration_id", "AR000011" }, { "relationship_type", "Sub Asset" } },
                    new BsonDocument { { "asset_registration_id", charger }, { "name", "Charger" }, { "relationship_type", "Accessory" } }
                }
            }
        });
        await database.GetCollection<BsonDocument>("AssetComponent").InsertOneAsync(new BsonDocument
        {
            { "asset_registration_id", main }, { "component_name", "Battery pack" }, { "component_tag", "BAT-1" }, { "is_deleted", false }
        });
        var catalog = new MongoAssetCatalog(database);

        var children = await catalog.GetChildrenAsync(main);
        var kit = await catalog.GetKitContentsAsync(main);
        var parent = await catalog.GetParentAsync(child);

        Assert.Equal(child, Assert.Single(children).AssetId);
        Assert.Contains(kit, item => item.AssetId == charger && item.Kind == "Accessory");
        Assert.Contains(kit, item => item.AssetId is null && item.Name == "Battery pack" && item.Kind == "Component");
        Assert.Equal(main, parent!.AssetId);
        Assert.Equal("Parent", parent.Kind);
    }

    [Fact]
    public async Task An_unreachable_database_is_reported_as_the_Assets_module_being_unavailable()
    {
        var settings = MongoClientSettings.FromConnectionString("mongodb://127.0.0.1:1/?serverSelectionTimeoutMS=300&connectTimeoutMS=300");
        var catalog = new MongoAssetCatalog(new MongoClient(settings).GetDatabase("down"));

        var error = await Assert.ThrowsAsync<SourceModuleUnavailableException>(() => catalog.GetAsync("AR000001"));
        Assert.Equal(SourceModules.Assets, error.Module);
    }
}

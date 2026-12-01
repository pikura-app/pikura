using Microsoft.Extensions.Logging.Abstractions;
using Pikura.Core.Data;
using Xunit;

namespace Pikura.Avalonia.Tests;

public class ViewedHistoryAiTests
{
    private static ViewedHistoryEntry Entry(string id, int? aiType) => new()
    {
        ArtworkId = id, Title = id, UserId = "u1", UserName = "artist",
        ViewedAt = DateTime.UtcNow, AiType = aiType,
    };

    [Fact]
    public async Task Older_Views_Get_Ai_Flag_And_Hide_Ai_Filters_Them()
    {
        var db = Path.Combine(Path.GetTempPath(), $"pikura-history-{Guid.NewGuid():N}.db");
        try
        {
            var repo = new ViewedHistoryRepository(db, NullLogger<ViewedHistoryRepository>.Instance);
            await repo.RecordViewAsync(Entry("1", null));
            await repo.RecordViewAsync(Entry("2", 0));
            await repo.RecordViewAsync(Entry("3", 2));

            var missing = await repo.GetMissingAiTypeAsync(10);
            Assert.Equal(["1"], missing.Select(m => m.ArtworkId));

            await repo.SetAiTypesAsync(new Dictionary<string, int> { ["1"] = 2 });
            Assert.Empty(await repo.GetMissingAiTypeAsync(10));

            // A later view without a known flag keeps the stored one.
            await repo.RecordViewAsync(Entry("1", null));
            var all = await repo.GetRecentAsync(0, 10);
            Assert.Equal(2, all.Single(e => e.ArtworkId == "1").AiType);

            var visible = await repo.GetRecentAsync(0, 10, hideAi: true);
            Assert.Equal(["2"], visible.Select(e => e.ArtworkId));
            Assert.Equal(1, await repo.GetTotalCountAsync(hideAi: true));
            Assert.Equal(3, await repo.GetTotalCountAsync());
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            File.Delete(db);
        }
    }
}
